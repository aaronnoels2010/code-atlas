using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Mcp.Tests;

public class ToolPackTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static JsonElement ToolJson(JsonElement response) =>
        JsonDocument.Parse(response.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;

    private static Edge E(string from, string to, string kind, int line = 5) =>
        new(from, to, kind, new SourceSpan("src/call.cs", line, 3, line, 9), "test", Confidence.Exact, NoFacets);

    // C calls B, B calls A, D calls C.
    private static Graph Chain()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("cs:T:T/A", NodeKinds.Callable, "A"),
            TestGraphs.N("cs:T:T/B", NodeKinds.Callable, "B"),
            TestGraphs.N("cs:T:T/C", NodeKinds.Callable, "C"),
            TestGraphs.N("cs:T:T/D", NodeKinds.Callable, "D"),
        ],
        [
            E("cs:T:T/B", "cs:T:T/A", EdgeKinds.Calls, 1),
            E("cs:T:T/C", "cs:T:T/B", EdgeKinds.Calls, 2),
            E("cs:T:T/D", "cs:T:T/C", EdgeKinds.Calls, 3),
        ], []));
        return b.Build();
    }

    private static Graph Cycle()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("cs:T:T/X", NodeKinds.Callable, "X"),
            TestGraphs.N("cs:T:T/Y", NodeKinds.Callable, "Y"),
            TestGraphs.N("cs:T:T/Z", NodeKinds.Callable, "Z"),
        ],
        [
            E("cs:T:T/X", "cs:T:T/Z", EdgeKinds.Calls, 1),
            E("cs:T:T/Y", "cs:T:T/X", EdgeKinds.Calls, 2),
            E("cs:T:T/Z", "cs:T:T/Y", EdgeKinds.Calls, 3),
        ], []));
        return b.Build();
    }

    // a -> b -> c -> e, b -> d (depends_on)
    private static Graph Files()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("file:src/a.cs", NodeKinds.File, "a"),
            TestGraphs.N("file:src/b.cs", NodeKinds.File, "b"),
            TestGraphs.N("file:src/c.cs", NodeKinds.File, "c"),
            TestGraphs.N("file:src/d.cs", NodeKinds.File, "d"),
            TestGraphs.N("file:src/e.cs", NodeKinds.File, "e"),
        ],
        [
            E("file:src/a.cs", "file:src/b.cs", EdgeKinds.DependsOn, 1),
            E("file:src/b.cs", "file:src/c.cs", EdgeKinds.DependsOn, 2),
            E("file:src/b.cs", "file:src/d.cs", EdgeKinds.DependsOn, 3),
            E("file:src/c.cs", "file:src/e.cs", EdgeKinds.DependsOn, 4),
        ], []));
        return b.Build();
    }

    private static Graph WithDiagnostics()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
            [TestGraphs.N("cs:T:T/A", NodeKinds.Callable, "A")], [],
            [
                new Diagnostic("B002", "second code", new SourceSpan("src/b.cs", 2, 1, 2, 2), "test"),
                new Diagnostic("A001", "later line", new SourceSpan("src/a.cs", 10, 1, 10, 2), "test"),
                new Diagnostic("A001", "earlier line", new SourceSpan("src/a.cs", 1, 1, 1, 2), "test"),
                new Diagnostic("A001", "no span", null, "test"),
            ]));
        return b.Build();
    }

    private static Graph DiffBefore()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("cs:T:T/Keep", NodeKinds.Callable, "Keep"),
            TestGraphs.N("cs:T:T/Removed", NodeKinds.Callable, "Removed"),
            TestGraphs.N("cs:T:T/Moved", NodeKinds.Callable, "Moved", 1),
            TestGraphs.N("cs:T:T/Changed", NodeKinds.Callable, "Changed", 1),
        ], [], []));
        return b.Build();
    }

    private static Graph DiffAfter()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("cs:T:T/Keep", NodeKinds.Callable, "Keep"),
            TestGraphs.N("cs:T:T/Added", NodeKinds.Callable, "Added"),
            TestGraphs.N("cs:T:T/Moved", NodeKinds.Callable, "Moved", 50),
            TestGraphs.N("cs:T:T/Changed", NodeKinds.Callable, "Renamed", 1),
        ], [], []));
        return b.Build();
    }

    private static List<JsonElement> Items(JsonElement j) => j.GetProperty("items").EnumerateArray().ToList();

    private static List<string?> Ids(List<JsonElement> items) =>
        items.Select(i => i.GetProperty("symbol").GetProperty("id").GetString()).ToList();

    [Fact]
    public async Task Search_pagination_total_truncated_and_offset_beyond_end()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Many(6)),
            TestGraphs.Call(2, "search_symbols", """{"text":"Item","limit":2,"offset":2}"""),
            TestGraphs.Call(3, "search_symbols", """{"text":"Item","limit":2,"offset":4}"""),
            TestGraphs.Call(4, "search_symbols", """{"text":"Item","limit":2,"offset":10}"""));
        var p1 = ToolJson(rs[0]);
        Assert.Equal(["cs:Big:Big/Item002", "cs:Big:Big/Item003"], Items(p1).Select(i => i.GetProperty("id").GetString()));
        // Probe (offset+limit+1 = 5) returned 5 rows, so more may exist: total is null here.
        Assert.Equal(JsonValueKind.Null, p1.GetProperty("total").ValueKind);
        Assert.True(p1.GetProperty("truncated").GetBoolean());
        Assert.Equal(2, p1.GetProperty("offset").GetInt32());
        Assert.Equal(2, p1.GetProperty("count").GetInt32());

        var p2 = ToolJson(rs[1]);
        Assert.Equal(["cs:Big:Big/Item004", "cs:Big:Big/Item005"], Items(p2).Select(i => i.GetProperty("id").GetString()));
        Assert.Equal(6, p2.GetProperty("total").GetInt32());
        Assert.False(p2.GetProperty("truncated").GetBoolean());

        var p3 = ToolJson(rs[2]);
        Assert.Equal(0, p3.GetProperty("count").GetInt32());
        Assert.Equal(6, p3.GetProperty("total").GetInt32());
        Assert.False(p3.GetProperty("truncated").GetBoolean());
        Assert.Equal(10, p3.GetProperty("offset").GetInt32());
    }

    [Fact]
    public async Task Get_callers_pagination_and_offset_beyond_end()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()),
            TestGraphs.Call(2, "get_callers", $$"""{"symbol":"{{TestGraphs.AddInt}}","limit":1,"offset":1}"""),
            TestGraphs.Call(3, "get_callers", $$"""{"symbol":"{{TestGraphs.AddInt}}","limit":1,"offset":5}"""));
        var p1 = ToolJson(rs[0]);
        Assert.Equal([TestGraphs.Twice], Items(p1).Select(i => i.GetProperty("symbol").GetProperty("id").GetString()));
        Assert.Equal(2, p1.GetProperty("total").GetInt32());
        Assert.False(p1.GetProperty("truncated").GetBoolean());

        var p2 = ToolJson(rs[1]);
        Assert.Equal(0, p2.GetProperty("count").GetInt32());
        Assert.Equal(2, p2.GetProperty("total").GetInt32());
        Assert.False(p2.GetProperty("truncated").GetBoolean());
        Assert.Equal(5, p2.GetProperty("offset").GetInt32());
    }

    [Fact]
    public async Task Impact_callers_chain_depth_and_paging()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(Chain()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"cs:T:T/A"}"""),
            TestGraphs.Call(3, "impact_analysis", """{"symbol":"cs:T:T/A","maxDepth":2}"""),
            TestGraphs.Call(4, "impact_analysis", """{"symbol":"cs:T:T/A","limit":2,"offset":1}""")))[0];
        var j = ToolJson(r);
        Assert.Equal(["cs:T:T/B", "cs:T:T/C", "cs:T:T/D"], Ids(Items(j)));
        Assert.Equal([1, 2, 3], Items(j).Select(i => i.GetProperty("depth").GetInt32()));
        Assert.Equal("calls", Items(j)[0].GetProperty("edge").GetProperty("kind").GetString());
        Assert.Equal(3, j.GetProperty("total").GetInt32());
        Assert.Equal(3, j.GetProperty("visited").GetInt32());
        Assert.Equal("callers", j.GetProperty("direction").GetString());
        Assert.Equal(3, j.GetProperty("maxDepth").GetInt32());
        Assert.False(j.GetProperty("truncated").GetBoolean());

        var rs = await TestGraphs.Drive(TestGraphs.Write(Chain()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"cs:T:T/A","maxDepth":2}"""),
            TestGraphs.Call(3, "impact_analysis", """{"symbol":"cs:T:T/A","limit":2,"offset":1}"""));
        var d2 = ToolJson(rs[0]);
        Assert.Equal(["cs:T:T/B", "cs:T:T/C"], Ids(Items(d2)));
        Assert.Equal(2, d2.GetProperty("visited").GetInt32());
        var pg = ToolJson(rs[1]);
        Assert.Equal(["cs:T:T/C", "cs:T:T/D"], Ids(Items(pg)));
        Assert.Equal(3, pg.GetProperty("total").GetInt32());
        Assert.False(pg.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Impact_depth1_equals_get_callers_set()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()),
            TestGraphs.Call(2, "get_callers", $$"""{"symbol":"{{TestGraphs.AddInt}}"}"""),
            TestGraphs.Call(3, "impact_analysis", $$"""{"symbol":"{{TestGraphs.AddInt}}","maxDepth":1}"""));
        var callers = Ids(Items(ToolJson(rs[0]))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        var impact1 = Ids(Items(ToolJson(rs[1]))).OrderBy(x => x, StringComparer.Ordinal).ToList();
        Assert.Equal(callers, impact1);
        Assert.All(Items(ToolJson(rs[1])), i => Assert.Equal(1, i.GetProperty("depth").GetInt32()));
    }

    [Fact]
    public async Task Impact_cycle_terminates_and_callees_direction()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(Cycle()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"cs:T:T/X","maxDepth":10}"""));
        var j = ToolJson(rs[0]);
        Assert.Equal(["cs:T:T/Y", "cs:T:T/Z"], Ids(Items(j)));
        Assert.Equal([1, 2], Items(j).Select(i => i.GetProperty("depth").GetInt32()));

        var rs2 = await TestGraphs.Drive(TestGraphs.Write(Chain()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"cs:T:T/D","direction":"callees"}"""));
        var c = ToolJson(rs2[0]);
        Assert.Equal(["cs:T:T/C", "cs:T:T/B", "cs:T:T/A"], Ids(Items(c)));
        Assert.Equal("callees", c.GetProperty("direction").GetString());
    }

    [Fact]
    public async Task Impact_ambiguous_not_found_and_bad_direction_are_tool_errors()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"Lib.Calculator.Add"}"""),
            TestGraphs.Call(3, "impact_analysis", """{"symbol":"No.Such"}"""),
            TestGraphs.Call(4, "impact_analysis", $$"""{"symbol":"{{TestGraphs.AddInt}}","direction":"sideways"}"""));
        Assert.True(rs[0].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(2, ToolJson(rs[0]).GetProperty("candidates").GetArrayLength());
        Assert.True(rs[1].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.True(rs[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("direction", ToolJson(rs[2]).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Get_dependencies_outgoing_incoming_and_unknown_kind()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(Files()),
            TestGraphs.Call(2, "get_dependencies", """{"symbol":"file:src/a.cs"}"""),
            TestGraphs.Call(3, "get_dependencies", """{"symbol":"file:src/e.cs","direction":"incoming"}"""),
            TestGraphs.Call(4, "get_dependencies", """{"symbol":"file:src/a.cs","kind":"bogus"}"""));
        var outJ = ToolJson(rs[0]);
        Assert.Equal(["file:src/b.cs", "file:src/c.cs", "file:src/d.cs", "file:src/e.cs"], Ids(Items(outJ)));
        Assert.Equal([1, 2, 2, 3], Items(outJ).Select(i => i.GetProperty("depth").GetInt32()));
        Assert.Equal("depends_on", Items(outJ)[0].GetProperty("edge").GetProperty("kind").GetString());
        Assert.Equal("outgoing", outJ.GetProperty("direction").GetString());

        var inJ = ToolJson(rs[1]);
        Assert.Equal(["file:src/c.cs", "file:src/b.cs", "file:src/a.cs"], Ids(Items(inJ)));

        Assert.True(rs[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("bogus", ToolJson(rs[2]).GetProperty("error").GetString());
    }

    [Fact]
    public async Task List_diagnostics_filter_order_page_and_total()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(WithDiagnostics()),
            TestGraphs.Call(2, "list_diagnostics", """{"code":"A001"}"""),
            TestGraphs.Call(3, "list_diagnostics", """{"limit":2,"offset":2}"""));
        var f = ToolJson(rs[0]);
        Assert.Equal(3, f.GetProperty("total").GetInt32());
        var codes = Items(f).Select(i => i.GetProperty("code").GetString()).ToList();
        Assert.Equal(["A001", "A001", "A001"], codes);
        Assert.Equal(JsonValueKind.Null, Items(f)[0].GetProperty("span").ValueKind);
        Assert.Equal(1, Items(f)[1].GetProperty("span").GetProperty("startLine").GetInt32());
        Assert.Equal(10, Items(f)[2].GetProperty("span").GetProperty("startLine").GetInt32());
        Assert.Equal("test", Items(f)[0].GetProperty("extractor").GetString());

        var pg = ToolJson(rs[1]);
        Assert.Equal(["A001", "B002"], Items(pg).Select(i => i.GetProperty("code").GetString()));
        Assert.Equal(4, pg.GetProperty("total").GetInt32());
        Assert.False(pg.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Diff_snapshots_counts_items_ignore_moves_and_bad_path()
    {
        var before = TestGraphs.Write(DiffBefore());
        var after = TestGraphs.Write(DiffAfter());
        static string Args(string path, bool ignore) =>
            "{\"otherSnapshot\":\"" + path.Replace("\\", "\\\\") + "\",\"ignoreMoves\":" + (ignore ? "true" : "false") + "}";
        var rs = await TestGraphs.Drive(before,
            TestGraphs.Call(2, "diff_snapshots", Args(after, false)),
            TestGraphs.Call(3, "diff_snapshots", Args(after, true)),
            TestGraphs.Call(4, "diff_snapshots", Args(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N")), false)),
            TestGraphs.Call(5, "diff_snapshots", "{}"));
        var j = ToolJson(rs[0]);
        var counts = j.GetProperty("counts");
        Assert.Equal(1, counts.GetProperty("addedNodes").GetInt32());
        Assert.Equal(1, counts.GetProperty("removedNodes").GetInt32());
        Assert.Equal(1, counts.GetProperty("changedNodes").GetInt32());
        Assert.Equal(1, counts.GetProperty("movedNodes").GetInt32());
        Assert.Equal(0, counts.GetProperty("addedEdges").GetInt32());
        Assert.Equal(0, counts.GetProperty("removedEdges").GetInt32());
        Assert.Equal(0, counts.GetProperty("movedEdges").GetInt32());
        Assert.Equal(0, counts.GetProperty("addedDiagnostics").GetInt32());
        Assert.Equal(0, counts.GetProperty("removedDiagnostics").GetInt32());
        Assert.False(j.GetProperty("ignoreMoves").GetBoolean());
        Assert.Equal(4, j.GetProperty("total").GetInt32());
        var items = Items(j);
        Assert.Equal(["addedNodes", "removedNodes", "changedNodes", "movedNodes"], items.Select(i => i.GetProperty("category").GetString()));
        Assert.Equal("cs:T:T/Added", items[0].GetProperty("id").GetString());
        Assert.Equal("cs:T:T/Removed", items[1].GetProperty("id").GetString());
        Assert.Equal(["name"], items[2].GetProperty("fields").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal("cs:T:T/Moved", items[3].GetProperty("id").GetString());

        var j2 = ToolJson(rs[1]);
        Assert.True(j2.GetProperty("ignoreMoves").GetBoolean());
        Assert.Equal(0, j2.GetProperty("counts").GetProperty("movedNodes").GetInt32());
        Assert.Equal(3, j2.GetProperty("total").GetInt32());
        Assert.DoesNotContain(Items(j2), i => i.GetProperty("category").GetString() == "movedNodes");

        Assert.True(rs[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("Snapshot is not available", ToolJson(rs[2]).GetProperty("error").GetString());
        Assert.True(rs[3].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("otherSnapshot", ToolJson(rs[3]).GetProperty("error").GetString());
    }

    [Fact]
    public async Task Tools_list_includes_tool_pack_and_version_is_0_2_0()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()),
            """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
        Assert.Equal("0.2.0", rs[0].GetProperty("result").GetProperty("serverInfo").GetProperty("version").GetString());
        var names = rs[1].GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Equal(["list_snapshots", "search_symbols", "get_symbol", "get_callers", "get_callees",
            "impact_analysis", "change_impact", "get_dependencies", "list_diagnostics", "diff_snapshots",
            "list_entry_points", "trace_flow", "find_path"], names);
    }

    // endpoint <-exposes- Post -calls-> Save -references(unresolved)-> ext table
    private static Graph FlowGraph()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
        [
            TestGraphs.N("endpoint::POST /api/orders", NodeKinds.Endpoint, "POST /api/orders"),
            TestGraphs.N("cs:T:T/Orders/Post", NodeKinds.Callable, "Post"),
            TestGraphs.N("cs:T:T/Orders/Save", NodeKinds.Callable, "Save"),
            TestGraphs.N("ext::db:ORDERS", NodeKinds.External, "ORDERS"),
        ],
        [
            E("cs:T:T/Orders/Post", "endpoint::POST /api/orders", EdgeKinds.Exposes, 1),
            E("cs:T:T/Orders/Post", "cs:T:T/Orders/Save", EdgeKinds.Calls, 2),
            new Edge("cs:T:T/Orders/Save", "ext::db:ORDERS", EdgeKinds.References,
                new SourceSpan("src/call.cs", 3, 3, 3, 9), "test", Confidence.Unresolved, NoFacets),
        ], []));
        return b.Build();
    }

    [Fact]
    public async Task Flow_tools_list_trace_and_path()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(FlowGraph()),
            TestGraphs.Call(1, "list_entry_points", """{}"""),
            TestGraphs.Call(2, "trace_flow", """{"symbol":"endpoint::POST /api/orders"}"""),
            TestGraphs.Call(3, "find_path", """{"symbol":"endpoint::POST /api/orders","target":"cs:T:T/Orders/Save"}"""),
            TestGraphs.Call(4, "find_path", """{"symbol":"cs:T:T/Orders/Save","target":"endpoint::POST /api/orders"}"""));

        var listed = ToolJson(rs[0]);
        Assert.Equal(1, listed.GetProperty("total").GetInt32());
        Assert.Equal("endpoint::POST /api/orders", Items(listed)[0].GetProperty("id").GetString());

        var traced = ToolJson(rs[1]);
        var steps = Items(traced);
        Assert.Equal(
            ["endpoint::POST /api/orders", "cs:T:T/Orders/Post", "cs:T:T/Orders/Save", "ext::db:ORDERS"],
            steps.Select(s => s.GetProperty("symbol").GetProperty("id").GetString()));
        Assert.False(traced.GetProperty("truncatedBySteps").GetBoolean());
        Assert.Equal("ext::db:ORDERS", traced.GetProperty("externalLeaves")[0].GetString());
        Assert.Contains(traced.GetProperty("unresolvedEdges").EnumerateArray(),
            e => e.GetProperty("to").GetString() == "ext::db:ORDERS");

        var path = ToolJson(rs[2]);
        Assert.True(path.GetProperty("found").GetBoolean());
        var pathSteps = path.GetProperty("steps").EnumerateArray().ToList();
        Assert.Equal(["cs:T:T/Orders/Post", "cs:T:T/Orders/Save"],
            pathSteps.Select(s => s.GetProperty("symbol").GetProperty("id").GetString()));
        Assert.True(pathSteps[0].GetProperty("reversed").GetBoolean());

        var missing = ToolJson(rs[3]);
        Assert.False(missing.GetProperty("found").GetBoolean());
        Assert.Equal(0, missing.GetProperty("steps").GetArrayLength());
    }

    [Fact]
    public async Task Impact_analysis_over_visit_cap_reports_null_total()
    {
        var builder = new GraphBuilder();
        var nodes = new List<Node> { TestGraphs.N("cs:T:T/Target", NodeKinds.Callable, "Target") };
        var edges = new List<Edge>();
        for (var i = 0; i < 6000; i++)
        {
            var callerId = $"cs:T:T/C{i:D5}";
            nodes.Add(TestGraphs.N(callerId, NodeKinds.Callable, $"C{i:D5}"));
            edges.Add(E(callerId, "cs:T:T/Target", EdgeKinds.Calls, 1));
        }
        builder.Add(new GraphFragment(nodes, edges, []));
        var r = (await TestGraphs.Drive(TestGraphs.Write(builder.Build()),
            TestGraphs.Call(2, "impact_analysis", """{"symbol":"cs:T:T/Target","maxDepth":1,"limit":200}""")))[0];
        var j = ToolJson(r);
        Assert.True(j.GetProperty("truncated").GetBoolean());
        Assert.Equal(JsonValueKind.Null, j.GetProperty("total").ValueKind);
        Assert.Equal(5000, j.GetProperty("visited").GetInt32());
        Assert.Equal(200, j.GetProperty("items").GetArrayLength());
    }
}
