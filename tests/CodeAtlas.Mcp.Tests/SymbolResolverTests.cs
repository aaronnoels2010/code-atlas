using CodeAtlas.Core;

namespace CodeAtlas.Mcp.Tests;

public class SymbolResolverTests
{
    private static InMemoryGraphQuery Q() => new(TestGraphs.Small());

    [Fact]
    public void Id_equality_returns_that_node_only()
    {
        var r = SymbolResolver.Resolve(Q(), TestGraphs.AddInt);
        Assert.Equal([TestGraphs.AddInt], r.Select(n => n.Id));
    }

    [Fact]
    public void Dotted_name_matches_callable_by_descriptor_suffix()
    {
        var r = SymbolResolver.Resolve(Q(), "Lib.Calculator.Twice");
        Assert.Equal([TestGraphs.Twice], r.Select(n => n.Id));
    }

    [Fact]
    public void Overloads_are_all_returned_ordered_by_Id()
    {
        var r = SymbolResolver.Resolve(Q(), "Calculator.Add");
        Assert.Equal([TestGraphs.AddDouble, TestGraphs.AddInt], r.Select(n => n.Id));
    }

    [Fact]
    public void Trailing_parameter_list_is_stripped()
    {
        var r = SymbolResolver.Resolve(Q(), "Lib.Calculator.Twice(int)");
        Assert.Equal([TestGraphs.Twice], r.Select(n => n.Id));
    }

    [Fact]
    public void Type_names_resolve_and_external_nodes_do_not_match_by_name()
    {
        Assert.Equal(["cs:Lib:Lib/Calculator"], SymbolResolver.Resolve(Q(), "Lib.Calculator").Select(n => n.Id));
        Assert.Empty(SymbolResolver.Resolve(Q(), "System.Math.Sqrt"));
    }

    [Fact]
    public void Unknown_or_empty_text_gives_empty_list()
    {
        Assert.Empty(SymbolResolver.Resolve(Q(), "Nope.Missing"));
        Assert.Empty(SymbolResolver.Resolve(Q(), "  "));
    }

    [Fact]
    public void Property_nodes_resolve_by_dotted_name()
    {
        const string id = "cs:Lib:Lib/Calculator/Total";
        var b = new GraphBuilder();
        b.Add(new GraphFragment([TestGraphs.N(id, NodeKinds.Property, "Total")], [], []));
        var r = SymbolResolver.Resolve(new InMemoryGraphQuery(b.Build()), "Calculator.Total");
        Assert.Equal([id], r.Select(n => n.Id));
    }
}
