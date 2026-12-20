using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class AuditCommandTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string file, int line = 1) =>
        new(id, NodeKinds.Callable, id, new SourceSpan(file, line, 1, line, 2), "test", "1.0",
            new Dictionary<string, string> { ["dotnet.accessibility"] = "public" });

    private static Edge E(string from, string to, string file, int line) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan(file, line, 1, line, 2), "test", Confidence.Exact, NoFacets);

    private static (string Dir, string SnapshotId) WriteSnapshot()
    {
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(
            [N("a1", "src/a/A.cs", 2), N("b1", "src/b/B.cs", 2)],
            [E("a1", "b1", "src/a/A.cs", 5)], []));
        var graph = builder.Build();
        var inputs = new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1.0" }, "cfg-test", null);
        var id = SnapshotWriter.Write(graph, inputs, dir).Value;
        return (dir, id);
    }

    private static string WriteFile(string name, string content)
    {
        var path = Path.Combine(CliHarness.TempDir(), name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static string AnalysisConfig() => WriteFile("analysis.json", """
        {"schema":"analysis/1","modules":[
          {"id":"a","name":"A","layer":"domain","paths":["src/a"]},
          {"id":"b","name":"B","layer":"domain","paths":["src/b"]}
        ]}
        """);

    private static string ForbiddenRules() => WriteFile("rules.json", """
        {"schema":"rules/1","forbiddenDependencies":[
          {"from":"a","to":"b","reason":"No direct dependency."}
        ]}
        """);

    private static JsonDocument Parse(string json) => JsonDocument.Parse(json);

    [Fact]
    public async Task Audit_clean_snapshot_exits_zero_and_does_not_mutate_the_snapshot()
    {
        var (dir, snapshotId) = WriteSnapshot();
        var config = AnalysisConfig();
        var graphBytes = File.ReadAllBytes(Path.Combine(dir, "graph.jsonl"));
        var manifestBytes = File.ReadAllBytes(Path.Combine(dir, "manifest.json"));

        var first = await CliHarness.Run("audit", dir, "--config", config);
        var second = await CliHarness.Run("audit", dir, "--config", config);

        Assert.Equal(0, first.Code);
        Assert.Equal("", first.Err);
        Assert.Equal(first.Out, second.Out);
        using var doc = Parse(first.Out);
        var root = doc.RootElement;
        Assert.Equal("audit/1", root.GetProperty("schema").GetString());
        Assert.Equal(snapshotId, root.GetProperty("sourceSnapshotId").GetString());
        Assert.Equal(0, root.GetProperty("summary").GetProperty("reportedCount").GetInt32());
        Assert.Empty(root.GetProperty("findings").EnumerateArray());
        Assert.Equal(graphBytes, File.ReadAllBytes(Path.Combine(dir, "graph.jsonl")));
        Assert.Equal(manifestBytes, File.ReadAllBytes(Path.Combine(dir, "manifest.json")));
    }

    [Fact]
    public async Task Audit_note_only_exits_zero_by_default_and_fails_with_fail_on_note()
    {
        var (dir, _) = WriteSnapshot();
        var config = WriteFile("analysis-a.json", """{"modules":[{"id":"a","paths":["src"]}]}""");

        var defaultRun = await CliHarness.Run("audit", dir, "--config", config);
        Assert.Equal(0, defaultRun.Code);
        Assert.Equal("", defaultRun.Err);
        using (var doc = Parse(defaultRun.Out))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("noteCount").GetInt32());
            Assert.Equal(RulesText.RuleIsolatedId, doc.RootElement.GetProperty("findings")[0].GetProperty("ruleId").GetString());
        }

        var noteRun = await CliHarness.Run("audit", dir, "--config", config, "--fail-on", "note");
        Assert.Equal(1, noteRun.Code);
        Assert.Equal("", noteRun.Err);
    }

    [Fact]
    public async Task Audit_reports_forbidden_finding_with_span_and_honours_fail_on_thresholds()
    {
        var (dir, _) = WriteSnapshot();
        var config = AnalysisConfig();
        var rules = ForbiddenRules();

        var result = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules);
        Assert.Equal(1, result.Code);
        Assert.Equal("", result.Err);
        using var doc = Parse(result.Out);
        var finding = Assert.Single(doc.RootElement.GetProperty("findings").EnumerateArray());
        Assert.Equal("arch.forbidden-dependency", finding.GetProperty("ruleId").GetString());
        Assert.Equal("1.0.0", finding.GetProperty("ruleVersion").GetString());
        Assert.Equal("error", finding.GetProperty("severity").GetString());
        Assert.Matches("^[0-9a-f]{64}$", finding.GetProperty("fingerprint").GetString());
        var span = finding.GetProperty("evidence")[0].GetProperty("span");
        Assert.Equal("src/a/A.cs", span.GetProperty("file").GetString());
        Assert.Equal(5, span.GetProperty("startLine").GetInt32());

        Assert.Equal(1, (await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--fail-on", "error")).Code);
        Assert.Equal(1, (await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--fail-on", "warning")).Code);
        var never = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--fail-on", "never");
        Assert.Equal(0, never.Code);
        Assert.Contains("arch.forbidden-dependency", never.Out, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Audit_baseline_suppresses_only_the_matching_fingerprint_and_rule()
    {
        var (dir, _) = WriteSnapshot();
        var config = AnalysisConfig();
        var rules = ForbiddenRules();
        var baseRun = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules);
        using var baseDoc = Parse(baseRun.Out);
        var finding = baseDoc.RootElement.GetProperty("findings")[0];
        var ruleId = finding.GetProperty("ruleId").GetString()!;
        var fingerprint = finding.GetProperty("fingerprint").GetString()!;
        var matchedBaseline = WriteFile("baseline.json", $$"""
            {"schema":"baseline/1","suppressed":[{"ruleId":"{{ruleId}}","fingerprint":"{{fingerprint}}"}]}
            """);

        var suppressed = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--baseline", matchedBaseline);
        Assert.Equal(0, suppressed.Code);
        Assert.Equal("", suppressed.Err);
        using (var doc = Parse(suppressed.Out))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("findingCount").GetInt32());
            Assert.Equal(0, doc.RootElement.GetProperty("summary").GetProperty("reportedCount").GetInt32());
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("suppressedCount").GetInt32());
            Assert.Empty(doc.RootElement.GetProperty("findings").EnumerateArray());
            Assert.Equal(fingerprint, doc.RootElement.GetProperty("suppressed")[0].GetProperty("fingerprint").GetString());
        }

        var wrongFingerprint = WriteFile("baseline-wrong.json", $$"""
            {"suppressed":[{"ruleId":"{{ruleId}}","fingerprint":"{{new string('0', 64)}}"}]}
            """);
        var wrongFingerprintRun = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--baseline", wrongFingerprint);
        Assert.Equal(1, wrongFingerprintRun.Code);
        using (var doc = Parse(wrongFingerprintRun.Out))
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("reportedCount").GetInt32());

        var wrongRule = WriteFile("baseline-rule.json", $$"""
            {"suppressed":[{"ruleId":"arch.isolated-component","fingerprint":"{{fingerprint}}"}]}
            """);
        var wrongRuleRun = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--baseline", wrongRule);
        Assert.Equal(1, wrongRuleRun.Code);
        using (var doc = Parse(wrongRuleRun.Out))
            Assert.Equal(1, doc.RootElement.GetProperty("summary").GetProperty("reportedCount").GetInt32());
    }

    [Fact]
    public async Task Audit_sarif_format_out_writes_utf8_lf_and_prints_the_path()
    {
        var (dir, _) = WriteSnapshot();
        var config = AnalysisConfig();
        var rules = ForbiddenRules();
        var outFile = Path.Combine(CliHarness.TempDir(), "nested", "audit.sarif");

        var written = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules,
            "--format", "sarif", "--out", outFile, "--fail-on", "never");
        Assert.Equal(0, written.Code);
        Assert.Equal("", written.Err);
        Assert.Equal(outFile, written.Out.Trim());
        var text = File.ReadAllText(outFile);
        var bytes = File.ReadAllBytes(outFile);
        Assert.NotEqual(0xEF, bytes[0]);
        Assert.Equal((byte)'\n', bytes[^1]);
        Assert.DoesNotContain('\r', text);
        using (var doc = Parse(text))
        {
            Assert.Equal("2.1.0", doc.RootElement.GetProperty("version").GetString());
            Assert.Single(doc.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray());
        }

        var direct = await CliHarness.Run("audit", dir, "--config", config, "--rules", rules, "--format", "sarif", "--fail-on", "never");
        Assert.Equal(0, direct.Code);
        Assert.Equal(direct.Out, text);
    }

    [Fact]
    public async Task Audit_errors_use_the_documented_exit_codes()
    {
        var (dir, _) = WriteSnapshot();
        var config = AnalysisConfig();
        var missingDir = Path.Combine(CliHarness.TempDir(), "missing");
        var badAnalysis = WriteFile("bad-analysis.json", """{"modules":[{"id":"a"},{"id":"a"}]}""");
        var badRules = WriteFile("bad-rules.json", """{"unknown":1}""");
        var badBaseline = WriteFile("bad-baseline.json", """{}""");
        var missingBaseline = Path.Combine(CliHarness.TempDir(), "missing-baseline.json");
        var outDir = CliHarness.TempDir();
        var cases = new (string[] Args, int Code, string ErrPart)[]
        {
            (["audit", missingDir, "--config", config], 1, "Cannot read snapshot"),
            (["audit"], 2, "needs <snapshot>"),
            (["audit", dir, "--bogus"], 2, "does not accept"),
            (["audit", dir, "--format"], 2, "needs --format <json|sarif>"),
            (["audit", dir, "--format", "xml"], 2, "Invalid --format"),
            (["audit", dir, "--fail-on", "info"], 2, "Invalid --fail-on"),
            (["audit", dir, "--config", badAnalysis], 2, "Invalid analysis config"),
            (["audit", dir, "--config", config, "--rules", badRules], 2, "Invalid rules config"),
            (["audit", dir, "--config", config, "--rules", badRules], 2, "rules.config-unknown-key"),
            (["audit", dir, "--config", config, "--baseline", badBaseline], 2, "Invalid baseline"),
            (["audit", dir, "--config", config, "--baseline", missingBaseline], 2, "rules.baseline-unreadable"),
            (["audit", dir, "--config", config, "--out", outDir], 1, "Cannot write"),
        };
        foreach (var (args, code, errPart) in cases)
        {
            var r = await CliHarness.Run(args);
            Assert.Equal(code, r.Code);
            Assert.Equal("", r.Out);
            Assert.Contains(errPart, r.Err, StringComparison.Ordinal);
        }
    }

    private static class RulesText
    {
        public const string RuleIsolatedId = "arch.isolated-component";
    }
}
