using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// Tolerant fact parser. One pass over the tokens with an index, iterative: the group stack and the program stack are lists, nothing recurses
/// on source depth. It reads only profile fields (the statement keyword table is data: base words plus <c>add</c> minus <c>remove</c>).
/// It never needs a full grammar: it skips to the sentence end and resumes at the next period or header.
/// </summary>
internal sealed class CobolParser
{
    private enum Division { None, Identification, Environment, Data, Procedure }

    private sealed class ItemBuilder(int level, string name, SourceSpan span, string? copybook, DataArea area)
    {
        public int Level { get; } = level;
        public string Name { get; } = name;
        public SourceSpan Span { get; } = span;
        public string? Copybook { get; } = copybook;
        public DataArea Area { get; } = area;
        public string? Pic, Usage, Occurs, Redefines;
        public List<ItemBuilder> Children { get; } = [];
        public DataItemModel? Model;
    }

    private sealed class ParagraphBuilder(string name, SourceSpan span, bool drop)
    {
        public string Name { get; } = name;
        public SourceSpan Span { get; } = span;
        public bool Drop { get; } = drop;
        public List<Statement> Statements { get; } = [];
    }

    private sealed class SectionBuilder(string name, SourceSpan span, bool drop)
    {
        public string Name { get; } = name;
        public SourceSpan Span { get; } = span;
        public bool Drop { get; } = drop;
        public List<ParagraphBuilder> Paragraphs { get; } = [];
        public List<Statement> Statements { get; } = [];
        public Dictionary<string, int> ParagraphNames { get; } = new(StringComparer.Ordinal);
    }

    private sealed class ProgramBuilder(string name, SourceSpan span, bool skip)
    {
        public string Name { get; } = name;
        public SourceSpan Span { get; } = span;
        public bool Skip { get; } = skip;
        public Division Division = Division.Identification;
        public DataArea? Area;
        public List<ItemBuilder> Top { get; } = [];
        public List<ItemBuilder> All { get; } = [];
        public List<ItemBuilder> Stack { get; } = [];
        public List<FileControl> Files { get; } = [];
        public List<SectionBuilder> Sections { get; } = [];
        public List<ParagraphBuilder> Paragraphs { get; } = [];
        public List<Statement> Statements { get; } = [];
        public Dictionary<string, int> SectionNames { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> ParagraphNames { get; } = new(StringComparer.Ordinal);
        public SectionBuilder? Section;
        public ParagraphBuilder? Paragraph;
        public string Scope => "";
    }

    private static readonly Token Eof = new(TokenKind.Other, "", new SourceSpan("", 1, 1, 1, 1));

    private static readonly HashSet<string> UsageWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "COMP", "COMP-1", "COMP-2", "COMP-3", "COMP-4", "COMP-5", "COMPUTATIONAL", "COMPUTATIONAL-1", "COMPUTATIONAL-2", "COMPUTATIONAL-3",
        "COMPUTATIONAL-4", "COMPUTATIONAL-5", "BINARY", "PACKED-DECIMAL", "INDEX", "POINTER", "FUNCTION-POINTER", "PROCEDURE-POINTER", "NATIONAL",
    };

    private static readonly HashSet<string> NameStoppers = new(StringComparer.OrdinalIgnoreCase)
    {
        "PIC", "PICTURE", "USAGE", "OCCURS", "VALUE", "VALUES", "REDEFINES", "BLANK", "JUSTIFIED", "JUST", "SYNCHRONIZED", "SYNC", "SIGN",
        "EXTERNAL", "GLOBAL", "DEPENDING", "INDEXED", "RENAMES", "ASCENDING", "DESCENDING", "KEY",
    };

    private static readonly HashSet<string> PerformClauseStarts = new(StringComparer.OrdinalIgnoreCase)
        { "UNTIL", "VARYING", "WITH", "FOREVER", "TEST", "END-PERFORM", "AT", "NOT", "ON" };

    private readonly PhaseContext _ctx;
    private readonly TokenStream _ts;
    private readonly IReadOnlyList<Token> _t;
    private readonly int _n;
    private readonly HashSet<string> _keywords;
    private readonly HashSet<string> _execLanguages;
    private readonly HashSet<string> _systemIncludes;
    private readonly HashSet<string> _skippedExec = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<CopyReference> _copies;
    private readonly HashSet<(string, string, int)> _knownIncludes = [];
    private readonly Dictionary<string, int> _programNames = new(StringComparer.Ordinal);
    private readonly List<ProgramBuilder> _all = [];
    private readonly List<ProgramBuilder> _open = [];
    private int _p;

    public CobolParser(PhaseContext ctx, TokenStream ts, DialectProfile profile)
    {
        _ctx = ctx;
        _ts = ts;
        _t = ts.Tokens;
        _n = _t.Count;
        _keywords = new HashSet<string>(profile.BaseReservedWords, StringComparer.OrdinalIgnoreCase);
        foreach (var w in profile.ReservedWords.Add) _keywords.Add(w);
        foreach (var w in profile.ReservedWords.Remove) _keywords.Remove(w);
        _execLanguages = new HashSet<string>(profile.ExecBlocks, StringComparer.OrdinalIgnoreCase);
        _systemIncludes = new HashSet<string>(profile.SystemIncludes, StringComparer.Ordinal);
        _copies = [.. ts.Copies];
        foreach (var c in ts.Copies.Where(c => c.IsSqlInclude)) _knownIncludes.Add((c.FromPath, c.Name, c.Span.StartLine));
    }

    public ParsedFile Run()
    {
        var steps = 0;
        while (_p < _n)
        {
            if ((++steps & 0xFFF) == 0)
            {
                _ctx.Cancellation.ThrowIfCancellationRequested();
                if (!_ctx.Budgets.CheckResources()) break;
            }
            var before = _p;
            Step();
            if (_p <= before) _p = before + 1;
        }
        return new ParsedFile(_ts.Path, _all.Select(Build).ToList(), _copies);
    }

    // ---------- token helpers

    private Token Tk(int i) => i >= 0 && i < _n ? _t[i] : Eof;

    private bool IsW(int i, string word)
    {
        var t = Tk(i);
        return t.Kind == TokenKind.Word && string.Equals(t.Text, word, StringComparison.OrdinalIgnoreCase);
    }

    private bool IsWordTok(int i) => Tk(i).Kind == TokenKind.Word;

    private static string Up(string s) => Ord.Upper(s);

    private bool IsReserved(Token t) => _keywords.Contains(t.Text);

    private static SourceSpan Join(SourceSpan a, SourceSpan b) =>
        a.FilePath == b.FilePath ? new SourceSpan(a.FilePath, a.StartLine, a.StartColumn, b.EndLine, b.EndColumn) : a;

    private bool IsDivisionHeaderAt(int i, out Division division)
    {
        division = Division.None;
        var t = Tk(i);
        if (t.Kind != TokenKind.Word || !IsW(i + 1, "DIVISION")) return false;
        if (IsW(i, "IDENTIFICATION") || IsW(i, "ID")) division = Division.Identification;
        else if (IsW(i, "ENVIRONMENT")) division = Division.Environment;
        else if (IsW(i, "DATA")) division = Division.Data;
        else if (IsW(i, "PROCEDURE")) division = Division.Procedure;
        return division != Division.None;
    }

    private bool IsEndProgramAt(int i) => IsW(i, "END") && IsW(i + 1, "PROGRAM");

    /// <summary>Index after the next period, or the index of a division header or END PROGRAM that ends an open sentence.</summary>
    private int SkipSentence(int i)
    {
        while (i < _n)
        {
            if (_t[i].Kind == TokenKind.Period) return i + 1;
            if (IsDivisionHeaderAt(i, out _) || IsEndProgramAt(i)) return i;
            i++;
        }
        return i;
    }

    /// <summary>The index after the sentence that holds token <paramref name="i"/> (the token itself may be the period).</summary>
    private int NextSentence(int i) => Tk(i).Kind == TokenKind.Period ? i + 1 : SkipSentence(i + 1);

    private ProgramBuilder? Cur => _open.Count > 0 ? _open[^1] : null;

    // ---------- main dispatch

    private void Step()
    {
        if (IsDivisionHeaderAt(_p, out var division)) { Header(division); return; }
        if (IsEndProgramAt(_p)) { _p = SkipSentence(_p + 2); if (_open.Count > 0) _open.RemoveAt(_open.Count - 1); return; }
        if (IsW(_p, "PROGRAM-ID")) { ProgramId(); return; }
        var cur = Cur;
        if (cur is null || cur.Skip) { _p++; return; }
        switch (cur.Division)
        {
            case Division.Environment: EnvironmentSentence(cur); break;
            case Division.Data: DataSentence(cur); break;
            case Division.Procedure: ProcedureSentence(cur); break;
            default: _p = NextSentence(_p); break;
        }
    }

    private void Header(Division division)
    {
        var cur = Cur;
        if (cur is not null && !cur.Skip && division != Division.Identification)
        {
            cur.Division = division;
            cur.Area = null;
            cur.Stack.Clear();
            cur.Section = null;
            cur.Paragraph = null;
        }
        _p = SkipSentence(_p + 2);
    }

    private void ProgramId()
    {
        var at = _p;
        _p++;
        if (Tk(_p).Kind == TokenKind.Period) _p++;
        var nameTok = Tk(_p);
        string? raw = nameTok.Kind switch
        {
            TokenKind.Word => Up(nameTok.Text),
            TokenKind.Literal => Up(ExecFacts.LiteralValue(nameTok.Text).Trim()),
            _ => null,
        };
        if (string.IsNullOrWhiteSpace(raw))
        {
            _ctx.Diagnostics.Add(CobolTexts.CodeSyntax, SyntaxTexts.SyntaxProgramId, Tk(at).Span);
            _p = SkipSentence(at + 1);
            return;
        }
        var name = raw;
        if (_programNames.TryGetValue(raw, out var count))
        {
            count++;
            _programNames[raw] = count;
            name = $"{raw}#{count}";
            _ctx.Diagnostics.Add(CobolTexts.CodeDuplicateProgram, string.Format(SyntaxTexts.DuplicateProgram, raw, name), nameTok.Span);
        }
        else _programNames[raw] = 1;
        var builder = new ProgramBuilder(name, nameTok.Span, _open.Count >= 2);
        _all.Add(builder);
        _open.Add(builder);
        _p = SkipSentence(_p + 1);
    }

    // ---------- ENVIRONMENT

    private void EnvironmentSentence(ProgramBuilder cur)
    {
        var t = Tk(_p);
        if (t.Kind == TokenKind.ExecBlock) { ExecBlock(cur, t); _p++; return; }
        if (IsW(_p, "SELECT")) { Select(cur); return; }
        _p = NextSentence(_p);
    }

    private void Select(ProgramBuilder cur)
    {
        var start = Tk(_p);
        var q = _p + 1;
        if (IsW(q, "OPTIONAL")) q++;
        var nameTok = Tk(q);
        if (nameTok.Kind != TokenKind.Word)
        {
            _ctx.Diagnostics.Add(CobolTexts.CodeSyntax, SyntaxTexts.SyntaxSelect, start.Span);
            _p = SkipSentence(_p + 1);
            return;
        }
        string? assign = null, organization = null, access = null;
        var last = nameTok;
        q++;
        while (q < _n && Tk(q).Kind != TokenKind.Period && !IsDivisionHeaderAt(q, out _) && !IsEndProgramAt(q))
        {
            var t = Tk(q);
            last = t;
            if (IsW(q, "ASSIGN") && assign is null)
            {
                q++;
                if (IsW(q, "TO")) q++;
                if (IsW(q, "USING")) q++;
                var a = Tk(q);
                if (a.Kind == TokenKind.Word) { assign = Up(a.Text); last = a; q++; }
                else if (a.Kind == TokenKind.Literal) { assign = Up(ExecFacts.LiteralValue(a.Text).Trim()); last = a; q++; }
                continue;
            }
            if (IsW(q, "ORGANIZATION") && organization is null)
            {
                q++;
                if (IsW(q, "IS")) q++;
                if ((IsW(q, "LINE") || IsW(q, "RECORD") || IsW(q, "BINARY")) && IsW(q + 1, "SEQUENTIAL")) { organization = Up(Tk(q).Text) + " SEQUENTIAL"; last = Tk(q + 1); q += 2; }
                else if (IsWordTok(q)) { organization = Up(Tk(q).Text); last = Tk(q); q++; }
                continue;
            }
            if (IsW(q, "ACCESS") && access is null)
            {
                q++;
                if (IsW(q, "MODE")) q++;
                if (IsW(q, "IS")) q++;
                if (IsWordTok(q)) { access = Up(Tk(q).Text); last = Tk(q); q++; }
                continue;
            }
            q++;
        }
        if (string.IsNullOrWhiteSpace(assign)) assign = null;
        cur.Files.Add(new FileControl(Up(nameTok.Text), assign, organization, access, Join(start.Span, last.Span), null));
        _p = Tk(q).Kind == TokenKind.Period ? q + 1 : q;
    }

    // ---------- DATA

    private static readonly Dictionary<string, DataArea?> AreaByName = new(StringComparer.OrdinalIgnoreCase)
    {
        ["WORKING-STORAGE"] = DataArea.WorkingStorage, ["LINKAGE"] = DataArea.Linkage, ["FILE"] = DataArea.File, ["LOCAL-STORAGE"] = DataArea.LocalStorage,
    };

    private void DataSentence(ProgramBuilder cur)
    {
        var t = Tk(_p);
        if (t.Kind == TokenKind.Period) { _p++; return; }
        if (t.Kind == TokenKind.ExecBlock) { ExecBlock(cur, t); _p++; return; }
        if (t.Kind == TokenKind.Word && IsW(_p + 1, "SECTION"))
        {
            cur.Area = AreaByName.TryGetValue(t.Text, out var area) ? area : null;
            cur.Stack.Clear();
            _p = SkipSentence(_p + 2);
            return;
        }
        if (IsW(_p, "FD") || IsW(_p, "SD"))
        {
            var nameTok = Tk(_p + 1);
            if (nameTok.Kind == TokenKind.Word)
            {
                var logical = Up(nameTok.Text);
                var i = cur.Files.FindIndex(f => f.LogicalName == logical && f.FdSpan is null);
                if (i >= 0) cur.Files[i] = cur.Files[i] with { FdSpan = Join(t.Span, nameTok.Span) };
            }
            _p = SkipSentence(_p + 1);
            return;
        }
        if (t.Kind == TokenKind.Number) { DataItem(cur); return; }
        if (IsW(_p, "RD")) { _p = SkipSentence(_p + 1); return; }
        _ctx.Diagnostics.Add(CobolTexts.CodeSyntax, SyntaxTexts.SyntaxData, t.Span);
        _p = SkipSentence(_p + 1);
    }

    private void DataItem(ProgramBuilder cur)
    {
        var levelTok = Tk(_p);
        if (!int.TryParse(levelTok.Text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var level)
            || !(level is >= 1 and <= 49 or 66 or 77 or 88))
        {
            _ctx.Diagnostics.Add(CobolTexts.CodeSyntax, SyntaxTexts.SyntaxData, levelTok.Span);
            _p = SkipSentence(_p + 1);
            return;
        }
        var q = _p + 1;
        var nameTok = Tk(q);
        var named = nameTok.Kind == TokenKind.Word && !NameStoppers.Contains(nameTok.Text) && !UsageWords.Contains(nameTok.Text);
        string name;
        SourceSpan span;
        if (named) { name = Up(nameTok.Text); span = nameTok.Span; q++; }
        else { name = "FILLER"; span = levelTok.Span; }

        string? pic = null, usage = null, occurs = null, redefines = null;
        while (q < _n)
        {
            var t = Tk(q);
            if (t.Kind == TokenKind.Period) { q++; break; }
            if (IsDivisionHeaderAt(q, out _) || IsEndProgramAt(q)) break;
            if (t.Kind == TokenKind.Word)
            {
                if (IsW(q, "PIC") || IsW(q, "PICTURE"))
                {
                    q++;
                    if (IsW(q, "IS")) q++;
                    if (IsWordTok(q)) pic ??= Up(Tk(q).Text);
                }
                else if (IsW(q, "USAGE"))
                {
                    q++;
                    if (IsW(q, "IS")) q++;
                    if (IsWordTok(q)) usage ??= Tk(q).Text;
                }
                else if (UsageWords.Contains(t.Text)) usage ??= t.Text;
                else if (IsW(q, "OCCURS"))
                {
                    q++;
                    if (Tk(q).Kind == TokenKind.Number)
                    {
                        occurs ??= Tk(q).Text;
                        if (IsW(q + 1, "TO") && Tk(q + 2).Kind == TokenKind.Number) { occurs = Tk(q + 2).Text; q += 2; }
                    }
                    else continue;
                }
                else if (IsW(q, "REDEFINES"))
                {
                    q++;
                    if (IsWordTok(q)) redefines ??= Up(Tk(q).Text);
                }
            }
            q++;
        }
        _p = q;

        if (cur.Area is null) return;
        var scope = $"{_ts.Path}#{cur.Name}";
        if (!_ctx.Budgets.TryAdd(BudgetKind.DataItemsPerProgram, 1, scope)) return;

        var copybook = span.FilePath != _ts.Path ? span.FilePath : null;
        var item = new ItemBuilder(level, name, span, copybook, cur.Area.Value) { Pic = pic, Usage = usage, Occurs = occurs, Redefines = redefines };
        ItemBuilder? parent = null;
        switch (level)
        {
            case 1: cur.Stack.Clear(); cur.Stack.Add(item); break;
            case 77: cur.Stack.Clear(); cur.Stack.Add(item); break;   // an 88 after a 77 belongs to it; a later level pops it again
            case 66: break;
            case 88: parent = cur.Stack.Count > 0 ? cur.Stack[^1] : null; break;
            default:
                while (cur.Stack.Count > 0 && cur.Stack[^1].Level >= level) cur.Stack.RemoveAt(cur.Stack.Count - 1);
                parent = cur.Stack.Count > 0 ? cur.Stack[^1] : null;
                cur.Stack.Add(item);
                break;
        }
        (parent?.Children ?? cur.Top).Add(item);
        cur.All.Add(item);
    }

    // ---------- PROCEDURE

    private void ProcedureSentence(ProgramBuilder cur)
    {
        var t = Tk(_p);
        if (t.Kind == TokenKind.Period) { _p++; return; }
        if (t.Kind is TokenKind.Word or TokenKind.Number)
        {
            var isNumber = t.Kind == TokenKind.Number;
            if (IsW(_p + 1, "SECTION") && (isNumber || !IsReserved(t)) && !IsW(_p, "DECLARATIVES")) { SectionHeader(cur, t); return; }
            if (Tk(_p + 1).Kind == TokenKind.Period && (isNumber || !IsReserved(t)) && !IsW(_p, "DECLARATIVES")) { ParagraphHeader(cur, t); return; }
            if (IsW(_p, "DECLARATIVES") && Tk(_p + 1).Kind == TokenKind.Period) { _p += 2; return; }
        }
        Statements(cur);
    }

    private static string Unique(Dictionary<string, int> names, string raw, out bool duplicate)
    {
        if (names.TryGetValue(raw, out var count)) { count++; names[raw] = count; duplicate = true; return $"{raw}#{count}"; }
        names[raw] = 1;
        duplicate = false;
        return raw;
    }

    private void SectionHeader(ProgramBuilder cur, Token nameTok)
    {
        var name = Unique(cur.SectionNames, Up(nameTok.Text), out var dup);
        if (dup) _ctx.Diagnostics.Add(CobolTexts.CodeDuplicateParagraph, string.Format(SyntaxTexts.DuplicateParagraph, Up(nameTok.Text), name), nameTok.Span);
        _p += 2;
        if (Tk(_p).Kind == TokenKind.Number) _p++;
        if (Tk(_p).Kind == TokenKind.Period) _p++; else _p = SkipSentence(_p);
        var drop = !_ctx.Budgets.TryAdd(BudgetKind.ParagraphsPerProgram, 1, $"{_ts.Path}#{cur.Name}");
        var section = new SectionBuilder(name, nameTok.Span, drop);
        if (!drop) cur.Sections.Add(section);
        cur.Section = section;
        cur.Paragraph = null;
    }

    private void ParagraphHeader(ProgramBuilder cur, Token nameTok)
    {
        var names = cur.Section?.ParagraphNames ?? cur.ParagraphNames;
        var name = Unique(names, Up(nameTok.Text), out var dup);
        if (dup) _ctx.Diagnostics.Add(CobolTexts.CodeDuplicateParagraph, string.Format(SyntaxTexts.DuplicateParagraph, Up(nameTok.Text), name), nameTok.Span);
        _p += 2;
        var drop = (cur.Section?.Drop ?? false) || !_ctx.Budgets.TryAdd(BudgetKind.ParagraphsPerProgram, 1, $"{_ts.Path}#{cur.Name}");
        var paragraph = new ParagraphBuilder(name, nameTok.Span, drop);
        if (!drop) (cur.Section?.Paragraphs ?? cur.Paragraphs).Add(paragraph);
        cur.Paragraph = paragraph;
    }

    private void Add(ProgramBuilder cur, Statement s)
    {
        if (cur.Paragraph is { } p) { if (!p.Drop) p.Statements.Add(s); }
        else if (cur.Section is { } sec) { if (!sec.Drop) sec.Statements.Add(s); }
        else cur.Statements.Add(s);
    }

    private void Statements(ProgramBuilder cur)
    {
        while (_p < _n)
        {
            var t = Tk(_p);
            if (t.Kind == TokenKind.Period) { _p++; return; }
            if (IsDivisionHeaderAt(_p, out _) || IsEndProgramAt(_p)) return;
            if (t.Kind == TokenKind.ExecBlock) { ExecBlock(cur, t); _p++; continue; }
            if (t.Kind == TokenKind.Word)
            {
                if (IsW(_p, "PERFORM") && _keywords.Contains("PERFORM")) { Perform(cur); continue; }
                if (IsW(_p, "CALL") && _keywords.Contains("CALL")) { Call(cur); continue; }
                if (IsW(_p, "GO") && IsW(_p + 1, "TO") && _keywords.Contains("GO")) { GoTo(cur); continue; }
            }
            _p++;
        }
    }

    private void Perform(ProgramBuilder cur)
    {
        var start = Tk(_p);
        var q = _p + 1;
        var t1 = Tk(q);
        _p = q;
        if (t1.Kind is not (TokenKind.Word or TokenKind.Number)) return;
        // inline PERFORM: a count, a clause word or a statement word right after PERFORM means no target; the statements inside are parsed as usual
        if (IsW(q + 1, "TIMES") || (t1.Kind == TokenKind.Word && (PerformClauseStarts.Contains(t1.Text) || IsReserved(t1)))) return;
        var end = t1.Span;
        string? thru = null;
        q++;
        if ((IsW(q, "THRU") || IsW(q, "THROUGH")) && Tk(q + 1).Kind is TokenKind.Word or TokenKind.Number)
        {
            thru = Up(Tk(q + 1).Text);
            end = Tk(q + 1).Span;
            q += 2;
        }
        var form = thru is null ? PerformForm.Simple : PerformForm.Thru;
        if (thru is null)
        {
            var r = q;
            if (IsW(r, "WITH") && IsW(r + 1, "TEST")) r += 3;
            if (IsW(r, "UNTIL")) form = PerformForm.Until;
            else if (IsW(r, "VARYING")) form = PerformForm.Varying;
            else if (Tk(q).Kind is TokenKind.Number or TokenKind.Word && IsW(q + 1, "TIMES")) form = PerformForm.Times;
        }
        Add(cur, new PerformStatement(Join(start.Span, end), form, Up(t1.Text), thru));
        _p = q;
    }

    private void Call(ProgramBuilder cur)
    {
        var start = Tk(_p);
        var t = Tk(_p + 1);
        _p++;
        string name;
        bool dynamic;
        if (t.Kind == TokenKind.Literal) { name = Up(ExecFacts.LiteralValue(t.Text).Trim()); dynamic = false; }
        else if (t.Kind == TokenKind.Word) { name = Up(t.Text); dynamic = true; }
        else return;
        _p++;
        if (string.IsNullOrWhiteSpace(name)) return;
        Add(cur, new CallStatement(Join(start.Span, t.Span), name, dynamic));
    }

    private void GoTo(ProgramBuilder cur)
    {
        var start = Tk(_p);
        var q = _p + 2;
        var targets = new List<string>();
        SourceSpan? firstEnd = null;
        while (Tk(q).Kind == TokenKind.Word && !IsW(q, "DEPENDING") && !IsReserved(Tk(q)))
        {
            targets.Add(Up(Tk(q).Text));
            firstEnd ??= Tk(q).Span;
            q++;
        }
        _p = Math.Max(q, _p + 2);
        if (targets.Count == 0) return;
        Add(cur, new GoToStatement(Join(start.Span, firstEnd!), targets));
    }

    // ---------- EXEC

    private void ExecBlock(ProgramBuilder cur, Token block)
    {
        var tokens = ExecFacts.Lex(block.Text);
        var language = ExecFacts.Language(tokens);
        if (language is null) return;
        if (!_execLanguages.Contains(language))
        {
            if (_skippedExec.Add(language)) _ctx.Diagnostics.Add(CobolTexts.CodeExecSkipped, string.Format(SyntaxTexts.ExecSkipped, language), block.Span);
            return;
        }
        if (language == "SQL")
        {
            var include = ExecFacts.SqlInclude(tokens);
            if (include is not null)
            {
                if (_knownIncludes.Add((block.Span.FilePath, include, block.Span.StartLine)))
                    IncludeMember(include, block.Span);
                return;
            }
            // any division: a DECLARE CURSOR sits in WORKING-STORAGE; with no paragraph open the program holds the statement
            foreach (var f in ExecFacts.Sql(tokens)) Add(cur, new SqlStatement(block.Span, f.Verb, f.Table));
        }
        else if (language == "CICS")
        {
            if (cur.Division != Division.Procedure) return;
            if (ExecFacts.Cics(tokens) is { } c) Add(cur, new CicsStatement(block.Span, c.Verb, c.Kind, c.Name, c.Dynamic));
        }
    }

    /// <summary>EXEC SQL INCLUDE: only a reference (no expansion). It uses the same lookup as COPY; a missing member gives one diagnostic and no edge, except a system include of the profile (no diagnostic).</summary>
    private void IncludeMember(string name, SourceSpan span)
    {
        var from = span.FilePath;
        var state = Source.SourceState.Of(_ctx);
        var found = state.Lookup(from, _ctx.Settings.Resolve(from), name);
        if (found.Count == 0 && _systemIncludes.Contains(Up(name))) return;   // a system include (SQLCA): the DBMS supplies it, no diagnostic, no edge
        if (found.Count == 0 && state.IncludeDiagnosed.Add((from, span.StartLine, span.StartColumn))) _ctx.Diagnostics.Add(CobolTexts.CodeCopyMissing, string.Format(Source.SourceTexts.CopyMissing, name), span);
        _copies.Add(new CopyReference(name, from, span, found.Count == 0 ? null : found[0], true, []));
    }

    // ---------- results

    private static ProgramModel Build(ProgramBuilder b)
    {
        for (var i = b.All.Count - 1; i >= 0; i--)
        {
            var it = b.All[i];
            it.Model = new DataItemModel(it.Level, it.Name, it.Span, it.Pic, it.Usage, it.Occurs, it.Redefines, it.Area, it.Copybook,
                it.Children.Select(c => c.Model!).ToList());
        }
        return new ProgramModel(b.Name, b.Span, b.Top.Select(i => i.Model!).ToList(), b.Files,
            b.Sections.Select(s => new SectionModel(s.Name, s.Span, s.Paragraphs.Select(p => new ParagraphModel(p.Name, p.Span, p.Statements)).ToList(), s.Statements)).ToList(),
            b.Paragraphs.Select(p => new ParagraphModel(p.Name, p.Span, p.Statements)).ToList(), b.Statements);
    }
}
