using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class RiskHealthCommandTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string kind, string? file = null, Dictionary<string, string>? facets = null, int line = 1) =>
        new(id, kind, id, file is null ? null : new SourceSpan(file, line, 1, line, 8), "test", "1.0", facets ?? NoFacets);

    private static Edge E(string from, string to, string kind, string? file = null, int line = 1) =>
        new(from, to, kind, file is null ? null : new SourceSpan(file, line, 1, line, 8), "test", Confidence.Exact, NoFacets);

    private static (string Dir, string SnapshotId) WriteSnapshot()
    {
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var builder = new GraphBuilder();
        var publicFacet = new Dictionary<string, string> { ["dotnet.accessibility"] = "public" };
        builder.Add(new GraphFragment(
            [
                N("ep-orphan", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["http.path"] = "/orphan" }),
                N("ep-ok", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["http.path"] = "/ok" }),
                N("handler-ok", NodeKinds.Callable, "src/api/Routes.cs", publicFacet, 5),
                N("worker", NodeKinds.Callable, "src/worker/Worker.cs", publicFacet, 5),
                N("c1", NodeKinds.Callable, "src/core/C1.cs", publicFacet, 2),
                N("c2", NodeKinds.Callable, "src/core/C2.cs", publicFacet, 2),
                N("core", NodeKinds.Callable, "src/core/Core.cs", publicFacet, 2),
                N("ext::System.Diagnostics.Process.Start", NodeKinds.External),
                N("ext::System.Threading.Thread.Sleep", NodeKinds.External),
            ],
            [
                E("handler-ok", "ep-ok", EdgeKinds.Exposes, "src/api/Routes.cs", 6),
                E("handler-ok", "ext::System.Diagnostics.Process.Start", EdgeKinds.Calls, "src/api/Routes.cs", 8),
                E("worker", "ext::System.Threading.Thread.Sleep", EdgeKinds.Calls, "src/worker/Worker.cs", 6),
                E("c1", "core", EdgeKinds.Calls, "src/core/C1.cs", 3),
                E("c2", "core", EdgeKinds.Calls, "src/core/C2.cs", 3),
            ], []));
        var graph = builder.Build();
        var id = SnapshotWriter.Write(graph, new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1.0" }, "cfg-test", null), dir).Value;
        return (dir, id);
    }

    private static string WriteFile(string name, string content)
    {
        var path = Path.Combine(CliHarness.TempDir(), name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public async Task Health_command_prints_count_based_summary_and_honours_budgets_and_out()
    {
        var (dir, snapshotId) = WriteSnapshot();
        var audit = await CliHarness.Run("audit", dir, "--fail-on", "never");
        Assert.Equal(0, audit.Code);
        using var auditDoc = JsonDocument.Parse(audit.Out);
        var reported = auditDoc.RootElement.GetProperty("summary").GetProperty("reportedCount").GetInt32();

        var health = await CliHarness.Run("health", dir);
        Assert.Equal(0, health.Code);
        Assert.Equal("", health.Err);
        using var doc = JsonDocument.Parse(health.Out);
        var root = doc.RootElement;
        Assert.Equal("health/1", root.GetProperty("schema").GetString());
        Assert.Equal(snapshotId, root.GetProperty("sourceSnapshotId").GetString());
        Assert.Equal("rule-count-budgets", root.GetProperty("method").GetString());
        Assert.Equal("clear", root.GetProperty("status").GetString());
        Assert.Equal(reported, root.GetProperty("summary").GetProperty("reportedCount").GetInt32());
        Assert.Equal(4, root.GetProperty("requiresFacts").GetArrayLength());
        Assert.DoesNotContain("\"score\"", health.Out);
        Assert.Equal(health.Out, (await CliHarness.Run("health", dir)).Out);

        var outPath = Path.Combine(CliHarness.TempDir(), "reports", "health.json");
        var written = await CliHarness.Run("health", dir, "--out", outPath);
        Assert.Equal(0, written.Code);
        Assert.Equal(outPath + "\n", written.Out);
        Assert.Equal(health.Out, File.ReadAllText(outPath));

        var config = WriteFile("health.json", """{"schema":"health/1","maxWarnings":0}""");
        var budget = await CliHarness.Run("health", dir, "--health-config", config);
        Assert.Equal(0, budget.Code);
        using var budgetDoc = JsonDocument.Parse(budget.Out);
        Assert.Equal("attention", budgetDoc.RootElement.GetProperty("status").GetString());

        var badHealth = WriteFile("bad-health.json", """{"maxErrors":-1}""");
        var bad = await CliHarness.Run("health", dir, "--health-config", badHealth);
        Assert.Equal(2, bad.Code);
        Assert.Contains("Invalid health config", bad.Err);

        var badRules = WriteFile("bad-rules.json", """{"thresholds":{"highFanIn":1}}""");
        var badRulesRun = await CliHarness.Run("health", dir, "--rules", badRules);
        Assert.Equal(2, badRulesRun.Code);
        Assert.Contains("Invalid rules config", badRulesRun.Err);

        var missing = await CliHarness.Run("health", Path.Combine(CliHarness.TempDir(), "absent"));
        Assert.Equal(1, missing.Code);
    }

    [Fact]
    public async Task Dashboard_risk_counts_match_audit_and_sarif_and_embed_health()
    {
        var (dir, _) = WriteSnapshot();
        var rules = WriteFile("rules.json", """{"thresholds":{"highFanIn":2}}""");
        var healthConfig = WriteFile("health-strict.json", """{"schema":"health/1","maxWarnings":0}""");

        var auditResult = await CliHarness.Run("audit", dir, "--rules", rules, "--fail-on", "never");
        Assert.Equal(0, auditResult.Code);
        using var auditDoc = JsonDocument.Parse(auditResult.Out);
        var auditFindings = auditDoc.RootElement.GetProperty("findings").EnumerateArray().ToList();
        var reported = auditFindings.Count;
        var security = auditFindings.Count(f => f.GetProperty("category").GetString() == "security");
        var performance = auditFindings.Count(f => f.GetProperty("category").GetString() == "performance");
        Assert.True(security > 0 && performance > 0);

        var sarifResult = await CliHarness.Run("audit", dir, "--rules", rules, "--format", "sarif", "--fail-on", "never");
        Assert.Equal(0, sarifResult.Code);
        using var sarifDoc = JsonDocument.Parse(sarifResult.Out);
        var sarifResults = sarifDoc.RootElement.GetProperty("runs")[0].GetProperty("results");
        Assert.Equal(reported, sarifResults.GetArrayLength());
        Assert.Equal(security, sarifResults.EnumerateArray().Count(r => r.GetProperty("ruleId").GetString()!.StartsWith("sec.", StringComparison.Ordinal)));
        Assert.Equal(performance, sarifResults.EnumerateArray().Count(r => r.GetProperty("ruleId").GetString()!.StartsWith("perf.", StringComparison.Ordinal)));

        var htmlPath = Path.Combine(CliHarness.TempDir(), "graph.html");
        var graph = await CliHarness.Run("graph", dir, "--rules", rules, "--health-config", healthConfig, "--out", htmlPath);
        Assert.Equal(0, graph.Code);
        Assert.Equal("", graph.Err);
        var html = File.ReadAllText(htmlPath);
        var start = html.IndexOf("<script type=\"application/json\" id=\"snapshot-data\">", StringComparison.Ordinal);
        Assert.True(start >= 0);
        start = html.IndexOf('>', start) + 1;
        var end = html.IndexOf("</script>", start, StringComparison.Ordinal);
        using var payload = JsonDocument.Parse(html[start..end]);
        var architecture = payload.RootElement.GetProperty("architecture");
        var summary = architecture.GetProperty("summary");
        Assert.Equal(reported, summary.GetProperty("reportedFindingCount").GetInt32());
        Assert.Equal(security, summary.GetProperty("securityFindingCount").GetInt32());
        Assert.Equal(performance, summary.GetProperty("performanceFindingCount").GetInt32());
        var health = architecture.GetProperty("health");
        Assert.Equal("health/1", health.GetProperty("schema").GetString());
        Assert.Equal("attention", health.GetProperty("status").GetString());
        Assert.Equal(reported, health.GetProperty("summary").GetProperty("reportedCount").GetInt32());
        Assert.Equal(security, health.GetProperty("risk").GetProperty("securityFindingCount").GetInt32());
        Assert.Equal(performance, health.GetProperty("risk").GetProperty("performanceFindingCount").GetInt32());
        Assert.Contains("health", html);

        var bad = await CliHarness.Run("graph", dir, "--health-config", WriteFile("bad-health.json", """{"unknown":1}"""), "--out", htmlPath);
        Assert.Equal(2, bad.Code);
        Assert.Contains("Invalid health config", bad.Err);
    }
}
