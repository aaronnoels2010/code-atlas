using System.Text;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>A word, a literal (unquoted, quotes un-doubled) or a punctuation character of the raw text of an EXEC block.</summary>
internal readonly record struct ExecToken(char Kind, string Text)
{
    public const char Word = 'W', Literal = 'L', Punct = 'P';
    public bool IsWord(string word) => Kind == Word && string.Equals(Text, word, StringComparison.OrdinalIgnoreCase);
    public bool IsPunct(char c) => Kind == Punct && Text.Length == 1 && Text[0] == c;
}

internal sealed record SqlFact(string Verb, string Table);

internal sealed record CicsFact(string Verb, string Kind, string Name, bool Dynamic);

/// <summary>Reads facts out of the raw text of EXEC SQL and EXEC CICS blocks. Linear, no regex, never throws for any text.</summary>
internal static class ExecFacts
{
    private static readonly HashSet<string> SqlStop = new(StringComparer.OrdinalIgnoreCase)
    {
        "SELECT", "WHERE", "GROUP", "ORDER", "HAVING", "UNION", "EXCEPT", "INTERSECT", "FETCH", "FOR", "WITH", "JOIN", "INNER", "LEFT", "RIGHT",
        "FULL", "CROSS", "NATURAL", "OUTER", "ON", "USING", "SET", "VALUES", "INTO", "FROM", "WHEN", "THEN", "LIMIT", "OFFSET", "OPTIMIZE",
        "TABLE", "LATERAL", "ONLY", "UNNEST", "AND", "OR", "NOT", "END-EXEC", "QUERYNO", "SKIP", "READ", "UR", "CS", "RS", "RR",
    };

    public static List<ExecToken> Lex(string raw)
    {
        var tokens = new List<ExecToken>();
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c is '\'' or '"')
            {
                var sb = new StringBuilder();
                i++;
                while (i < raw.Length)
                {
                    if (raw[i] == c)
                    {
                        if (i + 1 < raw.Length && raw[i + 1] == c) { sb.Append(c); i += 2; continue; }
                        i++;
                        break;
                    }
                    sb.Append(raw[i]);
                    i++;
                }
                tokens.Add(new ExecToken(ExecToken.Literal, sb.ToString()));
                continue;
            }
            if (IsStart(c) || IsHardStray(raw, i))
            {
                var s = i;
                i++;
                while (i < raw.Length)
                {
                    if (CobolScanner.IsSoft(raw[i]))
                    {
                        var e = i + 1;
                        while (e < raw.Length && CobolScanner.IsSoft(raw[e])) e++;   // the whole run is looked at once
                        if (e >= raw.Length || !ContinuesWord(raw, e)) break;   // at the edge of the word: white space
                        i = e;
                        continue;
                    }
                    if (raw[i] == '.' && i + 1 < raw.Length && (IsStart(raw[i + 1]) || IsHardStray(raw, i + 1))) { i++; continue; }
                    if (!ContinuesWord(raw, i)) break;
                    i++;
                }
                tokens.Add(new ExecToken(ExecToken.Word, raw[s..i]));
                continue;
            }
            tokens.Add(new ExecToken(ExecToken.Punct, c.ToString()));
            i++;
        }
        return tokens;
    }

    private static bool IsStart(char c) => char.IsLetterOrDigit(c) || c is '_' or '#' or '@' or '$';

    private static bool IsPart(char c) => IsStart(c) || c == '-';

    /// <summary>A hard stray: a character <see cref="CobolScanner.IsStray"/> that is not white space. It is part of a word at the start, in the middle and at the end.</summary>
    private static bool IsHardStray(string text, int i) => CobolScanner.IsStray(text, i) && !char.IsWhiteSpace(text[i]);

    /// <summary>An EXEC word character: a letter, digit, '_', '#', '@', '$' or '-' (the ExecFacts set), or a hard stray.</summary>
    private static bool ContinuesWord(string raw, int j) => IsPart(raw[j]) || IsHardStray(raw, j);

    /// <summary>The language (upper case) of an EXEC block, or null when the text has no word after EXEC.</summary>
    public static string? Language(IReadOnlyList<ExecToken> tokens) =>
        tokens.Count >= 2 && tokens[0].IsWord("EXEC") && tokens[1].Kind == ExecToken.Word ? tokens[1].Text.ToUpperInvariant() : null;

    /// <summary>The member of <c>EXEC SQL INCLUDE x</c>, or null when the block is not an INCLUDE.</summary>
    public static string? SqlInclude(IReadOnlyList<ExecToken> t) =>
        t.Count >= 4 && t[2].IsWord("INCLUDE") && t[3].Kind == ExecToken.Word ? t[3].Text.ToUpperInvariant() : null;

    public static List<SqlFact> Sql(IReadOnlyList<ExecToken> t)
    {
        var facts = new List<SqlFact>();
        if (t.Count < 3 || t[2].Kind != ExecToken.Word) return facts;
        var verb = t[2].Text.ToUpperInvariant() switch
        {
            "SELECT" or "WITH" => "select",
            "INSERT" => "insert",
            "UPDATE" => "update",
            "DELETE" => "delete",
            "MERGE" => "merge",
            "DECLARE" => "declare",
            _ => null,
        };
        if (verb is null) return facts;
        var seen = new HashSet<(string, string)>();
        var deleteDone = false;
        var intoDone = false;
        var i = 3;
        if (verb == "update") i = ReadTable(t, 3, "update", false, facts, seen);
        var depth = 0;
        var selectDepths = new HashSet<int>();   // the parenthesis depths that hold a SELECT: a FROM there is a table clause
        while (i < t.Count)
        {
            var w = t[i];
            if (w.IsPunct('(')) { depth++; i++; continue; }
            if (w.IsPunct(')')) { selectDepths.Remove(depth); depth = Math.Max(0, depth - 1); i++; continue; }
            if (w.Kind != ExecToken.Word) { i++; continue; }
            if (w.IsWord("SELECT")) selectDepths.Add(depth);
            if (w.IsWord("FROM") && (depth == 0 || selectDepths.Contains(depth)))
            {
                var kind = verb == "delete" && !deleteDone ? "delete" : verb == "declare" ? "declare" : "select";
                deleteDone = true;
                i = ReadTable(t, i + 1, kind, true, facts, seen);
            }
            else if (w.IsWord("JOIN")) i = ReadTable(t, i + 1, verb == "declare" ? "declare" : "select", false, facts, seen);
            else if (w.IsWord("INTO") && !intoDone && verb is "insert" or "merge") { intoDone = true; i = ReadTable(t, i + 1, verb, false, facts, seen); }
            else if (w.IsWord("USING") && verb == "merge") i = ReadTable(t, i + 1, "select", false, facts, seen);
            else i++;
        }
        return facts;
    }

    /// <summary>Reads one table (and an optional alias, and with <paramref name="list"/> the comma-separated tables after it). Returns the index to continue at.</summary>
    private static int ReadTable(IReadOnlyList<ExecToken> t, int j, string kind, bool list, List<SqlFact> facts, HashSet<(string, string)> seen)
    {
        while (j < t.Count)
        {
            var name = t[j];
            if (name.Kind != ExecToken.Word || SqlStop.Contains(name.Text) || (!char.IsLetter(name.Text[0]) && name.Text[0] is not ('_' or '#' or '@' or '$') && !IsHardStray(name.Text, 0))) return j;
            var table = name.Text.ToUpperInvariant();
            if (seen.Add((kind, table))) facts.Add(new SqlFact(kind, table));
            j++;
            if (j < t.Count && t[j].IsWord("AS")) j++;
            if (j < t.Count && t[j].Kind == ExecToken.Word && !SqlStop.Contains(t[j].Text)) j++;
            if (list && j < t.Count && t[j].IsPunct(',')) { j++; continue; }
            return j;
        }
        return j;
    }

    public static CicsFact? Cics(IReadOnlyList<ExecToken> t)
    {
        if (t.Count < 3 || t[2].Kind != ExecToken.Word) return null;
        var verb = t[2].Text.ToLowerInvariant();
        string[] optionNames;
        string kind;
        switch (verb)
        {
            case "link" or "xctl" or "load": optionNames = ["PROGRAM"]; kind = "program"; break;
            case "start": optionNames = ["TRANSID"]; kind = "transid"; break;
            case "read" or "write" or "rewrite" or "delete": optionNames = ["FILE", "DATASET"]; kind = "file"; break;
            case "readq" or "writeq": optionNames = ["QUEUE", "QNAME"]; kind = "queue"; break;
            default: return null;
        }
        for (var i = 3; i + 2 < t.Count; i++)
        {
            if (t[i].Kind != ExecToken.Word || !t[i + 1].IsPunct('(')) continue;
            if (!optionNames.Any(o => t[i].IsWord(o))) continue;
            // the value is a single literal or a single word before the closing parenthesis
            if (i + 3 >= t.Count || !t[i + 3].IsPunct(')')) return null;
            var v = t[i + 2];
            if (v.Kind == ExecToken.Literal)
            {
                var name = v.Text.Trim().ToUpperInvariant();
                return name.Length == 0 ? null : new CicsFact(verb, kind, name, false);
            }
            if (v.Kind == ExecToken.Word && kind == "program") return new CicsFact(verb, kind, v.Text.ToUpperInvariant(), true);
            return null;
        }
        return null;
    }

    /// <summary>The text between the quotes of a COBOL literal token (prefix and delimiters removed, doubled quotes undone).</summary>
    public static string LiteralValue(string raw)
    {
        var start = raw.IndexOfAny(['\'', '"']);
        if (start < 0) return raw;
        var q = raw[start];
        var sb = new StringBuilder();
        for (var i = start + 1; i < raw.Length; i++)
        {
            if (raw[i] == q)
            {
                if (i + 1 < raw.Length && raw[i + 1] == q) { sb.Append(q); i++; continue; }
                break;
            }
            sb.Append(raw[i]);
        }
        return sb.ToString();
    }
}
