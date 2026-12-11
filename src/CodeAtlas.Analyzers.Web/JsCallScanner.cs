using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Web;

/// <summary>One recognised call: offsets in the text, the HTTP method, and the normalized path (null when dynamic).</summary>
internal sealed record RawCall(int Start, int End, string Method, string? Path);

internal sealed record ScanResult(IReadOnlyList<RawCall> Calls, bool TooMany);

/// <summary>
/// Single-pass, linear-time scanner for <c>fetch(...)</c> and <c>axios.get|post|put|delete|patch(...)</c>.
/// States: line comment, block comment, single and double quoted string, template literal with <c>${</c> nesting
/// (a nesting deeper than 16 makes the call dynamic), and code.
/// Regex literals are NOT parsed: a <c>/</c> is a comment start only as <c>//</c> or <c>/*</c> (the two-character rule),
/// otherwise it is an ordinary character (division). A regex that holds a quote or a comment start can therefore desync the scan.
/// A string ends at an unescaped newline (recovery); a string, template or call that is unterminated at the end gives no call site.
/// The paren stack, the template stack and the call list are all O(n) in memory and time. The method option search is bounded.
/// </summary>
internal static class JsCallScanner
{
    public const int MaxCalls = 20_000;
    public const int MaxTemplateDepth = 16;
    private const int OptionsWindow = 2048;

    private sealed class Call(int start, bool isFetch, string method, int openEnd)
    {
        public readonly int Start = start;
        public readonly bool IsFetch = isFetch;
        public string Method = method;
        public int End = -1;
        public int FallbackEnd = openEnd;
        public string? Literal;
        public bool Deep;
    }

    private sealed class Tpl(Call? owner)
    {
        public readonly Call? Owner = owner;
        public readonly StringBuilder? Sb = owner is null ? null : new StringBuilder();
        public bool InExpr;
        public int Brace;
        public int Rel; // deepest nesting of template literals below this one
    }

    private static readonly string[] AxiosMethods = ["get", "post", "put", "delete", "patch"];

    public static ScanResult Scan(string text)
    {
        var n = text.Length;
        var sites = new List<Call>();
        var parens = new List<Call?>();
        var tpls = new List<Tpl>();
        Call? awaitFirst = null, awaitDelim = null;
        var lastSig = ' ';
        var tooMany = false;
        var i = 0;

        bool Accept(Call c)
        {
            if (sites.Count >= MaxCalls) { tooMany = true; return false; }
            sites.Add(c);
            return true;
        }

        while (i < n)
        {
            var c = text[i];
            if (tpls.Count > 0 && !tpls[^1].InExpr)
            {
                var t = tpls[^1];
                if (c == '\\')
                {
                    if (i + 1 < n) t.Sb?.Append(text[i + 1]);
                    i += 2;
                }
                else if (c == '`')
                {
                    tpls.RemoveAt(tpls.Count - 1);
                    i++;
                    lastSig = '`';
                    if (tpls.Count > 0) tpls[^1].Rel = Math.Max(tpls[^1].Rel, t.Rel + 1);
                    if (t.Owner is { } o)
                    {
                        o.Literal = t.Sb!.ToString();
                        o.Deep = t.Rel + 1 > MaxTemplateDepth;
                        o.FallbackEnd = i;
                        awaitDelim = o;
                    }
                }
                else if (c == '$' && i + 1 < n && text[i + 1] == '{')
                {
                    t.InExpr = true;
                    t.Brace = 0;
                    t.Sb?.Append("${}");
                    i += 2;
                }
                else
                {
                    t.Sb?.Append(c);
                    i++;
                }
                continue;
            }

            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < n)
            {
                if (text[i + 1] == '/')
                {
                    var nl = text.AsSpan(i + 2).IndexOfAny('\n', '\r');
                    i = nl < 0 ? n : i + 2 + nl;
                    continue;
                }
                if (text[i + 1] == '*')
                {
                    var end = text.AsSpan(i + 2).IndexOf("*/", StringComparison.Ordinal);
                    i = end < 0 ? n : i + 2 + end + 2;
                    continue;
                }
            }

            // A significant token: it decides the pending call.
            if (awaitDelim is { } d)
            {
                awaitDelim = null;
                if (c == ',')
                {
                    if (d.IsFetch) d.Method = ScanMethod(text, i + 1);
                }
                else if (c != ')')
                {
                    d.Literal = null;
                }
                if (!Accept(d)) break;
            }
            Call? owner = null;
            if (awaitFirst is { } f)
            {
                awaitFirst = null;
                if (c is '"' or '\'' or '`') owner = f;
                else if (!Accept(f)) break;
            }

            switch (c)
            {
                case '"' or '\'':
                {
                    var sb = owner is null ? null : new StringBuilder();
                    var j = i + 1;
                    var closed = false;
                    while (j < n)
                    {
                        var ch = text[j];
                        if (ch == c) { closed = true; break; }
                        if (ch is '\n' or '\r') break;
                        if (ch == '\\')
                        {
                            if (j + 1 < n) sb?.Append(text[j + 1]);
                            j += 2;
                            continue;
                        }
                        sb?.Append(ch);
                        j++;
                    }
                    if (closed)
                    {
                        i = j + 1;
                        if (owner is not null)
                        {
                            owner.Literal = sb!.ToString();
                            owner.FallbackEnd = i;
                            awaitDelim = owner;
                        }
                    }
                    else i = Math.Min(j, n);
                    lastSig = c;
                    break;
                }
                case '`':
                    tpls.Add(new Tpl(owner));
                    i++;
                    lastSig = c;
                    break;
                case '(':
                    parens.Add(null);
                    i++;
                    lastSig = c;
                    break;
                case ')':
                    if (parens.Count > 0)
                    {
                        var call = parens[^1];
                        parens.RemoveAt(parens.Count - 1);
                        if (call is not null) call.End = i + 1;
                    }
                    i++;
                    lastSig = c;
                    break;
                case '{':
                    if (tpls.Count > 0) tpls[^1].Brace++;
                    i++;
                    lastSig = c;
                    break;
                case '}':
                    if (tpls.Count > 0)
                    {
                        if (tpls[^1].Brace == 0) tpls[^1].InExpr = false;
                        else tpls[^1].Brace--;
                    }
                    i++;
                    lastSig = c;
                    break;
                default:
                    if (IsIdent(c))
                    {
                        var j = i + 1;
                        while (j < n && IsIdent(text[j])) j++;
                        var next = lastSig == '.' ? null : MatchCall(text, i, j);
                        if (next is { } m)
                        {
                            parens.Add(m.Call);
                            awaitFirst = m.Call;
                            i = m.After;
                            lastSig = '(';
                        }
                        else
                        {
                            i = j;
                            lastSig = 'a';
                        }
                    }
                    else
                    {
                        i++;
                        lastSig = c;
                    }
                    break;
            }
        }

        var calls = new List<RawCall>(sites.Count);
        foreach (var s in sites)
            calls.Add(new RawCall(s.Start, s.End >= 0 ? s.End : s.FallbackEnd, s.Method, ResolvePath(s)));
        return new ScanResult(calls, tooMany);
    }

    private static bool IsIdent(char c) => c is '_' or '$' || char.IsLetterOrDigit(c);

    private static int SkipWs(string text, int k)
    {
        while (k < text.Length && char.IsWhiteSpace(text[k])) k++;
        return k;
    }

    private static (Call Call, int After)? MatchCall(string text, int start, int end)
    {
        var ident = text.AsSpan(start, end - start);
        if (ident.SequenceEqual("fetch"))
        {
            var k = SkipWs(text, end);
            return k < text.Length && text[k] == '(' ? (new Call(start, true, "GET", k + 1), k + 1) : null;
        }
        if (ident.SequenceEqual("axios"))
        {
            var k = SkipWs(text, end);
            if (k >= text.Length || text[k] != '.') return null;
            k = SkipWs(text, k + 1);
            var m = k;
            while (m < text.Length && IsIdent(text[m])) m++;
            string? method = null;
            foreach (var candidate in AxiosMethods)
                if (text.AsSpan(k, m - k).SequenceEqual(candidate)) method = candidate;
            if (method is null) return null;
            k = SkipWs(text, m);
            return k < text.Length && text[k] == '(' ? (new Call(start, false, method.ToUpperInvariant(), k + 1), k + 1) : null;
        }
        return null;
    }

    private static string? ResolvePath(Call call)
    {
        var lit = call.Literal;
        if (lit is null || call.Deep || lit.Contains('\\') || HttpPaths.IsDynamic(lit)) return null;
        if (lit.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || lit.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var rest = lit[(lit.IndexOf("://", StringComparison.Ordinal) + 3)..];
            var cut = rest.AsSpan().IndexOfAny('/', '?', '#');
            lit = cut >= 0 && rest[cut] == '/' ? rest[cut..] : "/";
        }
        return HttpPaths.Normalize(lit);
    }

    /// <summary>
    /// Looks for a <c>method</c> property in the first object literal of the second argument, in a window of
    /// <see cref="OptionsWindow"/> characters. White space and comments between the tokens are skipped.
    /// No second argument, <c>undefined</c> or <c>null</c> gives GET. A second argument that is not an object literal
    /// gives <c>*</c> (the method is unknown). An object without a <c>method</c> key gives GET (a spread is not read).
    /// A <c>method</c> value is literal only when a string or template literal (no <c>${</c>) is followed by <c>,</c> or <c>}</c>;
    /// any other value gives <c>*</c>. The last <c>method</c> key wins.
    /// A computed key (<c>[</c> in key position) gives <c>*</c>, before or after the method key.
    /// A spread (<c>...</c> in key position) after a method key gives <c>*</c>; before it, the spread is ignored.
    /// A spread operand is not a key. The scan reads the rest of the object after a method key, so a later override is seen.
    /// A search that reaches the end of the window gives the method found so far, or GET when none was found.
    /// </summary>
    private static string ScanMethod(string text, int from)
    {
        var limit = Math.Min(text.Length, from + OptionsWindow);
        var j = SkipTrivia(text, from, limit);
        if (j >= limit || text[j] == ')') return "GET";
        if (text[j] != '{') return IsNoOptions(text, j, limit) ? "GET" : "*";
        j++;
        var depth = 1;
        var expectKey = true;
        string? method = null;
        while (j < limit)
        {
            j = SkipTrivia(text, j, limit);
            if (j >= limit) return method ?? "GET";
            var c = text[j];
            if (depth == 1 && expectKey)
            {
                if (c == '[') return "*";
                if (IsSpread(text, j, limit))
                {
                    if (method is not null) method = "*";
                    expectKey = false;
                    j += 3;
                    continue;
                }
            }
            if (c is '"' or '\'' or '`')
            {
                if (!ReadQuoted(text, j, limit, out var end, out var content)) return method ?? "GET";
                var isKey = depth == 1 && expectKey;
                if (depth == 1) expectKey = false;
                j = end;
                if (isKey && content == "method")
                {
                    var k = SkipTrivia(text, j, limit);
                    if (k < limit && text[k] == ':')
                    {
                        method = ParseValue(text, k + 1, limit);
                        j = k + 1;
                    }
                }
                continue;
            }
            switch (c)
            {
                case '{' or '[' or '(': depth++; j++; continue;
                case '}' or ']' or ')':
                    if (--depth == 0) return method ?? "GET";
                    j++;
                    continue;
                case ',':
                    if (depth == 1) expectKey = true;
                    j++;
                    continue;
            }
            if (IsIdent(c))
            {
                var e = j + 1;
                while (e < limit && IsIdent(text[e])) e++;
                var isKey = depth == 1 && expectKey;
                if (depth == 1) expectKey = false;
                if (isKey && text.AsSpan(j, e - j).SequenceEqual("method"))
                {
                    var k = SkipTrivia(text, e, limit);
                    if (k < limit && text[k] == ':')
                    {
                        method = ParseValue(text, k + 1, limit);
                        j = k + 1;
                        continue;
                    }
                    if (k < limit && text[k] is ',' or '}') method = "*";
                }
                j = e;
                continue;
            }
            j++;
        }
        return method ?? "GET";
    }

    /// <summary>True when the three dots of a spread start at <paramref name="j"/> and fit before <paramref name="limit"/>.</summary>
    private static bool IsSpread(string text, int j, int limit) =>
        j + 3 <= limit && text.AsSpan(j, 3).SequenceEqual("...");

    private static readonly string[] NoOptionWords = ["undefined", "null"];

    /// <summary>True when the argument at <paramref name="j"/> is the word <c>undefined</c> or <c>null</c> alone, before a <c>,</c> or <c>)</c>.</summary>
    private static bool IsNoOptions(string text, int j, int limit)
    {
        foreach (var word in NoOptionWords)
        {
            if (j + word.Length > limit || !text.AsSpan(j, word.Length).SequenceEqual(word)) continue;
            var k = j + word.Length;
            if (k < limit && IsIdent(text[k])) return false;
            k = SkipTrivia(text, k, limit);
            return k < limit && text[k] is ',' or ')';
        }
        return false;
    }

    /// <summary>
    /// Skips white space and comments from <paramref name="k"/>. Returns the index of the next token, or
    /// <paramref name="limit"/> when the window ends first (this includes a comment that does not close in the window).
    /// </summary>
    private static int SkipTrivia(string text, int k, int limit)
    {
        while (k < limit)
        {
            if (char.IsWhiteSpace(text[k])) { k++; continue; }
            if (text[k] != '/' || k + 1 >= limit) return k;
            if (text[k + 1] == '/')
            {
                var nl = text.AsSpan(k + 2, limit - k - 2).IndexOfAny('\n', '\r');
                if (nl < 0) return limit;
                k += 2 + nl;
            }
            else if (text[k + 1] == '*')
            {
                var e = text.AsSpan(k + 2, limit - k - 2).IndexOf("*/", StringComparison.Ordinal);
                if (e < 0) return limit;
                k += 2 + e + 2;
            }
            else return k;
        }
        return limit;
    }

    // Reads a method value. It is literal only when a string or template (no ${) is followed by , or }; otherwise *.
    private static string ParseValue(string text, int k, int limit)
    {
        k = SkipTrivia(text, k, limit);
        if (k < limit && text[k] is '"' or '\'' or '`'
            && ReadQuoted(text, k, limit, out var end, out var content)
            && !(text[k] == '`' && content.Contains("${", StringComparison.Ordinal)))
        {
            var after = SkipTrivia(text, end, limit);
            if (after < limit && text[after] is ',' or '}') return HttpPaths.NormalizeMethod(content);
        }
        return "*";
    }

    // Reads a quoted string or template (no nesting) that starts at `start`; `end` is the index after the closing quote.
    private static bool ReadQuoted(string text, int start, int limit, out int end, out string content)
    {
        var q = text[start];
        var sb = new StringBuilder();
        for (var j = start + 1; j < limit; j++)
        {
            var ch = text[j];
            if (ch == q) { end = j + 1; content = sb.ToString(); return true; }
            if (q != '`' && ch is '\n' or '\r') break;
            if (ch == '\\' && j + 1 < limit) { sb.Append(text[++j]); continue; }
            sb.Append(ch);
        }
        end = limit;
        content = "";
        return false;
    }
}
