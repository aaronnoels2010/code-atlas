using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class QueryTests
{
    private static IGraphQuery Q() => new InMemoryGraphQuery(Build(F(
        [N("cs:L:L/C/Zed()", "Zed"), N("cs:L:L/C/Add()", "Add"), N("cs:L:L/C/addOne()", "addOne"), N("file::x.cs", "x.cs", NodeKinds.File)],
        [E("cs:L:L/C/Zed()", "cs:L:L/C/Add()"), E("cs:L:L/C/addOne()", "cs:L:L/C/Add()", c: Confidence.Heuristic),
         E("cs:L:L/C/Add()", "cs:L:L/C/Zed()"), E("file::x.cs", "cs:L:L/C/Add()", EdgeKinds.Declares)])));

    [Fact]
    public void Search_is_case_insensitive_and_ordered_by_id()
    {
        Assert.Equal(["cs:L:L/C/Add()", "cs:L:L/C/addOne()"], Q().Search("ADD").Select(n => n.Id));
    }

    [Fact]
    public void Search_matches_id_filters_kind_and_limits()
    {
        Assert.Single(Q().Search("file::"));
        Assert.Single(Q().Search("", NodeKinds.File));
        Assert.Equal(2, Q().Search("", limit: 2).Count);
    }

    [Fact]
    public void Callers_and_callees_are_calls_only_and_ordered()
    {
        var q = Q();
        Assert.Equal(["cs:L:L/C/Zed()", "cs:L:L/C/addOne()"], q.Callers("cs:L:L/C/Add()").Select(e => e.From));
        Assert.Equal(["cs:L:L/C/Zed()"], q.Callees("cs:L:L/C/Add()").Select(e => e.To));
    }

    [Fact]
    public void EdgesFrom_and_EdgesTo_filter_by_kind()
    {
        var q = Q();
        Assert.Equal(3, q.EdgesTo("cs:L:L/C/Add()").Count);
        Assert.Single(q.EdgesTo("cs:L:L/C/Add()", EdgeKinds.Declares));
        Assert.Single(q.EdgesFrom("cs:L:L/C/Add()"));
        Assert.Empty(q.EdgesFrom("missing"));
        Assert.Null(q.GetNode("missing"));
        Assert.Equal("Zed", q.GetNode("cs:L:L/C/Zed()")!.Name);
    }
}
