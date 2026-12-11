using CodeAtlas.Core;

namespace CodeAtlas.Linkers;

/// <summary>Links JavaScript HTTP call sites to ASP.NET endpoints by method and normalised path.</summary>
public sealed class HttpRouteLinker : ILinker
{
    private const string Extractor = "link:http-routes";
    private const string DynamicTarget = "ext::http <dynamic>";
    private const string Wildcard = "{}";
    private const int MaxCandidates = 16;

    public string Id => "http-routes";
    public string Version => "0.1.0";

    public GraphFragment Link(Graph graph, CancellationToken cancellationToken = default)
    {
        var endpoints = new Dictionary<string, TrieNode>(StringComparer.Ordinal);
        var calls = new List<Node>();
        foreach (var n in graph.Nodes)
        {
            if (n.Kind == NodeKinds.Endpoint)
            {
                var method = HttpPaths.NormalizeMethod(Facet(n, "http.method"));
                if (!endpoints.TryGetValue(method, out var root)) endpoints[method] = root = new TrieNode();
                root.Insert(Segments(Facet(n, "http.path") ?? "/"), n);
            }
            else if (n.Kind == NodeKinds.CallSite) calls.Add(n);
        }
        if (endpoints.Count == 0 && calls.Count == 0) return new GraphFragment([], [], []);
        calls.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));

        var methodRoots = endpoints.OrderBy(kv => kv.Key, StringComparer.Ordinal).ToList();
        var nodes = new Dictionary<string, Node>(StringComparer.Ordinal);
        var edges = new List<Edge>();
        var diagnostics = new List<Diagnostic>();
        var found = new List<Node>();

        foreach (var call in calls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var method = HttpPaths.NormalizeMethod(Facet(call, "http.method") ?? "*");
            var path = Facet(call, "http.path") ?? "<dynamic>";
            var dynamic = Facet(call, "http.dynamic") == "true" || Facet(call, "http.path") is null;
            var facets = new Dictionary<string, string> { ["http.method"] = method, ["http.path"] = path };

            if (dynamic)
            {
                edges.Add(Edge(call, DynamicTarget, Confidence.Unresolved, facets, nodes));
                diagnostics.Add(new Diagnostic("link.http-dynamic", LinkerTexts.HttpDynamic, call.Span, Extractor));
                continue;
            }

            found.Clear();
            var segments = Segments(path);
            foreach (var (m, root) in methodRoots)
            {
                if (method != "*" && m != method) continue;
                root.Collect(segments, 0, path, found, MaxCandidates + 1);
                if (found.Count > MaxCandidates) break;
            }
            if (found.Count > MaxCandidates)
            {
                edges.Add(Edge(call, $"ext::http {method} {path}", Confidence.Unresolved, facets, nodes));
                diagnostics.Add(new Diagnostic("link.http-too-many-candidates", LinkerTexts.HttpTooManyCandidates, call.Span, Extractor));
                continue;
            }
            var candidates = found.OrderBy(e => e.Id, StringComparer.Ordinal).ToList();

            if (candidates.Count == 0)
            {
                edges.Add(Edge(call, $"ext::http {method} {path}", Confidence.Unresolved, facets, nodes));
                diagnostics.Add(new Diagnostic("link.http-no-endpoint", LinkerTexts.HttpNoEndpoint, call.Span, Extractor));
            }
            else if (candidates.Count == 1 && method != "*" && HttpPaths.Match(Facet(candidates[0], "http.path") ?? "/", path) == PathMatch.Exact)
                edges.Add(Edge(call, candidates[0].Id, Confidence.Exact, facets, nodes));
            else
            {
                facets["http.candidates"] = candidates.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
                foreach (var c in candidates) edges.Add(Edge(call, c.Id, Confidence.Heuristic, new Dictionary<string, string>(facets), nodes));
            }
        }
        return new GraphFragment([.. nodes.Values], edges, diagnostics);
    }

    private static string? Facet(Node n, string key) => n.Facets.TryGetValue(key, out var v) ? v : null;

    private static string[] Segments(string path) => path.Split('/', StringSplitOptions.RemoveEmptyEntries);

    private static Edge Edge(Node call, string target, Confidence confidence, Dictionary<string, string> facets, Dictionary<string, Node> externals)
    {
        if (target.StartsWith("ext::", StringComparison.Ordinal) && !externals.ContainsKey(target))
            externals[target] = new Node(target, NodeKinds.External, target["ext::".Length..], null, Extractor, "0.1.0", new Dictionary<string, string>());
        return new Edge(call.Id, target, EdgeKinds.Consumes, call.Span, Extractor, confidence, facets);
    }

    /// <summary>Per-method segment trie. A <c>{}</c> segment is a wildcard on either side. Each endpoint is checked with <see cref="HttpPaths.Match"/>.</summary>
    private sealed class TrieNode
    {
        private Dictionary<string, TrieNode>? _children;
        private List<Node>? _endpoints;

        public void Insert(string[] segments, Node endpoint)
        {
            var node = this;
            foreach (var s in segments)
            {
                node._children ??= new Dictionary<string, TrieNode>(StringComparer.Ordinal);
                if (!node._children.TryGetValue(s, out var next)) node._children[s] = next = new TrieNode();
                node = next;
            }
            (node._endpoints ??= []).Add(endpoint);
        }

        /// <summary>Adds matching endpoints to <paramref name="result"/> and stops when it holds <paramref name="max"/> items.</summary>
        public void Collect(string[] segments, int index, string callPath, List<Node> result, int max)
        {
            if (result.Count >= max) return;
            if (index == segments.Length)
            {
                if (_endpoints is null) return;
                foreach (var endpoint in _endpoints)
                {
                    if (result.Count >= max) return;
                    if (HttpPaths.Match(Facet(endpoint, "http.path") ?? "/", callPath) != PathMatch.None) result.Add(endpoint);
                }
                return;
            }
            if (_children is null) return;
            var s = segments[index];
            if (s == Wildcard)
            {
                foreach (var child in _children.Values)
                {
                    if (result.Count >= max) return;
                    child.Collect(segments, index + 1, callPath, result, max);
                }
                return;
            }
            if (_children.TryGetValue(s, out var exact)) exact.Collect(segments, index + 1, callPath, result, max);
            if (result.Count < max && _children.TryGetValue(Wildcard, out var wild)) wild.Collect(segments, index + 1, callPath, result, max);
        }
    }
}
