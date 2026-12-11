using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Local stand-in for the Core SchemaValidator: the rules this slice must meet on every fragment it emits.</summary>
internal static partial class SchemaChecks
{
    [GeneratedRegex(@"^[a-z][a-z0-9]*\.[A-Za-z][A-Za-z0-9_.-]*$")]
    private static partial Regex FacetKey();

    /// <summary>Node content as text; the Facets dictionary is compared by content, not by reference.</summary>
    private static string Content(Node n) =>
        string.Join('\u0001', n.Id, n.Kind, n.Name, n.Span, n.Extractor, n.ExtractorVersion,
            string.Join(';', n.Facets.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "=" + f.Value)));

    public static IReadOnlyList<string> Issues(params GraphFragment[] fragments)
    {
        var issues = new List<string>();
        var nodes = fragments.SelectMany(f => f.Nodes).ToList();
        foreach (var dup in nodes.GroupBy(n => n.Id, StringComparer.Ordinal).Where(g => g.Count() > 1 && g.Select(Content).Distinct(StringComparer.Ordinal).Count() > 1))
            issues.Add("duplicate node id with different content: " + dup.Key);
        var ids = nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var e in fragments.SelectMany(f => f.Edges))
        {
            if (!ids.Contains(e.From)) issues.Add("edge from missing node: " + e.From);
            if (!ids.Contains(e.To)) issues.Add("edge to missing node: " + e.To);
            foreach (var key in e.Facets.Keys.Where(k => !FacetKey().IsMatch(k))) issues.Add("bad edge facet key: " + key);
        }
        foreach (var n in nodes.Where(n => string.IsNullOrEmpty(n.Name))) issues.Add("empty node name: " + n.Id);
        foreach (var n in nodes)
            foreach (var key in n.Facets.Keys.Where(k => !FacetKey().IsMatch(k))) issues.Add("bad node facet key: " + key + " on " + n.Id);
        return issues;
    }

    /// <summary>Issues of the fragments and of the merged graph: no schema issue and no node with an empty Name anywhere.</summary>
    public static IReadOnlyList<string> Clean((Graph Graph, GraphFragment CSharp, GraphFragment WebForms) result) =>
        [.. Issues(result.CSharp, result.WebForms),
         .. result.Graph.Nodes.Where(n => string.IsNullOrEmpty(n.Name)).Select(n => "empty node name in graph: " + n.Id)];

    /// <summary>The same Id in two fragments must carry equal content (the builder merges them); a within-fragment duplicate is always an error.</summary>
    public static IReadOnlyList<string> DuplicateIdsInsideFragments(params GraphFragment[] fragments) =>
        fragments.SelectMany(f => f.Nodes.GroupBy(n => n.Id, StringComparer.Ordinal).Where(g => g.Count() > 1).Select(g => g.Key)).ToList();
}
