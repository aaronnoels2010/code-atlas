namespace CodeAtlas.Core;

public interface IGraphQuery
{
    IReadOnlyList<Node> AllNodes();
    Node? GetNode(string id);
    IReadOnlyList<Node> Search(string text, string? kind = null, int limit = 50);
    IReadOnlyList<Edge> Callers(string id);
    IReadOnlyList<Edge> Callees(string id);
    IReadOnlyList<Edge> EdgesFrom(string id, string? kind = null);
    IReadOnlyList<Edge> EdgesTo(string id, string? kind = null);
}

public sealed class InMemoryGraphQuery : IGraphQuery
{
    private readonly Graph _graph;
    private readonly Dictionary<string, Node> _nodes;
    private readonly ILookup<string, Edge> _from;
    private readonly ILookup<string, Edge> _to;

    public InMemoryGraphQuery(Graph graph)
    {
        _graph = graph;
        _nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        _from = graph.Edges.ToLookup(e => e.From, StringComparer.Ordinal);
        _to = graph.Edges.ToLookup(e => e.To, StringComparer.Ordinal);
    }

    public IReadOnlyList<Node> AllNodes() => _graph.Nodes;

    public Node? GetNode(string id) => _nodes.GetValueOrDefault(id);

    public IReadOnlyList<Node> Search(string text, string? kind = null, int limit = 50) =>
        _graph.Nodes
            .Where(n => (kind is null || n.Kind == kind)
                && (n.Name.Contains(text, StringComparison.OrdinalIgnoreCase) || n.Id.Contains(text, StringComparison.OrdinalIgnoreCase)))
            .Take(Math.Max(0, limit)).ToList();

    public IReadOnlyList<Edge> Callers(string id) => EdgesTo(id, EdgeKinds.Calls);
    public IReadOnlyList<Edge> Callees(string id) => EdgesFrom(id, EdgeKinds.Calls);
    public IReadOnlyList<Edge> EdgesFrom(string id, string? kind = null) => _from[id].Where(e => kind is null || e.Kind == kind).ToList();
    public IReadOnlyList<Edge> EdgesTo(string id, string? kind = null) => _to[id].Where(e => kind is null || e.Kind == kind).ToList();
}
