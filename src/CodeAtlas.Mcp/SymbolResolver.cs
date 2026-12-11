using CodeAtlas.Core;

namespace CodeAtlas.Mcp;

/// <summary>Resolves an Id or a dotted name to graph nodes. Shared by the MCP server and the CLI.</summary>
public static class SymbolResolver
{
    public static IReadOnlyList<Node> Resolve(IGraphQuery query, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return [];
        if (query.GetNode(text) is { } exact) return [exact];

        var wanted = StripParameters(text).Split('.');
        if (wanted.Any(s => s.Length == 0)) return [];

        return query.Search(wanted[^1], null, int.MaxValue)
            .Where(n => n.Kind is NodeKinds.Callable or NodeKinds.Type or NodeKinds.Field or NodeKinds.Property && EndsWith(Descriptors(n.Id), wanted))
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToList();
    }

    private static string StripParameters(string s)
    {
        var open = s.IndexOf('(');
        return s.EndsWith(')') && open > 0 ? s[..open] : s;
    }

    /// <summary>The Id after the second ':' split on '/', with the parameter list removed from the last segment.</summary>
    private static string[] Descriptors(string id)
    {
        var first = id.IndexOf(':');
        var second = first < 0 ? -1 : id.IndexOf(':', first + 1);
        if (second < 0) return [];
        return StripParameters(id[(second + 1)..]).Split('/');
    }

    private static bool EndsWith(string[] path, string[] suffix) =>
        path.Length >= suffix.Length && path.AsSpan(path.Length - suffix.Length).SequenceEqual(suffix);
}
