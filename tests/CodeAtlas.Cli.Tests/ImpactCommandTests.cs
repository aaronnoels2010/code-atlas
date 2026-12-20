using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public sealed class ImpactCommandTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private const string AnalysisJson = """
        {"schema":"analysis/1","modules":[
          {"id":"api","name":"API","layer":"api","paths":["src/api"]},
          {"id":"core","name":"Core","layer":"core","paths":["src/core"]},
          {"id":"tests","name":"Tests","layer":"test","paths":["tests"]},
          {"id":"other","name":"Other","layer":"other","paths":["src/other"]}
        ]}
        """;

    private static Node N(string id, string kind, string name, string file, params (string, string)[] facets) =>
        new(id, kind, name, new SourceSpan(file, 1, 1, 2, 2), "test", "1.0",
            facets.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal));

    private static Edge E(string from, string to, string kind, string file, Confidence confidence = Confidence.Exact, int line = 1) =>
        new(from, to, kind, new SourceSpan(file, line, 1, line, 2), "test", confidence, NoFacets);

    private static Graph Fixture(bool head)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(
            [
                N("endpoint", NodeKinds.Endpoint, "GET /run", "src/api/Routes.cs"),
                N("handler", NodeKinds.Callable, "Handle", "src/api/Routes.cs"),
                N("service", NodeKinds.Callable, "Service", "src/core/Service.cs"),
                N("core", NodeKinds.Callable, head ? "Work2" : "Work", "src/core/Work.cs"),
                N("test", NodeKinds.Callable, "WorkTests", "tests/WorkTests.cs", (CoreFacets.Test, "true")),
                N("maybe", NodeKinds.Callable, "Maybe", "src/other/Maybe.cs"),
            ],
            [
                E("handler", "endpoint", EdgeKinds.Exposes, "src/api/Routes.cs", line: 2),
                E("service", "core", EdgeKinds.Calls, "src/core/Service.cs", line: 5),
                E("handler", "service", EdgeKinds.Calls, "src/api/Routes.cs", line: 7),
                E("test", "core", EdgeKinds.Calls, "tests/WorkTests.cs", line: 9),
                E("maybe", "core", EdgeKinds.Calls, "src/other/Maybe.cs", Confidence.Unresolved, line: 3),
            ], []));
        return builder.Build();
    }

    private static string WriteSnapshot(string name, bool head)
    {
        var dir = Path.Combine(CliHarness.TempDir(), name);
        SnapshotWriter.Write(Fixture(head), new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1.0" }, "cfg", null), dir);
        return dir;
    }

    private static string WriteConfig()
    {
        var path = Path.Combine(CliHarness.TempDir(), "analysis.json");
        File.WriteAllText(path, AnalysisJson, new UTF8Encoding(false));
        return path;
    }

    private static JsonDocument Parse(string json) => JsonDocument.Parse(json);

    [Fact]
    public async Task Impact_prints_deterministic_report_with_endpoint_test_and_unresolved_gap()
    {
        var baseDir = WriteSnapshot("base", false);
        var headDir = WriteSnapshot("head", true);
        var config = WriteConfig();
        var baseGraph = File.ReadAllBytes(Path.Combine(baseDir, "graph.jsonl"));
        var headGraph = File.ReadAllBytes(Path.Combine(headDir, "graph.jsonl"));

        var first = await CliHarness.Run("impact", baseDir, headDir, "--config", config);
        var second = await CliHarness.Run("impact", baseDir, headDir, "--config", config);

        Assert.Equal(0, first.Code);
        Assert.Equal("", first.Err);
        Assert.Equal(first.Out, second.Out);
        Assert.Equal(baseGraph, File.ReadAllBytes(Path.Combine(baseDir, "graph.jsonl")));
        Assert.Equal(headGraph, File.ReadAllBytes(Path.Combine(headDir, "graph.jsonl")));
        using var doc = Parse(first.Out);
        var root = doc.RootElement;
        Assert.Equal("change-impact/1", root.GetProperty("schema").GetString());
        Assert.Equal("single-repository", root.GetProperty("scope").GetString());
        Assert.Equal("unresolved", root.GetProperty("confidence").GetString());
        Assert.Equal("changed", root.GetProperty("changedSymbols")[0].GetProperty("change").GetString());
        Assert.Equal("core", root.GetProperty("changedSymbols")[0].GetProperty("module").GetString());
        Assert.Equal("endpoint", root.GetProperty("groups").GetProperty("endpoints")[0].GetProperty("key").GetString());
        Assert.Equal("test", root.GetProperty("groups").GetProperty("tests")[0].GetProperty("key").GetString());
        Assert.Contains(root.GetProperty("groups").GetProperty("files").EnumerateArray(), f => f.GetProperty("key").GetString() == "src/api/Routes.cs");
        Assert.Equal("maybe", root.GetProperty("unresolvedGaps")[0].GetProperty("from").GetString());
        Assert.Equal("core", root.GetProperty("unresolvedGaps")[0].GetProperty("to").GetString());
        Assert.Equal(5, root.GetProperty("affectedSymbols").GetArrayLength());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("affectedEndpointCount").GetInt32());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("affectedTestCount").GetInt32());
        Assert.Equal(1, root.GetProperty("summary").GetProperty("unresolvedGapCount").GetInt32());
    }

    [Fact]
    public async Task Impact_flags_depth_truncation_and_writes_out_file()
    {
        var baseDir = WriteSnapshot("base", false);
        var headDir = WriteSnapshot("head", true);
        var outPath = Path.Combine(CliHarness.TempDir(), "nested", "impact.json");

        var run = await CliHarness.Run("impact", baseDir, headDir, "--max-depth", "1", "--out", outPath);

        Assert.Equal(0, run.Code);
        Assert.Equal("", run.Err);
        Assert.Equal(outPath + "\n", run.Out);
        Assert.True(File.Exists(outPath));
        using var doc = Parse(File.ReadAllText(outPath));
        var root = doc.RootElement;
        Assert.True(root.GetProperty("flags").GetProperty("reachedDepthLimit").GetBoolean());
        Assert.True(root.GetProperty("truncated").GetBoolean());
        Assert.Equal("unresolved", root.GetProperty("confidence").GetString());
        Assert.DoesNotContain(root.GetProperty("affectedSymbols").EnumerateArray(), a => a.GetProperty("id").GetString() == "endpoint");
        Assert.Equal(1, root.GetProperty("options").GetProperty("maxDepth").GetInt32());
    }

    [Fact]
    public async Task Impact_rejects_bad_usage_and_unreadable_snapshots()
    {
        var baseDir = WriteSnapshot("base", false);
        var headDir = WriteSnapshot("head", true);
        var badConfig = Path.Combine(CliHarness.TempDir(), "bad-analysis.json");
        File.WriteAllText(badConfig, "{", new UTF8Encoding(false));

        Assert.Equal(2, (await CliHarness.Run("impact", baseDir)).Code);
        Assert.Equal(2, (await CliHarness.Run("impact", baseDir, headDir, "--max-depth", "11")).Code);
        Assert.Equal(2, (await CliHarness.Run("impact", baseDir, headDir, "--max-nodes", "0")).Code);
        Assert.Equal(2, (await CliHarness.Run("impact", baseDir, headDir, "--max-gaps", "nope")).Code);
        Assert.Equal(2, (await CliHarness.Run("impact", baseDir, headDir, "--unknown", "x")).Code);
        Assert.Equal(2, (await CliHarness.Run("impact", baseDir, headDir, "--config", badConfig)).Code);
        var missing = await CliHarness.Run("impact", Path.Combine(CliHarness.TempDir(), "missing"), headDir);
        Assert.Equal(1, missing.Code);
        Assert.Contains("Cannot read snapshot", missing.Err);
    }

    [Fact]
    public async Task Graph_with_base_embeds_blast_radius_using_the_same_impact_result()
    {
        var baseDir = WriteSnapshot("base", false);
        var headDir = WriteSnapshot("head", true);
        var config = WriteConfig();
        var outWithBase = Path.Combine(CliHarness.TempDir(), "with-base.html");
        var outNoBase = Path.Combine(CliHarness.TempDir(), "no-base.html");

        var withBase = await CliHarness.Run("graph", headDir, "--config", config, "--base", baseDir, "--out", outWithBase);
        var noBase = await CliHarness.Run("graph", headDir, "--config", config, "--out", outNoBase);
        Assert.Equal(0, withBase.Code);
        Assert.Equal(0, noBase.Code);

        using var impactDoc = Parse((await CliHarness.Run("impact", baseDir, headDir, "--config", config)).Out);
        static JsonElement Payload(string html)
        {
            var match = Regex.Match(html, "<script type=\"application/json\" id=\"snapshot-data\">([\\s\\S]*?)</script>");
            Assert.True(match.Success);
            return JsonDocument.Parse(match.Groups[1].Value).RootElement.Clone();
        }
        var blast = Payload(File.ReadAllText(outWithBase)).GetProperty("architecture").GetProperty("blastRadius");
        Assert.True(blast.GetProperty("available").GetBoolean());
        Assert.Equal(impactDoc.RootElement.GetProperty("confidence").GetString(), blast.GetProperty("confidence").GetString());
        Assert.Equal(impactDoc.RootElement.GetProperty("summary").GetProperty("affectedSymbolCount").GetInt32(),
            blast.GetProperty("summary").GetProperty("affectedSymbolCount").GetInt32());
        Assert.Equal("endpoint", blast.GetProperty("groups").GetProperty("endpoints")[0].GetProperty("key").GetString());
        Assert.Equal("test", blast.GetProperty("groups").GetProperty("tests")[0].GetProperty("key").GetString());
        Assert.Equal("maybe", blast.GetProperty("unresolvedGaps")[0].GetProperty("from").GetString());

        var absent = Payload(File.ReadAllText(outNoBase)).GetProperty("architecture").GetProperty("blastRadius");
        Assert.False(absent.GetProperty("available").GetBoolean());
    }
}
