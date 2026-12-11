using CodeAtlas.Core;

namespace CodeAtlas.Mcp;

internal sealed record TraversalHit(string NodeId, int Depth, Edge DiscoveryEdge);

internal sealed record TraversalResult(IReadOnlyList<TraversalHit> Hits, bool TruncatedByCap);

/// <summary>Deterministic breadth-first traversal over one edge kind.</summary>
internal static class Traversal
{
    internal const int MaxVisited = FlowQueries.MaxVisited;

    /// <summary>
    /// Follows incoming edges (<paramref name="followIncoming"/> true) or outgoing edges from <paramref name="startId"/>.
    /// Each frontier layer is processed in node-id order, and the discoveries of a layer are sorted by neighbor id before they are appended.
    /// <see cref="TraversalResult.Hits"/> is therefore ordered by depth, then by id. Discovery of a node uses the first edge in that deterministic order.
    /// </summary>
    internal static TraversalResult Traverse(IGraphQuery query, string startId, bool followIncoming, string edgeKind, int maxDepth)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal) { startId };
        var hits = new List<TraversalHit>();
        var frontier = new List<string> { startId };
        var truncatedByCap = false;

        for (var depth = 1; depth <= maxDepth && frontier.Count > 0 && !truncatedByCap; depth++)
        {
            var candidates = new List<(string NeighborId, Edge Edge)>();
            foreach (var nodeId in frontier.OrderBy(id => id, StringComparer.Ordinal))
            {
                var edges = followIncoming ? query.EdgesTo(nodeId, edgeKind) : query.EdgesFrom(nodeId, edgeKind);
                foreach (var edge in edges)
                {
                    var neighborId = followIncoming ? edge.From : edge.To;
                    if (!visited.Contains(neighborId)) candidates.Add((neighborId, edge));
                }
            }

            var discoveries = candidates
                .OrderBy(c => c.NeighborId, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.From, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.Kind, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.To, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.Span?.StartLine ?? 0)
                .ThenBy(c => c.Edge.Span?.StartColumn ?? 0)
                .ToList();

            var nextFrontier = new List<string>();
            var seenInLayer = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (neighborId, edge) in discoveries)
            {
                if (!seenInLayer.Add(neighborId)) continue;
                if (hits.Count >= MaxVisited) { truncatedByCap = true; break; }
                visited.Add(neighborId);
                hits.Add(new TraversalHit(neighborId, depth, edge));
                nextFrontier.Add(neighborId);
            }
            frontier = nextFrontier;
        }

        return new TraversalResult(hits, truncatedByCap);
    }
}
