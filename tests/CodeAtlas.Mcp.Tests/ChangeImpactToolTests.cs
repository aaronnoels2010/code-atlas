using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Mcp.Tests;

public sealed class ChangeImpactToolTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string kind, string name, string file, params (string, string)[] facets) =>
        new(id, kind, name, new SourceSpan(file, 1, 1, 2, 2), "test", "1.0",
            facets.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal));

    private static Edge E(string from, string to, string file, Confidence confidence = Confidence.Exact) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan(file, 4, 1, 4, 2), "test", confidence, NoFacets);

    private static Graph Fixture(bool head)
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
            [
                N("endpoint", NodeKinds.Endpoint, "GET /run", "src/api/Routes.cs"),
                N("service", NodeKinds.Callable, "Service", "src/core/Service.cs"),
                N("core", NodeKinds.Callable, head ? "Work2" : "Work", "src/core/Work.cs"),
                N("test", NodeKinds.Callable, "WorkTests", "tests/WorkTests.cs", (CoreFacets.Test, "true")),
                N("maybe", NodeKinds.Callable, "Maybe", "src/other/Maybe.cs"),
            ],
            [
                E("service", "core", "src/core/Service.cs"),
                E("endpoint", "service", "src/api/Routes.cs"),
                E("test", "core", "tests/WorkTests.cs"),
                E("maybe", "core", "src/other/Maybe.cs", Confidence.Unresolved),
            ], []));
        return b.Build();
    }

    private static string WriteRoot(out string headId, out string baseId)
    {
        var root = Path.Combine(Path.GetTempPath(), "codeatlas-mcp-impact-" + Guid.NewGuid().ToString("N"));
        var baseDir = Path.Combine(root, "base");
        var headDir = Path.Combine(root, "head");
        var inputs = new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1" }, "cfg", null);
        baseId = SnapshotWriter.Write(Fixture(false), inputs, baseDir).Value;
        headId = SnapshotWriter.Write(Fixture(true), inputs, headDir).Value;
        return root;
    }

    private static JsonElement ToolJson(JsonElement response) =>
        JsonDocument.Parse(response.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;

    [Fact]
    public async Task Change_impact_returns_shared_groups_gaps_and_paged_affected_symbols()
    {
        var root = WriteRoot(out var headId, out var baseId);
        var r = (await TestGraphs.Drive(root, TestGraphs.Call(2, "change_impact",
            """{"snapshot":"head","baseSnapshot":"base","limit":2}""")))[0];
        var j = ToolJson(r);

        Assert.Equal("change-impact/1", j.GetProperty("schema").GetString());
        Assert.Equal(baseId, j.GetProperty("baseSnapshotId").GetString());
        Assert.Equal(headId, j.GetProperty("headSnapshotId").GetString());
        Assert.Equal("single-repository", j.GetProperty("scope").GetString());
        Assert.Equal("unresolved", j.GetProperty("confidence").GetString());
        Assert.Equal("endpoint", j.GetProperty("groups").GetProperty("endpoints")[0].GetProperty("key").GetString());
        Assert.Equal("test", j.GetProperty("groups").GetProperty("tests")[0].GetProperty("key").GetString());
        Assert.Equal("maybe", j.GetProperty("unresolvedGaps")[0].GetProperty("from").GetString());
        Assert.Equal(2, j.GetProperty("affectedSymbols").GetArrayLength());
        Assert.Equal(2, j.GetProperty("affectedPage").GetProperty("count").GetInt32());
        Assert.Equal(4, j.GetProperty("affectedPage").GetProperty("total").GetInt32());
        Assert.True(j.GetProperty("affectedPage").GetProperty("truncated").GetBoolean());
        Assert.Equal(4, j.GetProperty("summary").GetProperty("affectedSymbolCount").GetInt32());
        Assert.Equal(1, j.GetProperty("summary").GetProperty("affectedEndpointCount").GetInt32());
        Assert.Equal(1, j.GetProperty("summary").GetProperty("affectedTestCount").GetInt32());
        Assert.Equal("change-impact/1", r.GetProperty("result").GetProperty("structuredContent").GetProperty("schema").GetString());
    }

    [Fact]
    public async Task Change_impact_honours_budgets_and_reports_missing_base()
    {
        var root = WriteRoot(out _, out _);
        var rs = await TestGraphs.Drive(root,
            TestGraphs.Call(2, "change_impact", """{"snapshot":"head","baseSnapshot":"base","maxDepth":1}"""),
            TestGraphs.Call(3, "change_impact", """{"snapshot":"head","baseSnapshot":"base","maxNodes":1}"""),
            TestGraphs.Call(4, "change_impact", """{"snapshot":"head"}"""),
            TestGraphs.Call(5, "change_impact", """{"snapshot":"head","baseSnapshot":"nope"}"""));

        var depth = ToolJson(rs[0]);
        Assert.True(depth.GetProperty("flags").GetProperty("reachedDepthLimit").GetBoolean());
        Assert.True(depth.GetProperty("truncated").GetBoolean());
        Assert.Equal(1, depth.GetProperty("options").GetProperty("maxDepth").GetInt32());

        var capped = ToolJson(rs[1]);
        Assert.True(capped.GetProperty("flags").GetProperty("truncatedByNodeCap").GetBoolean());
        Assert.Equal(1, capped.GetProperty("affectedSymbols").GetArrayLength());

        Assert.True(rs[2].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Contains("baseSnapshot", ToolJson(rs[2]).GetProperty("error").GetString());
        Assert.True(rs[3].GetProperty("result").GetProperty("isError").GetBoolean());
    }
}
