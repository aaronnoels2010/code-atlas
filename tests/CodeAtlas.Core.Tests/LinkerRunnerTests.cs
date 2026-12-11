using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class LinkerRunnerTests
{
    private sealed class Fn(string id, Func<Graph, GraphFragment> f) : ILinker
    {
        public string Id => id;
        public string Version => "1";
        public GraphFragment Link(Graph graph, CancellationToken cancellationToken = default) => f(graph);
    }

    [Fact]
    public void No_linkers_returns_equal_graph()
    {
        var g = Build(Sample1());
        var (r, _) = LinkerRunner.Run(g, []);
        Assert.Equal(g.Nodes, r.Nodes);
        Assert.Equal(g.Edges, r.Edges);
    }

    [Fact]
    public void Each_linker_sees_earlier_fragments()
    {
        var seen = new List<int>();
        var l1 = new Fn("l1", g => { seen.Add(g.Nodes.Count); return F([N("x1")]); });
        var l2 = new Fn("l2", g => { seen.Add(g.Nodes.Count); return F([N("x2")], [E("x2", "x1")]); });
        var (r, _) = LinkerRunner.Run(Build(F([N("a")])), [l1, l2]);
        Assert.Equal([1, 2], seen);
        Assert.Equal(3, r.Nodes.Count);
        Assert.Single(r.Edges);
    }

    [Fact]
    public void Conflict_keeps_the_earlier_node_and_returns_the_conflicted_id_once()
    {
        var l1 = new Fn("l1", _ => F([N("a", "other")]));
        var l2 = new Fn("l2", _ => F([N("a", "third")]));
        var (graph, conflicted) = LinkerRunner.Run(Build(F([N("a")])), [l1, l2]);
        Assert.Equal(["a"], conflicted);
        Assert.Equal(Canonical.Line(N("a")), Canonical.Line(graph.Nodes.Single()));
    }

    [Fact]
    public void Edges_of_a_fragment_with_a_conflicting_node_are_kept()
    {
        var l = new Fn("l", _ => F([N("a", "other"), N("b")], [E("b", "a")]));
        var (graph, conflicted) = LinkerRunner.Run(Build(F([N("a")])), [l]);
        Assert.Equal(["a"], conflicted);
        Assert.Contains(graph.Nodes, n => n.Id == "b");
        Assert.Single(graph.Edges, e => e.From == "b" && e.To == "a");
    }

    [Fact]
    public void Without_a_conflict_no_id_is_returned()
    {
        var (_, conflicted) = LinkerRunner.Run(Build(F([N("a")])), [new Fn("l", _ => F([N("b")]))]);
        Assert.Empty(conflicted);
    }

    [Fact]
    public void Cancellation_is_honoured_between_linkers()
    {
        using var cts = new CancellationTokenSource();
        var ran = 0;
        var l1 = new Fn("l1", _ => { ran++; cts.Cancel(); return F(); });
        var l2 = new Fn("l2", _ => { ran++; return F(); });
        Assert.Throws<OperationCanceledException>(() => LinkerRunner.Run(Build(F([N("a")])), [l1, l2], cts.Token));
        Assert.Equal(1, ran);
    }
}
