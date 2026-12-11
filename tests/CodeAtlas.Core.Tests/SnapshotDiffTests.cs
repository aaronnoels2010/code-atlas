using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class SnapshotDiffTests
{
    private static readonly SourceSpan S1 = new("a.cs", 1, 1, 1, 5), S2 = new("a.cs", 2, 1, 2, 5);

    private static Node Nd(string id, string name = "n", SourceSpan? span = null, string kind = NodeKinds.Callable, params (string, string)[] facets) =>
        new(id, kind, name, span, "t", "1", facets.ToDictionary(f => f.Item1, f => f.Item2));

    private static Edge Ed(string from, string to, SourceSpan? span = null, Confidence c = Confidence.Exact) =>
        new(from, to, EdgeKinds.Calls, span, "t", c, NoFacets);

    private static DiffResult D(GraphFragment a, GraphFragment b) => SnapshotDiff.Compare(Build(a), Build(b));

    [Fact]
    public void Identical_graphs_are_empty()
    {
        var r = D(Sample1(), Sample1());
        Assert.True(r.IsEmpty(false));
        Assert.True(r.IsEmpty(true));
    }

    [Fact]
    public void Added_and_removed_nodes_sorted()
    {
        var r = D(F([Nd("b"), Nd("z")]), F([Nd("b"), Nd("y"), Nd("a")]));
        Assert.Equal(["a", "y"], r.AddedNodes);
        Assert.Equal(["z"], r.RemovedNodes);
        Assert.False(r.IsEmpty(true));
    }

    [Fact]
    public void Changed_name_and_facets_listed_with_fields()
    {
        var r = D(F([Nd("a", "x"), Nd("b", facets: ("core.k", "1"))]), F([Nd("a", "y"), Nd("b", facets: ("core.k", "2"))]));
        Assert.Equal(2, r.ChangedNodes.Count);
        Assert.Equal(new NodeChange("a", ["name"]), r.ChangedNodes[0], NodeChangeComparer.Instance);
        Assert.Equal(["facets"], r.ChangedNodes[1].Fields);
        Assert.Empty(r.MovedNodes);
    }

    [Fact]
    public void Changed_fields_are_sorted_and_span_plus_name_is_changed_not_moved()
    {
        var before = F([new Node("a", "callable", "x", S1, "e1", "1", NoFacets)]);
        var after = F([new Node("a", "type", "y", S2, "e2", "2", NoFacets)]);
        var r = D(before, after);
        Assert.Empty(r.MovedNodes);
        Assert.Equal(["extractor", "extractorVersion", "kind", "name"], r.ChangedNodes[0].Fields.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Span_only_change_is_moved()
    {
        var r = D(F([Nd("a", span: S1)]), F([Nd("a", span: S2)]));
        Assert.Equal(["a"], r.MovedNodes);
        Assert.Empty(r.ChangedNodes);
        Assert.True(r.IsEmpty(true));
        Assert.False(r.IsEmpty(false));
    }

    [Fact]
    public void Edge_added_and_removed()
    {
        var r = D(F([Nd("a"), Nd("b"), Nd("c")], [Ed("a", "b")]), F([Nd("a"), Nd("b"), Nd("c")], [Ed("a", "c")]));
        Assert.Equal([new EdgeKey("a", "calls", "c")], r.AddedEdges);
        Assert.Equal([new EdgeKey("a", "calls", "b")], r.RemovedEdges);
    }

    [Fact]
    public void Edge_confidence_change_is_one_removed_and_one_added()
    {
        var n = new[] { Nd("a"), Nd("b") };
        var r = D(F(n, [Ed("a", "b", c: Confidence.Exact)]), F(n, [Ed("a", "b", c: Confidence.Heuristic)]));
        Assert.Equal([new EdgeKey("a", "calls", "b")], r.AddedEdges);
        Assert.Equal([new EdgeKey("a", "calls", "b")], r.RemovedEdges);
        Assert.Empty(r.MovedEdges);
    }

    [Fact]
    public void Identical_content_edges_with_different_spans_are_a_multiset()
    {
        var n = new[] { Nd("a"), Nd("b") };
        var before = F(n, [Ed("a", "b", S1), Ed("a", "b", S2)]);
        Assert.True(D(before, before).IsEmpty(false));
        var after = F(n, [Ed("a", "b", S1)]);
        var r = D(before, after);
        Assert.Equal([new EdgeKey("a", "calls", "b")], r.RemovedEdges);
        Assert.Empty(r.AddedEdges);
        Assert.Empty(r.MovedEdges);
        var r2 = D(after, before);
        Assert.Equal([new EdgeKey("a", "calls", "b")], r2.AddedEdges);
    }

    [Fact]
    public void Edge_span_only_change_is_moved()
    {
        var n = new[] { Nd("a"), Nd("b") };
        var r = D(F(n, [Ed("a", "b", S1)]), F(n, [Ed("a", "b", S2)]));
        Assert.Equal([new EdgeKey("a", "calls", "b")], r.MovedEdges);
        Assert.Empty(r.AddedEdges);
        Assert.Empty(r.RemovedEdges);
        Assert.True(r.IsEmpty(true));
        Assert.False(r.IsEmpty(false));
    }

    [Fact]
    public void Diagnostics_added_removed_and_span_ignored()
    {
        var d1 = new Diagnostic("X1", "m", S1, "t");
        var r = D(F(diags: [d1, new Diagnostic("X2", "gone", null, "t")]), F(diags: [new Diagnostic("X1", "m", S2, "t"), new Diagnostic("X3", "new", null, "t")]));
        Assert.Equal(["X3|new|t"], r.AddedDiagnostics);
        Assert.Equal(["X2|gone|t"], r.RemovedDiagnostics);
        Assert.True(D(F(diags: [d1]), F(diags: [new Diagnostic("X1", "m", S2, "t")])).IsEmpty(false));
    }

    [Fact]
    public void All_lists_are_sorted()
    {
        var r = D(F([Nd("q"), Nd("p")], [Ed("q", "p"), Ed("a", "p")]), F([Nd("z"), Nd("y")], [Ed("z", "y"), Ed("m", "y")]));
        Assert.Equal(["y", "z"], r.AddedNodes);
        Assert.Equal(["p", "q"], r.RemovedNodes);
        Assert.Equal(["m", "z"], r.AddedEdges.Select(e => e.From));
        Assert.Equal(["a", "q"], r.RemovedEdges.Select(e => e.From));
    }

    [Fact]
    public void Large_graph_compares_fast()
    {
        List<Node> a = [], b = [];
        List<Edge> ea = [], eb = [];
        for (var i = 0; i < 50_000; i++)
        {
            a.Add(Nd("n" + i, span: S1)); b.Add(Nd("n" + i, span: i % 2 == 0 ? S2 : S1, name: i % 100 == 0 ? "x" : "n"));
            if (i > 0) { ea.Add(Ed("n" + (i - 1), "n" + i, S1)); eb.Add(Ed("n" + (i - 1), "n" + i, S2)); }
        }
        var ga = new Graph(a, ea, []); var gb = new Graph(b, eb, []);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var r = SnapshotDiff.Compare(ga, gb);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), sw.Elapsed.ToString());
        Assert.Equal(500, r.ChangedNodes.Count);
        Assert.Equal(49_999, r.MovedEdges.Count);
    }

    private sealed class NodeChangeComparer : IEqualityComparer<NodeChange>
    {
        public static readonly NodeChangeComparer Instance = new();
        public bool Equals(NodeChange? x, NodeChange? y) => x!.Id == y!.Id && x.Fields.SequenceEqual(y.Fields);
        public int GetHashCode(NodeChange o) => o.Id.GetHashCode();
    }
}
