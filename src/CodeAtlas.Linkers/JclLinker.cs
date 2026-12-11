using CodeAtlas.Core;

namespace CodeAtlas.Linkers;

/// <summary>
/// Links JCL step <c>calls</c> edges to external program or proc names to COBOL program nodes
/// and to JCL proc nodes of other files, by upper-cased name. One candidate gives an Exact
/// <c>references</c> edge; several give Heuristic edges to all candidates.
/// </summary>
public sealed class JclLinker : ILinker
{
    private const string Extractor = "link:jcl-program";
    private const string ProgramPrefix = "ext::jcl:program:";
    private const string ProcPrefix = "ext::jcl:proc:";

    public string Id => "jcl-program";
    public string Version => "0.1.0";

    public GraphFragment Link(Graph graph, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var programs = Index(graph, "cobol.kind", "program");
        var procs = Index(graph, "jcl.kind", "proc");
        if (programs.Count == 0 && procs.Count == 0) return new GraphFragment([], [], []);

        var stepIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            if (node.Facets.TryGetValue("jcl.kind", out var kind) && kind == "step") stepIds.Add(node.Id);

        var edges = new List<Edge>();
        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge.Kind != EdgeKinds.Calls) continue;
            if (!stepIds.Contains(edge.From)) continue;

            string? name, facetKey;
            Dictionary<string, List<Node>> index;
            if (edge.To.StartsWith(ProgramPrefix, StringComparison.Ordinal))
            {
                name = edge.To[ProgramPrefix.Length..];
                facetKey = "jcl.program";
                index = programs;
            }
            else if (edge.To.StartsWith(ProcPrefix, StringComparison.Ordinal))
            {
                name = edge.To[ProcPrefix.Length..];
                facetKey = "jcl.proc";
                index = procs;
            }
            else continue;

            if (!index.TryGetValue(name.ToUpperInvariant(), out var candidates) || candidates.Count == 0) continue;

            if (candidates.Count == 1)
            {
                edges.Add(new Edge(edge.From, candidates[0].Id, EdgeKinds.References, edge.Span, Extractor,
                    Confidence.Exact, new Dictionary<string, string> { [facetKey] = name }));
            }
            else
            {
                foreach (var candidate in candidates)
                {
                    edges.Add(new Edge(edge.From, candidate.Id, EdgeKinds.References, edge.Span, Extractor,
                        Confidence.Heuristic,
                        new Dictionary<string, string>
                        {
                            [facetKey] = name,
                            ["jcl.candidates"] = candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        }));
                }
            }
        }
        return new GraphFragment([], edges, []);
    }

    private static Dictionary<string, List<Node>> Index(Graph graph, string facetKey, string facetValue)
    {
        var index = new Dictionary<string, List<Node>>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
        {
            if (node.Kind != NodeKinds.Callable) continue;
            if (!node.Facets.TryGetValue(facetKey, out var value) || value != facetValue) continue;
            var key = node.Name.ToUpperInvariant();
            if (!index.TryGetValue(key, out var list)) index[key] = list = [];
            list.Add(node);
        }
        foreach (var list in index.Values) list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return index;
    }
}
