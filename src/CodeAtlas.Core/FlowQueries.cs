namespace CodeAtlas.Core;

/// <summary>One node visit in a flow trace. <see cref="ViaEdge"/> is null only for the seed step.</summary>
public sealed record FlowStep(string NodeId, int Depth, Edge? ViaEdge);

/// <summary>One edge traversal on a shortest path. <c>Reversed</c> marks the incoming exposes step at an endpoint.</summary>
public sealed record FlowPathStep(string NodeId, Edge Edge, bool Reversed);

/// <summary>Result of <see cref="FlowQueries.FindPath"/>. <c>ReachedDepthLimit</c> distinguishes a path beyond
/// maxDepth from proven absence.</summary>
public sealed record FlowPathResult(
    IReadOnlyList<FlowPathStep> Steps, bool Found, bool TruncatedByCap, bool ReachedDepthLimit);

/// <summary>Result of <see cref="FlowQueries.TraceFlow"/>: ordered steps plus gap and cap reporting.
/// <c>UnresolvedEdges</c> holds every unresolved flow edge that starts at a visited node (discovery,
/// parallel, and frontier edges), not only discovery edges. <c>ExternalLeaves</c> holds visited external
/// nodes with no outgoing flow edges.</summary>
public sealed record FlowTraceResult(
    IReadOnlyList<FlowStep> Steps,
    bool SeedFound,
    bool TruncatedBySteps,
    bool TruncatedByVisitedCap,
    bool ReachedDepthLimit,
    IReadOnlyList<Edge> UnresolvedEdges,
    IReadOnlyList<string> ExternalLeaves);

/// <summary>Flow queries over <see cref="IGraphQuery"/> for general questions: entry points, flow trace, shortest path.</summary>
public static class FlowQueries
{
    /// <summary>Hard cap for visited nodes in one flow query.</summary>
    public const int MaxVisited = 5000;

    private static readonly string[] OutgoingKinds =
        [EdgeKinds.Contains, EdgeKinds.Calls, EdgeKinds.References, EdgeKinds.DependsOn, EdgeKinds.Consumes];

    /// <summary>All entry-point nodes in deterministic id order: endpoints (HTTP and UI routes, WebForms pages), JCL jobs,
    /// COBOL programs, ASP.NET HTTP handler methods (<c>dotnet.httpHandler</c>), and frontend root components. A frontend root is a <c>frontend-ts</c> callable or type
    /// with no incoming <c>calls</c> or <c>references</c> edge and at least one outgoing <c>calls</c>,
    /// <c>references</c>, or <c>depends_on</c> edge.</summary>
    public static IReadOnlyList<Node> EntryPoints(IGraphQuery query) =>
        query.AllNodes()
            .Where(n => Facet(n, CoreFacets.Test) != "true" && Facet(n, CoreFacets.Generated) != "true")
            .Where(n => n.Kind == NodeKinds.Endpoint
                || (n.Kind == NodeKinds.Callable
                    && (Facet(n, "jcl.kind") == "job" || Facet(n, "cobol.kind") == "program" || Facet(n, "dotnet.httpHandler") == "true"))
                || IsFrontendRoot(query, n))
            .OrderBy(n => n.Id, StringComparer.Ordinal)
            .ToList();

    private static bool IsFrontendRoot(IGraphQuery query, Node node)
    {
        if (node.Extractor != "frontend-ts") return false;
        if (node.Kind is not (NodeKinds.Callable or NodeKinds.Type)) return false;
        if (query.EdgesTo(node.Id, EdgeKinds.Calls).Count > 0) return false;
        if (query.EdgesTo(node.Id, EdgeKinds.References).Count > 0) return false;
        if (query.EdgesFrom(node.Id, EdgeKinds.Calls).Count == 0
            && query.EdgesFrom(node.Id, EdgeKinds.References).Count == 0
            && query.EdgesFrom(node.Id, EdgeKinds.DependsOn).Count == 0) return false;
        if (node.Kind == NodeKinds.Type)
            return Facet(node, "angular.component") == "true" || Facet(node, "vue.component") == "true";
        var tsKind = Facet(node, "ts.kind");
        if (tsKind is "method" or "signature" or "constructor") return false;
        if (node.Name.Length > 0 && char.IsUpper(node.Name[0])) return true;
        return query.EdgesFrom(node.Id, EdgeKinds.Calls)
            .Any(e => e.Facets.TryGetValue("react.jsx", out var jsx) && jsx == "true");
    }

    /// <summary>
    /// Breadth-first flow trace from <paramref name="seedId"/>. Step 0 is the seed.
    /// From an endpoint, incoming <c>exposes</c> edges come first in each layer (the handler). Then outgoing
    /// <c>contains</c>, <c>calls</c>, <c>references</c>, <c>depends_on</c>, and <c>consumes</c> edges
    /// from every visited node. Layer order is deterministic.
    /// <paramref name="maxSteps"/> bounds the steps after the seed. A missing seed gives empty steps
    /// with <c>SeedFound</c> false.
    /// </summary>
    public static FlowTraceResult TraceFlow(IGraphQuery query, string seedId, int maxDepth, int maxSteps)
    {
        if (query.GetNode(seedId) is null || maxSteps < 0)
            return new FlowTraceResult([], false, false, false, false, [], []);
        maxDepth = Math.Max(0, maxDepth);

        var steps = new List<FlowStep> { new(seedId, 0, null) };
        var visited = new HashSet<string>(StringComparer.Ordinal) { seedId };
        var frontier = new List<string> { seedId };
        var truncatedBySteps = false;
        var truncatedByVisitedCap = false;
        var reachedDepthLimit = maxDepth == 0 && Neighbors(query, frontier).Any(c => !visited.Contains(c.NeighborId));

        for (var depth = 1; depth <= maxDepth && frontier.Count > 0; depth++)
        {
            var candidates = Neighbors(query, frontier);
            if (depth == maxDepth && candidates.Any(c => !visited.Contains(c.NeighborId)))
                reachedDepthLimit = true;
            var layer = new List<string>();
            foreach (var (neighborId, edge, _) in candidates)
            {
                if (visited.Contains(neighborId)) continue;
                if (steps.Count - 1 >= maxSteps) { truncatedBySteps = true; break; }
                if (visited.Count >= MaxVisited) { truncatedByVisitedCap = true; break; }
                visited.Add(neighborId);
                steps.Add(new FlowStep(neighborId, depth, edge));
                layer.Add(neighborId);
            }
            if (truncatedBySteps || truncatedByVisitedCap) break;
            frontier = layer;
        }

        var visitedIds = steps.Select(s => s.NodeId).ToList();
        var unresolved = new List<Edge>();
        foreach (var id in visitedIds)
        {
            if (query.GetNode(id)?.Kind == NodeKinds.Endpoint)
                unresolved.AddRange(query.EdgesTo(id, EdgeKinds.Exposes));
            foreach (var kind in OutgoingKinds)
                unresolved.AddRange(query.EdgesFrom(id, kind));
        }

        return new FlowTraceResult(
            steps,
            true,
            truncatedBySteps,
            truncatedByVisitedCap,
            reachedDepthLimit,
            unresolved.Distinct()
                .Where(e => e.Confidence == Confidence.Unresolved)
                .OrderBy(e => e.From, StringComparer.Ordinal)
                .ThenBy(e => e.Kind, StringComparer.Ordinal)
                .ThenBy(e => e.To, StringComparer.Ordinal)
                .ThenBy(e => e.Span?.StartLine ?? 0)
                .ThenBy(e => e.Span?.StartColumn ?? 0)
                .ToList(),
            visitedIds
                .Where(id => query.GetNode(id)?.Kind == NodeKinds.External)
                .Where(id => OutgoingKinds.All(k => query.EdgesFrom(id, k).Count == 0))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList());
    }

    /// <summary>Shortest directed path from <paramref name="fromId"/> to <paramref name="toId"/> over the trace edges.
    /// The exposes step at an endpoint runs in reverse and carries <c>Reversed</c> true.</summary>
    public static FlowPathResult FindPath(IGraphQuery query, string fromId, string toId, int maxDepth)
    {
        if (query.GetNode(fromId) is null || query.GetNode(toId) is null)
            return new FlowPathResult([], false, false, false);
        if (fromId == toId) return new FlowPathResult([], true, false, false);
        maxDepth = Math.Max(0, maxDepth);

        var visited = new HashSet<string>(StringComparer.Ordinal) { fromId };
        var parent = new Dictionary<string, (Edge Edge, bool Reversed)>(StringComparer.Ordinal);
        var frontier = new List<string> { fromId };
        var reachedDepthLimit = maxDepth == 0 && Neighbors(query, frontier).Count > 0;

        for (var depth = 1; depth <= maxDepth && frontier.Count > 0; depth++)
        {
            var candidates = Neighbors(query, frontier);
            if (depth == maxDepth && candidates.Any(c => !visited.Contains(c.NeighborId)))
                reachedDepthLimit = true;
            var layer = new List<string>();
            foreach (var (neighborId, edge, reversed) in candidates)
            {
                if (!visited.Add(neighborId)) continue;
                parent[neighborId] = (edge, reversed);
                if (neighborId == toId)
                {
                    var steps = new List<FlowPathStep>();
                    for (var current = toId; current != fromId;)
                    {
                        var step = parent[current];
                        steps.Add(new FlowPathStep(current, step.Edge, step.Reversed));
                        current = step.Reversed ? step.Edge.To : step.Edge.From;
                    }
                    steps.Reverse();
                    return new FlowPathResult(steps, true, false, false);
                }
                layer.Add(neighborId);
                if (visited.Count >= MaxVisited) return new FlowPathResult([], false, true, reachedDepthLimit);
            }
            frontier = layer;
        }
        return new FlowPathResult([], false, false, reachedDepthLimit);
    }

    private static List<(string NeighborId, Edge Edge, bool Reversed)> Neighbors(
        IGraphQuery query, IReadOnlyList<string> frontier)
    {
        var candidates = new List<(string NeighborId, Edge Edge, bool Reversed)>();
        foreach (var nodeId in frontier.OrderBy(id => id, StringComparer.Ordinal))
        {
            if (query.GetNode(nodeId)?.Kind == NodeKinds.Endpoint)
                foreach (var edge in query.EdgesTo(nodeId, EdgeKinds.Exposes))
                    candidates.Add((edge.From, edge, true));
            foreach (var kind in OutgoingKinds)
                foreach (var edge in query.EdgesFrom(nodeId, kind))
                    candidates.Add((edge.To, edge, false));
        }
        return candidates
            .OrderBy(c => c.Reversed ? 0 : 1)
            .ThenBy(c => c.NeighborId, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.Kind, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.From, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.To, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.Extractor, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.Confidence)
            .ThenBy(c => c.Edge.Span?.FilePath, StringComparer.Ordinal)
            .ThenBy(c => c.Edge.Span?.StartLine ?? 0)
            .ThenBy(c => c.Edge.Span?.StartColumn ?? 0)
            .ThenBy(c => c.Edge.Span?.EndLine ?? 0)
            .ThenBy(c => c.Edge.Span?.EndColumn ?? 0)
            .ToList();
    }

    private static string? Facet(Node node, string key) =>
        node.Facets.TryGetValue(key, out var value) ? value : null;
}
