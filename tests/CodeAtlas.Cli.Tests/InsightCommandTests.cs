using System.Text.Json;

namespace CodeAtlas.Cli.Tests;

public class InsightCommandTests
{
    private static JsonDocument Parse(string json) => JsonDocument.Parse(json);

    private static string[] ModuleIds(JsonDocument doc) =>
        doc.RootElement.GetProperty("modules").EnumerateArray()
            .Select(m => m.GetProperty("id").GetString()!).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Insights_prints_deterministic_json_and_does_not_mutate_the_snapshot()
    {
        var (id, dir) = await CliHarness.ScanFixture();
        var graphBytes = File.ReadAllBytes(Path.Combine(dir, "graph.jsonl"));
        var manifestBytes = File.ReadAllBytes(Path.Combine(dir, "manifest.json"));

        var first = await CliHarness.Run("insights", dir);
        var second = await CliHarness.Run("insights", dir);
        Assert.Equal(0, first.Code);
        Assert.Equal("", first.Err);
        Assert.Equal(first.Out, second.Out);

        using var doc = Parse(first.Out);
        var root = doc.RootElement;
        Assert.Equal("insights/1", root.GetProperty("schema").GetString());
        Assert.Matches("^[0-9a-f]{64}$", root.GetProperty("insightId").GetString());
        Assert.Equal(id, root.GetProperty("sourceSnapshotId").GetString());
        Assert.Equal(64, root.GetProperty("analysisConfigHash").GetString()!.Length);
        Assert.True(root.GetProperty("metrics").GetProperty("graphNodeCount").GetInt32() > 0);
        Assert.Equal(0, root.GetProperty("metrics").GetProperty("unmappedNodeCount").GetInt32());
        Assert.Equal(
            ["project:ConsoleApp", "project:CoreWeb", "project:Desktop", "project:Func", "project:Lib", "project:Tests", "project:WebFormsApp", "project:Wpf"],
            ModuleIds(doc));
        var lib = doc.RootElement.GetProperty("modules").EnumerateArray()
            .Single(m => m.GetProperty("id").GetString() == "project:Lib");
        Assert.Equal("inferred-project", lib.GetProperty("basis").GetString());
        Assert.Equal(["project:Lib/Lib.csproj"],
            lib.GetProperty("roots").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.DoesNotContain(Path.GetTempPath(), first.Out, StringComparison.Ordinal);
        Assert.DoesNotContain(dir, first.Out, StringComparison.Ordinal);

        Assert.Equal(graphBytes, File.ReadAllBytes(Path.Combine(dir, "graph.jsonl")));
        Assert.Equal(manifestBytes, File.ReadAllBytes(Path.Combine(dir, "manifest.json")));
    }

    [Fact]
    public async Task Insights_with_out_writes_utf8_lf_json_and_prints_the_path()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var outFile = Path.Combine(CliHarness.TempDir(), "nested", "insights.json");
        var written = await CliHarness.Run("insights", dir, "--out", outFile);
        Assert.Equal(0, written.Code);
        Assert.Equal(outFile, written.Out.Trim());
        Assert.Equal("", written.Err);

        var direct = await CliHarness.Run("insights", dir);
        Assert.Equal(direct.Out, File.ReadAllText(outFile));
        var bytes = File.ReadAllBytes(outFile);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.DoesNotContain('\r', File.ReadAllText(outFile));
    }

    [Fact]
    public async Task Insights_with_config_maps_modules_layers_and_dependencies()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var configPath = Path.Combine(CliHarness.TempDir(), "analysis.json");
        File.WriteAllText(configPath, """
            {"schema":"analysis/1","modules":[
              {"id":"web","name":"Web","layer":"presentation","paths":["CoreWeb"]},
              {"id":"domain","name":"Domain","layer":"domain","projects":["Lib"]},
              {"id":"tests","layer":"test","projects":["Tests"]}
            ]}
            """);
        var r = await CliHarness.Run("insights", dir, "--config", configPath);
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Err);
        Assert.DoesNotContain(configPath, r.Out, StringComparison.Ordinal);

        using var doc = Parse(r.Out);
        var modules = doc.RootElement.GetProperty("modules").EnumerateArray()
            .ToDictionary(m => m.GetProperty("id").GetString()!, m => m);
        var web = modules["web"];
        Assert.Equal("Web", web.GetProperty("name").GetString());
        Assert.Equal("presentation", web.GetProperty("layer").GetString());
        Assert.Equal("configured", web.GetProperty("basis").GetString());
        Assert.Equal(["path:CoreWeb"], web.GetProperty("roots").EnumerateArray().Select(x => x.GetString()!).ToArray());
        Assert.Equal("domain", modules["domain"].GetProperty("layer").GetString());
        Assert.Equal("test", modules["tests"].GetProperty("layer").GetString());

        var dep = doc.RootElement.GetProperty("dependencies").EnumerateArray()
            .Single(d => d.GetProperty("from").GetString() == "web" && d.GetProperty("to").GetString() == "domain");
        Assert.Equal(3, dep.GetProperty("edgeCount").GetInt32());
        Assert.Equal(["calls", "depends_on"],
            dep.GetProperty("edgeKinds").EnumerateArray().Select(k => k.GetProperty("key").GetString()!).ToArray());
    }

    [Fact]
    public async Task Insights_with_bad_input_exits_with_the_documented_code()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var missing = Path.Combine(CliHarness.TempDir(), "missing");
        var badConfig = Path.Combine(CliHarness.TempDir(), "bad-analysis.json");
        File.WriteAllText(badConfig, """{"modules":[{"id":"a"},{"id":"a"}]}""");
        var missingConfig = Path.Combine(CliHarness.TempDir(), "missing-analysis.json");
        var outDir = CliHarness.TempDir();

        var cases = new (string[] Args, int Code, string ErrPart)[]
        {
            (["insights", missing], 1, "Cannot read snapshot"),
            (["insights"], 2, "needs <snapshot>"),
            (["insights", dir, "--bogus"], 2, "does not accept"),
            (["insights", dir, "--config", missingConfig], 2, "Invalid analysis config"),
            (["insights", dir, "--config", badConfig], 2, "insight.config-duplicate-module"),
            (["insights", dir, "--out", outDir], 1, "Cannot write"),
        };
        foreach (var (args, code, errPart) in cases)
        {
            var r = await CliHarness.Run(args);
            Assert.Equal(code, r.Code);
            Assert.Equal("", r.Out);
            Assert.Contains(errPart, r.Err, StringComparison.Ordinal);
        }
    }
}
