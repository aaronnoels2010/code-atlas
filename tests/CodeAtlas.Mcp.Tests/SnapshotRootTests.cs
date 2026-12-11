using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Mcp.Tests;

public class SnapshotRootTests
{
    private static string Root(params (string Name, Graph Graph)[] snapshots)
    {
        var root = Path.Combine(Path.GetTempPath(), "codeatlas-root-" + Guid.NewGuid().ToString("N"));
        foreach (var (name, graph) in snapshots)
            SnapshotWriter.Write(graph, new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1" }, "cfg", null), Path.Combine(root, name));
        Directory.CreateDirectory(root);
        return root;
    }

    private static JsonElement ToolJson(JsonElement response) =>
        JsonDocument.Parse(response.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;

    [Fact]
    public async Task List_snapshots_names_every_snapshot_in_the_root()
    {
        var root = Root(("beta", TestGraphs.Many(3)), ("alpha", TestGraphs.Small()));
        var j = ToolJson((await TestGraphs.Drive(root, TestGraphs.Call(2, "list_snapshots", "{}")))[0]);
        var snapshots = j.GetProperty("snapshots").EnumerateArray().ToList();
        Assert.Equal(["alpha", "beta"], snapshots.Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(7, snapshots[0].GetProperty("nodeCount").GetInt32());
        Assert.Equal(3, snapshots[1].GetProperty("nodeCount").GetInt32());
    }

    [Fact]
    public async Task Tools_answer_from_the_snapshot_named_in_the_call()
    {
        var root = Root(("alpha", TestGraphs.Small()), ("beta", TestGraphs.Many(3)));
        var rs = await TestGraphs.Drive(root,
            TestGraphs.Call(2, "search_symbols", """{"text":"Item","snapshot":"beta"}"""),
            TestGraphs.Call(3, "search_symbols", """{"text":"Item","snapshot":"alpha"}"""));
        Assert.Equal(3, ToolJson(rs[0]).GetProperty("count").GetInt32());
        Assert.Equal(0, ToolJson(rs[1]).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task A_call_without_snapshot_is_refused_when_the_root_holds_several()
    {
        var root = Root(("alpha", TestGraphs.Small()), ("beta", TestGraphs.Many(3)));
        var rs = await TestGraphs.Drive(root,
            TestGraphs.Call(2, "search_symbols", """{"text":"Item"}"""),
            TestGraphs.Call(3, "search_symbols", """{"text":"Item","snapshot":"gamma"}"""),
            TestGraphs.Call(4, "search_symbols", """{"text":"Item","snapshot":"../alpha"}"""),
            TestGraphs.Call(5, "search_symbols", """{"text":"Item","snapshot":7}"""));
        Assert.All(rs, r => Assert.True(r.GetProperty("result").GetProperty("isError").GetBoolean()));
        Assert.Contains("alpha, beta", ToolJson(rs[0]).GetProperty("error").GetString());
        Assert.Contains("alpha, beta", ToolJson(rs[1]).GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_root_with_one_snapshot_needs_no_snapshot_argument()
    {
        var root = Root(("only", TestGraphs.Many(3)));
        var j = ToolJson((await TestGraphs.Drive(root, TestGraphs.Call(2, "search_symbols", """{"text":"Item"}""")))[0]);
        Assert.Equal(3, j.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Diff_accepts_another_snapshot_by_name()
    {
        var root = Root(("alpha", TestGraphs.Many(3)), ("beta", TestGraphs.Many(5)));
        var j = ToolJson((await TestGraphs.Drive(root, TestGraphs.Call(2, "diff_snapshots", """{"snapshot":"alpha","otherSnapshot":"beta"}""")))[0]);
        Assert.Equal(2, j.GetProperty("counts").GetProperty("addedNodes").GetInt32());
    }

    [Fact]
    public async Task A_snapshot_scanned_after_the_server_started_is_served_without_restart()
    {
        var root = Root(("alpha", TestGraphs.Small()));
        var catalog = new SnapshotCatalog(root);
        Assert.Equal(7, catalog.Get("alpha").Snapshot!.Manifest.NodeCount);

        SnapshotWriter.Write(TestGraphs.Many(3), new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1" }, "cfg", null), Path.Combine(root, "beta"));
        SnapshotWriter.Write(TestGraphs.Many(9), new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1" }, "cfg", null), Path.Combine(root, "alpha"));

        Assert.Equal(3, catalog.Get("beta").Snapshot!.Manifest.NodeCount);
        Assert.Equal(9, catalog.Get("alpha").Snapshot!.Manifest.NodeCount);
    }
}
