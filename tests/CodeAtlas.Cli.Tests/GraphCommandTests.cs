using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class GraphCommandTests
{
    [Fact]
    public async Task Graph_writes_a_dashboard_file_and_prints_its_path()
    {
        var (id, dir) = await CliHarness.ScanFixture();
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");
        var r = await CliHarness.Run("graph", dir, "--out", outFile);
        Assert.Equal(0, r.Code);
        Assert.Equal(outFile, r.Out.Trim());
        Assert.True(File.Exists(outFile));
        var html = File.ReadAllText(outFile);
        Assert.StartsWith("<!doctype html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(id, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Graph_creates_the_output_directory()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var outFile = Path.Combine(CliHarness.TempDir(), "nested", "deeper", "graph.html");
        var r = await CliHarness.Run("graph", dir, "--out", outFile);
        Assert.Equal(0, r.Code);
        Assert.True(File.Exists(outFile));
    }

    [Fact]
    public async Task Graph_of_missing_snapshot_exits_1_and_writes_nothing()
    {
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");
        var r = await CliHarness.Run("graph", Path.Combine(CliHarness.TempDir(), "missing"), "--out", outFile);
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.NotEqual("", r.Err);
        Assert.False(File.Exists(outFile));
    }

    [Fact]
    public async Task Graph_without_out_exits_2()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("graph", dir);
        Assert.Equal(2, r.Code);
        Assert.Contains("--out", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Graph_with_an_unwritable_out_exits_1()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var outDir = CliHarness.TempDir();
        var r = await CliHarness.Run("graph", dir, "--out", outDir);
        Assert.Equal(1, r.Code);
        Assert.Contains(outDir, r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Graph_with_config_and_rules_embeds_architecture_and_findings()
    {
        var (snapshot, _) = WriteArchitectureSnapshot();
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");
        var config = WriteGraphTestFile("analysis.json", """
            {"schema":"analysis/1","modules":[
              {"id":"app","name":"App","layer":"ui","paths":["src/app"]},
              {"id":"lib","name":"Lib","layer":"domain","paths":["src/lib"]}
            ]}
            """);
        var rules = WriteGraphTestFile("rules.json", """
            {"schema":"rules/1","layerOrder":["ui","domain"],"forbiddenDependencies":[
              {"from":"app","to":"lib","reason":"App must not call domain directly."}
            ]}
            """);

        var result = await CliHarness.Run("graph", snapshot, "--out", outFile, "--config", config, "--rules", rules);

        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(outFile));
        var html = File.ReadAllText(outFile);
        Assert.Contains("architecture-view/1", html, StringComparison.Ordinal);
        var architecture = ParseArchitecture(html);
        var modules = architecture.GetProperty("modules").EnumerateArray().ToList();
        Assert.Equal(["app", "lib"], modules.Select(m => m.GetProperty("id").GetString()!).ToArray());
        var findings = architecture.GetProperty("findings").EnumerateArray().ToList();
        var forbidden = findings.Single(f => f.GetProperty("ruleId").GetString() == "arch.forbidden-dependency");
        Assert.Equal("1.0.0", forbidden.GetProperty("ruleVersion").GetString());
        Assert.Equal("error", forbidden.GetProperty("severity").GetString());
        Assert.Equal("src/app/A.cs", forbidden.GetProperty("evidence").EnumerateArray().First().GetProperty("span").GetProperty("file").GetString());
        Assert.Equal(5, forbidden.GetProperty("evidence").EnumerateArray().First().GetProperty("span").GetProperty("startLine").GetInt32());
        var app = modules.Single(m => m.GetProperty("id").GetString() == "app");
        Assert.Contains(app.GetProperty("findingRefs").EnumerateArray(),
            r => r.GetProperty("ruleId").GetString() == "arch.forbidden-dependency");
    }

    [Fact]
    public async Task Graph_with_baseline_suppresses_only_the_matching_finding()
    {
        var (snapshot, _) = WriteArchitectureSnapshot();
        var config = WriteGraphTestFile("analysis.json", """
            {"schema":"analysis/1","modules":[
              {"id":"app","name":"App","layer":"ui","paths":["src/app"]},
              {"id":"lib","name":"Lib","layer":"domain","paths":["src/lib"]}
            ]}
            """);
        var rules = WriteGraphTestFile("rules.json", """
            {"schema":"rules/1","layerOrder":["ui","domain"],"forbiddenDependencies":[
              {"from":"app","to":"lib","reason":"App must not call domain directly."}
            ]}
            """);
        var firstOut = Path.Combine(CliHarness.TempDir(), "with.html");
        var first = await CliHarness.Run("graph", snapshot, "--out", firstOut, "--config", config, "--rules", rules);
        Assert.Equal(0, first.Code);
        var firstArchitecture = ParseArchitecture(File.ReadAllText(firstOut));
        var fingerprint = firstArchitecture.GetProperty("findings").EnumerateArray()
            .Single(f => f.GetProperty("ruleId").GetString() == "arch.forbidden-dependency")
            .GetProperty("fingerprint").GetString();
        Assert.NotNull(fingerprint);
        var baseline = WriteGraphTestFile("baseline.json", $$"""
            {"schema":"baseline/1","suppressed":[
              {"ruleId":"arch.forbidden-dependency","fingerprint":"{{fingerprint}}"}
            ]}
            """);

        var outFile = Path.Combine(CliHarness.TempDir(), "suppressed.html");
        var result = await CliHarness.Run("graph", snapshot, "--out", outFile, "--config", config, "--rules", rules, "--baseline", baseline);

        Assert.Equal(0, result.Code);
        var architecture = ParseArchitecture(File.ReadAllText(outFile));
        Assert.Empty(architecture.GetProperty("findings").EnumerateArray());
        Assert.Equal(1, architecture.GetProperty("summary").GetProperty("suppressedFindingCount").GetInt32());
    }

    [Theory]
    [InlineData("--config")]
    [InlineData("--rules")]
    [InlineData("--baseline")]
    public async Task Graph_with_an_invalid_config_file_exits_2_and_writes_nothing(string flag)
    {
        var (snapshot, _) = WriteArchitectureSnapshot();
        var bad = WriteGraphTestFile("bad.json", "{ not json");
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");

        var result = await CliHarness.Run("graph", snapshot, "--out", outFile, flag, bad);

        Assert.Equal(2, result.Code);
        Assert.False(File.Exists(outFile));
        Assert.NotEmpty(result.Err);
    }

    [Fact]
    public async Task Graph_with_duplicate_missing_or_unknown_flags_exits_2()
    {
        var (snapshot, _) = WriteArchitectureSnapshot();
        var config = WriteGraphTestFile("analysis.json", """{"schema":"analysis/1","modules":[]}""");
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");

        foreach (string[] args in new[]
        {
            new[] { "graph", snapshot, "--out", outFile, "--config", config, "--config", config },
            new[] { "graph", snapshot, "--out", outFile, "--rules" },
            new[] { "graph", snapshot, "--out", outFile, "--unknown" },
        })
        {
            var result = await CliHarness.Run(args);
            Assert.Equal(2, result.Code);
            Assert.False(File.Exists(outFile));
            Assert.NotEmpty(result.Err);
        }
    }

    private static JsonElement ParseArchitecture(string html)
    {
        var match = Regex.Match(html, "<script type=\"application/json\" id=\"snapshot-data\">(.*?)</script>", RegexOptions.Singleline);
        Assert.True(match.Success);
        using var document = JsonDocument.Parse(match.Groups[1].Value);
        return document.RootElement.GetProperty("architecture").Clone();
    }

    private static (string Directory, string SnapshotId) WriteArchitectureSnapshot()
    {
        var directory = Path.Combine(CliHarness.TempDir(), "snap");
        var nodes = new[]
        {
            GraphNode("a1", "src/app/A.cs"),
            GraphNode("b1", "src/lib/B.cs"),
        };
        var edges = new[]
        {
            new Edge("a1", "b1", EdgeKinds.Calls, new SourceSpan("src/app/A.cs", 5, 1, 5, 4), "test", Confidence.Exact, EmptyFacets),
        };
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes, edges, []));
        var inputs = new SnapshotInputs(new Dictionary<string, string>(StringComparer.Ordinal) { ["test"] = "1.0" }, "cfg-test", null);
        var id = SnapshotWriter.Write(builder.Build(), inputs, directory).Value;
        return (directory, id);
    }

    private static Node GraphNode(string id, string file) =>
        new(id, NodeKinds.Callable, id, new SourceSpan(file, 2, 1, 2, 4), "test", "1.0",
            new Dictionary<string, string> { ["dotnet.accessibility"] = "public" });

    private static string WriteGraphTestFile(string name, string content)
    {
        var path = Path.Combine(CliHarness.TempDir(), name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static readonly IReadOnlyDictionary<string, string> EmptyFacets = new Dictionary<string, string>();
}
