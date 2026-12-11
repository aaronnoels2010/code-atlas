using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class GraphTests
{
    [Fact]
    public void Builder_merges_equal_duplicates()
    {
        var g = Build(F([N("a")]), F([N("a")]));
        Assert.Single(g.Nodes);
    }

    [Fact]
    public void Builder_merges_equal_duplicates_with_equal_facets_from_separate_dictionaries()
    {
        var g = Build(F([N("a", facets: [("k", "v")])]), F([N("a", facets: [("k", "v")])]));
        Assert.Single(g.Nodes);
    }

    [Fact]
    public void Builder_throws_on_conflicting_duplicates()
    {
        var b = new GraphBuilder();
        b.Add(F([N("a", "one")]));
        b.Add(F([N("a", "two")]));
        Assert.Throws<GraphConflictException>(() => b.Build());
    }

    [Fact]
    public void Builder_merges_equal_edges_and_diagnostics()
    {
        var e = E("a", "b");
        var d = new Diagnostic("X", "m", null, "t");
        var g = Build(F(edges: [e], diags: [d]), F(edges: [E("a", "b")], diags: [new Diagnostic("X", "m", null, "t")]));
        Assert.Single(g.Edges);
        Assert.Single(g.Diagnostics);
    }

    [Fact]
    public void Graph_ordering_is_ordinal_and_independent_of_insertion_order()
    {
        var g = Build(F([N("b"), N("B"), N("a")], [E("b", "x", span: new SourceSpan("z.cs", 1, 1, 1, 2)), E("a", "x"), E("a", "x", EdgeKinds.Calls, new SourceSpan("a.cs", 3, 1, 3, 2))]));
        Assert.Equal(["B", "a", "b"], g.Nodes.Select(n => n.Id));
        Assert.Equal(["a", "a", "b"], g.Edges.Select(e => e.From));
        Assert.Null(g.Edges[0].Span);
        Assert.Equal("a.cs", g.Edges[1].Span!.FilePath);
        var g2 = Build(F([N("a"), N("B"), N("b")], [E("a", "x", EdgeKinds.Calls, new SourceSpan("a.cs", 3, 1, 3, 2)), E("a", "x"), E("b", "x", span: new SourceSpan("z.cs", 1, 1, 1, 2))]));
        Assert.Equal(g.Nodes.Select(n => n.Id), g2.Nodes.Select(n => n.Id));
        Assert.Equal(g.Edges.Select(e => (e.From, e.Span)), g2.Edges.Select(e => (e.From, e.Span)));
    }

    [Fact]
    public void SymbolId_formats_as_in_contract()
    {
        Assert.Equal("cs:Lib:Lib/Calculator/Add(int,int)", SymbolId.Create("cs", "Lib", "Lib", "Calculator", "Add(int,int)"));
        Assert.Equal("file::src/a.cs", SymbolId.Create("file", "", "src/a.cs"));
        Assert.Equal("ext:System.Math:Sqrt(double)", SymbolId.Create("ext", "System.Math", "Sqrt(double)"));
    }
}

public class GraphBuilderLenientTests
{
    [Fact]
    public void Conflict_keeps_the_first_node_and_lists_the_id_once_sorted()
    {
        var b = new GraphBuilder();
        b.Add(TestData.F([TestData.N("z", "first"), TestData.N("a", "first")]));
        b.Add(TestData.F([TestData.N("z", "second"), TestData.N("a", "second"), TestData.N("a", "third")]));
        var (g, ids) = b.BuildLenient();
        Assert.Equal(["a", "z"], ids);
        Assert.Equal(["first", "first"], g.Nodes.Select(n => n.Name));
    }

    [Fact]
    public void Order_of_add_decides_the_kept_node()
    {
        var b = new GraphBuilder();
        b.Add(TestData.F([TestData.N("a", "two")]));
        b.Add(TestData.F([TestData.N("a", "one")]));
        Assert.Equal("two", b.BuildLenient().Graph.Nodes.Single().Name);
    }

    [Fact]
    public void No_conflict_gives_an_empty_list_and_equal_duplicates_are_no_conflict()
    {
        var b = new GraphBuilder();
        b.Add(TestData.F([TestData.N("a"), TestData.N("b")], [TestData.E("a", "b")]));
        b.Add(TestData.F([TestData.N("a")], [TestData.E("a", "b")], [new Diagnostic("X", "m", null, "t")]));
        var (g, ids) = b.BuildLenient();
        Assert.Empty(ids);
        Assert.Equal(2, g.Nodes.Count);
        Assert.Single(g.Edges);
        Assert.Single(g.Diagnostics);
        Assert.Equal(g.Nodes.Count, b.Build().Nodes.Count);
    }
}
