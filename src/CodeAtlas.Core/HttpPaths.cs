using System.Text;

namespace CodeAtlas.Core;

public enum PathMatch { None, Exact, Heuristic }

/// <summary>Normalizes and compares HTTP path templates. Linear time: a group scan never leaves its segment and aborts at depth 9.</summary>
public static class HttpPaths
{
    private const int MaxGroupDepth = 8;
    private const string Wildcard = "{}";

    public static string Normalize(string template)
    {
        var span = template.AsSpan();
        span = span.Trim();
        if (span.StartsWith("~/", StringComparison.Ordinal)) span = span[2..];

        var sb = new StringBuilder(span.Length + 1);
        sb.Append('/');
        for (var i = 0; i < span.Length;)
        {
            var c = span[i];
            if (c == '\\') return template;
            if (c is '?' or '#') break; // query or fragment starts; a '?' inside a matched group, as in {id?}, never gets here
            if (c == '/')
            {
                if (sb[^1] != '/') sb.Append('/');
                i++;
                continue;
            }
            var open = c == '{' ? i : c == '$' && i + 1 < span.Length && span[i + 1] == '{' ? i + 1 : -1;
            if (open >= 0)
            {
                var end = FindGroupEnd(span, open);
                if (end >= 0)
                {
                    sb.Append(Wildcard);
                    i = end + 1;
                    continue;
                }
            }
            sb.Append(char.ToLowerInvariant(c));
            i++;
        }
        while (sb.Length > 1 && (sb[^1] == '/' || char.IsWhiteSpace(sb[^1]))) sb.Length--;
        return sb.ToString();
    }

    // Returns the index of the closing brace for the '{' at `open`, or -1 when unbalanced, deeper than the cap, or past the segment end.
    private static int FindGroupEnd(ReadOnlySpan<char> span, int open)
    {
        var depth = 1;
        for (var j = open + 1; j < span.Length; j++)
        {
            switch (span[j])
            {
                case '/': return -1;
                case '{':
                    if (++depth > MaxGroupDepth) return -1;
                    break;
                case '}':
                    if (--depth == 0) return j;
                    break;
            }
        }
        return -1;
    }

    public static string NormalizeMethod(string? method) =>
        string.IsNullOrWhiteSpace(method) ? "GET" : method.Trim().ToUpperInvariant();

    public static bool IsDynamic(string template)
    {
        if (template.Length == 0) return true;
        if (template[0] == '/'
            || template.StartsWith("~/", StringComparison.Ordinal)
            || template.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || template.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return false;
        return !(char.IsAsciiLetterOrDigit(template[0]) && !template.Contains("${", StringComparison.Ordinal));
    }

    public static PathMatch Match(string endpointPath, string callPath)
    {
        var a = endpointPath.AsSpan().TrimStart('/');
        var b = callPath.AsSpan().TrimStart('/');
        if (a.IsEmpty && b.IsEmpty) return PathMatch.Exact;
        if (a.IsEmpty || b.IsEmpty) return PathMatch.None;

        var heuristic = false;
        while (true)
        {
            var sa = Next(ref a, out var moreA);
            var sb = Next(ref b, out var moreB);
            if (moreA != moreB) return PathMatch.None;
            if (!sa.SequenceEqual(sb))
            {
                if (!sa.SequenceEqual(Wildcard) && !sb.SequenceEqual(Wildcard)) return PathMatch.None;
                heuristic = true;
            }
            if (!moreA) return heuristic ? PathMatch.Heuristic : PathMatch.Exact;
        }
    }

    private static ReadOnlySpan<char> Next(ref ReadOnlySpan<char> rest, out bool more)
    {
        var slash = rest.IndexOf('/');
        if (slash < 0)
        {
            var last = rest;
            rest = default;
            more = false;
            return last;
        }
        var segment = rest[..slash];
        rest = rest[(slash + 1)..];
        more = true;
        return segment;
    }
}
