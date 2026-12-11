using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>A parsed COPY statement. <see cref="EndLine"/> counts the lines after the first one that the statement reaches into.</summary>
internal sealed class CopyStatement
{
    public string? Name { get; set; }
    public SourceSpan Span { get; set; } = null!;
    public List<ReplacingPair> Pairs { get; } = [];
    /// <summary>Null when the REPLACING clause is fine; else the reason it is skipped.</summary>
    public string? ReplacingProblem { get; set; }
    public int EndLine { get; set; }
    public int EndOffset { get; set; }
}

/// <summary>Finds and parses COPY statements in logical lines. A hand scanner: linear, no regex, no recursion.</summary>
internal static class CopyStatements
{
    public const int MaxPairs = 50, MaxOperand = 256;

    private enum Kind { Word, Literal, Pseudo, Period, End }

    private readonly record struct Tok(Kind Kind, string Text, int Start, int End, int Line);

    /// <summary>Offset of the word COPY outside literals, scanning from <paramref name="from"/> (a position outside any literal), or -1.</summary>
    public static int FindCopy(string t, int from = 0)
    {
        if (t.AsSpan(from).IndexOf("COPY", StringComparison.OrdinalIgnoreCase) < 0) return -1;
        var inLiteral = false;
        var quote = ' ';
        for (var i = from; i < t.Length; i++)
        {
            var c = t[i];
            if (inLiteral)
            {
                if (c != quote) continue;
                if (i + 1 < t.Length && t[i + 1] == quote) i++; else inLiteral = false;
            }
            else if (c is '\'' or '"') { inLiteral = true; quote = c; }
            else if ((c is 'C' or 'c') && string.Compare(t, i, "COPY", 0, 4, StringComparison.OrdinalIgnoreCase) == 0
                     && (i == from || char.IsWhiteSpace(t[i - 1]) || t[i - 1] == '.')
                     && (i + 4 == t.Length || char.IsWhiteSpace(t[i + 4]) || t[i + 4] == '.')) return i;
        }
        return -1;
    }

    /// <summary>
    /// Parses the statement that starts at <paramref name="copyStart"/> of <c>lines[0]</c>. <paramref name="lines"/> is read lazily
    /// through <paramref name="lineAt"/> (index 0 is the first line, index k the k-th line after it, null past the end).
    /// </summary>
    public static CopyStatement Parse(Func<int, LogicalLine?> lineAt, int copyStart)
    {
        var first = lineAt(0)!;
        var r = new Reader(lineAt, copyStart + 4);
        var st = new CopyStatement();
        var last = new Tok(Kind.Word, "COPY", copyStart, copyStart + 4, 0);
        var name = r.Peek();
        if (name.Kind is Kind.Word or Kind.Literal)
        {
            r.Consume(name);
            st.Name = name.Kind == Kind.Literal ? Unquote(name.Text) : name.Text;
            last = name;
            ParseOptions(r, st, ref last);
        }
        else if (name.Kind == Kind.Period) r.Consume(name);
        r.Commit(st);
        var startPos = first.Locate(copyStart);
        var endSpan = lineAt(last.Line)!.LocateSpan(last.Start, last.End);
        st.Span = new SourceSpan(startPos.File, startPos.Line, startPos.Column, endSpan.EndLine, endSpan.EndColumn);
        return st;
    }

    private static void ParseOptions(Reader r, CopyStatement st, ref Tok last)
    {
        while (true)
        {
            var t = r.Peek();
            if (t.Kind == Kind.Period) { r.Consume(t); return; }
            if (t.Kind != Kind.Word) return;
            if (t.Text.Equals("OF", StringComparison.OrdinalIgnoreCase) || t.Text.Equals("IN", StringComparison.OrdinalIgnoreCase))
            {
                r.Consume(t);
                var lib = r.Peek();
                if (lib.Kind is not (Kind.Word or Kind.Literal)) { last = t; return; }
                r.Consume(lib);
                last = lib;
            }
            else if (t.Text.Equals("SUPPRESS", StringComparison.OrdinalIgnoreCase)) { r.Consume(t); last = t; }
            else if (t.Text.Equals("REPLACING", StringComparison.OrdinalIgnoreCase)) { r.Consume(t); last = t; ParseReplacing(r, st, ref last); }
            else return;
        }
    }

    private static void ParseReplacing(Reader r, CopyStatement st, ref Tok last)
    {
        var pairs = new List<ReplacingPair>();
        string? problem = null;
        var any = false;
        while (true)
        {
            var from = r.Peek();
            if (from.Kind is not (Kind.Pseudo or Kind.Word or Kind.Literal)) break;
            if (from.Kind != Kind.Pseudo && !r.NextIsBy(from)) break;
            r.Consume(from);
            any = true;
            var by = r.Peek();
            if (by.Kind != Kind.Word || !by.Text.Equals("BY", StringComparison.OrdinalIgnoreCase)) { problem = SourceTexts.ReasonNotSimple; last = from; break; }
            r.Consume(by);
            var to = r.Peek();
            if (to.Kind is not (Kind.Pseudo or Kind.Word or Kind.Literal)) { problem = SourceTexts.ReasonNotSimple; last = by; break; }
            r.Consume(to);
            last = to;
            var f = Operand(from);
            var t = Operand(to);
            if (f is null || t is null || f.Length == 0) problem ??= SourceTexts.ReasonNotSimple;
            else if (f.Length > MaxOperand || t.Length > MaxOperand) problem ??= SourceTexts.ReasonTooLarge;
            else if (pairs.Count < MaxPairs + 1) pairs.Add(new ReplacingPair(f, t));
        }
        if (!any) problem = SourceTexts.ReasonNotSimple;
        if (pairs.Count > MaxPairs) problem ??= SourceTexts.ReasonTooLarge;
        if (problem is null) st.Pairs.AddRange(pairs);
        st.ReplacingProblem = problem;
    }

    private static string? Operand(Tok t) => t.Kind switch
    {
        Kind.Pseudo => t.Text.Trim(),
        Kind.Literal => Unquote(t.Text),
        _ => t.Text,
    };

    private static string Unquote(string literal) =>
        literal.Length >= 2 && literal[^1] == literal[0] ? literal[1..^1] : literal.Length >= 1 ? literal[1..] : literal;

    /// <summary>Token reader over the lines of a statement. Peeking never moves the committed position.</summary>
    private sealed class Reader(Func<int, LogicalLine?> lineAt, int pos)
    {
        private int _line, _pos = pos;
        private int _consumedLine, _consumedPos = pos;
        private Tok? _peeked;
        private int _peekLine, _peekPos;

        public Tok Peek()
        {
            if (_peeked is null)
            {
                int l = _line, p = _pos;
                _peeked = Scan(ref l, ref p);
                _peekLine = l;
                _peekPos = p;
            }
            return _peeked.Value;
        }

        public void Consume(Tok t)
        {
            Peek();
            _line = _peekLine;
            _pos = _peekPos;
            _consumedLine = _line;
            _consumedPos = _pos;
            _peeked = null;
        }

        /// <summary>True when the token after <paramref name="t"/> is the word BY (a plain-word operand needs it).</summary>
        public bool NextIsBy(Tok t)
        {
            int l = _peekLine, p = _peekPos;
            var next = Scan(ref l, ref p);
            return next.Kind == Kind.Word && next.Text.Equals("BY", StringComparison.OrdinalIgnoreCase);
        }

        public void Commit(CopyStatement st)
        {
            st.EndLine = _consumedLine;
            st.EndOffset = _consumedPos;
        }

        private Tok Scan(ref int line, ref int p)
        {
            var count = 0;
            while (true)
            {
                var l = lineAt(line);
                if (l is null || ++count > 4096) return new Tok(Kind.End, "", 0, 0, line);
                var t = l.Text;
                while (p < t.Length && char.IsWhiteSpace(t[p])) p++;
                if (p >= t.Length) { line++; p = 0; continue; }
                return ScanToken(t, line, ref p);
            }
        }

        private static Tok ScanToken(string t, int line, ref int p)
        {
            var s = p;
            var c = t[s];
            if (c == '.' && (s + 1 == t.Length || char.IsWhiteSpace(t[s + 1]))) { p = s + 1; return new Tok(Kind.Period, ".", s, p, line); }
            if (c == '=' && s + 1 < t.Length && t[s + 1] == '=')
            {
                var close = t.IndexOf("==", s + 2, StringComparison.Ordinal);
                if (close < 0) { p = t.Length; return new Tok(Kind.Word, t[s..], s, p, line); }
                p = close + 2;
                return new Tok(Kind.Pseudo, t[(s + 2)..close], s, p, line);
            }
            if (c is '\'' or '"')
            {
                var i = s + 1;
                while (i < t.Length)
                {
                    if (t[i] == c) { if (i + 1 < t.Length && t[i + 1] == c) { i += 2; continue; } break; }
                    i++;
                }
                p = Math.Min(i + 1, t.Length);
                return new Tok(Kind.Literal, t[s..p], s, p, line);
            }
            var e = s;
            while (e < t.Length && !char.IsWhiteSpace(t[e])) e++;
            if (t[e - 1] == '.' && e - s > 1) e--;
            p = e;
            return new Tok(Kind.Word, t[s..e], s, e, line);
        }
    }
}
