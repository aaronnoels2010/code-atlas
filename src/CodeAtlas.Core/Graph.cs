namespace CodeAtlas.Core;

/// <summary>Immutable graph. Nodes by Id, edges by (From, Kind, To, Span), diagnostics by (Code, Span, Message, Extractor); all ordinal.</summary>
public sealed class Graph
{
    public IReadOnlyList<Node> Nodes { get; }
    public IReadOnlyList<Edge> Edges { get; }
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Sorts the input. The caller must pass items without exact duplicates (use <see cref="GraphBuilder"/>).</summary>
    public Graph(IEnumerable<Node> nodes, IEnumerable<Edge> edges, IEnumerable<Diagnostic> diagnostics)
    {
        Nodes = nodes.OrderBy(n => n.Id, StringComparer.Ordinal).ThenBy(Canonical.Line, StringComparer.Ordinal).ToList();
        Edges = edges.OrderBy(e => e, EdgeComparer.Instance).ToList();
        Diagnostics = diagnostics.OrderBy(d => d, DiagnosticComparer.Instance).ToList();
    }

    private sealed class EdgeComparer : IComparer<Edge>
    {
        public static readonly EdgeComparer Instance = new();
        public int Compare(Edge? x, Edge? y)
        {
            var c = string.CompareOrdinal(x!.From, y!.From); if (c != 0) return c;
            c = string.CompareOrdinal(x.Kind, y.Kind); if (c != 0) return c;
            c = string.CompareOrdinal(x.To, y.To); if (c != 0) return c;
            c = Canonical.CompareSpan(x.Span, y.Span); if (c != 0) return c;
            return string.CompareOrdinal(Canonical.Line(x), Canonical.Line(y));
        }
    }

    private sealed class DiagnosticComparer : IComparer<Diagnostic>
    {
        public static readonly DiagnosticComparer Instance = new();
        public int Compare(Diagnostic? x, Diagnostic? y)
        {
            var c = string.CompareOrdinal(x!.Code, y!.Code); if (c != 0) return c;
            c = Canonical.CompareSpan(x.Span, y.Span); if (c != 0) return c;
            c = string.CompareOrdinal(x.Message, y.Message); if (c != 0) return c;
            return string.CompareOrdinal(x.Extractor, y.Extractor);
        }
    }
}

public sealed class GraphBuilder
{
    private readonly Dictionary<string, (Node Node, string Line)> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Edge> _edges = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Diagnostic> _diagnostics = new(StringComparer.Ordinal);
    private string? _conflict;
    private readonly SortedSet<string> _conflicted = new(StringComparer.Ordinal);

    /// <summary>Adds a fragment. A conflicting node Id is reported by <see cref="Build"/>.</summary>
    public void Add(GraphFragment fragment)
    {
        foreach (var n in fragment.Nodes)
        {
            var line = Canonical.Line(n);
            if (!_nodes.TryGetValue(n.Id, out var existing)) _nodes[n.Id] = (n, line);
            else if (existing.Line != line) { _conflict ??= CoreTexts.NodeConflict(n.Id); _conflicted.Add(n.Id); }
        }
        foreach (var e in fragment.Edges) _edges.TryAdd(Canonical.Line(e), e);
        foreach (var d in fragment.Diagnostics) _diagnostics.TryAdd(Canonical.Line(d), d);
    }

    /// <summary>Like <see cref="Build"/>, but never throws on a conflict: the first added node of a conflicting Id is kept and the Id is listed once, sorted.</summary>
    public (Graph Graph, IReadOnlyList<string> ConflictedIds) BuildLenient() =>
        (new Graph(_nodes.Values.Select(v => v.Node), _edges.Values, _diagnostics.Values), _conflicted.ToList());

    public Graph Build()
    {
        if (_conflict is not null) throw new GraphConflictException(_conflict);
        return new Graph(_nodes.Values.Select(v => v.Node), _edges.Values, _diagnostics.Values);
    }
}
