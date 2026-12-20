using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Rules.Tests;

public class RuleEngineTests
{
    private static AuditResult AnalyzeCycleGraph(string? rulesJson = null)
    {
        var graph = TestData.G(
            [TestData.N("a1", "src/a/A.cs"), TestData.N("b1", "src/b/B.cs"), TestData.N("c1", "src/c/C.cs")],
            [
                TestData.E("a1", "b1", file: "src/a/A.cs", line: 3),
                TestData.E("b1", "c1", file: "src/b/B.cs", line: 4),
                TestData.E("c1", "a1", file: "src/c/C.cs", line: 5),
            ]);
        var analysis = TestData.AnalysisConfigJson(("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"), ("c", "unclassified", "src/c"));
        return TestData.Audit(TestData.Insight(graph, analysis), rulesJson);
    }

    [Fact]
    public void Cycles_rule_flags_cyclic_modules_with_evidence_and_version()
    {
        var result = AnalyzeCycleGraph();

        var finding = Assert.Single(result.Findings, f => f.RuleId == RulesTexts.RuleCycleId);
        Assert.Equal(RulesTexts.RuleVersion, finding.RuleVersion);
        Assert.Equal(RulesTexts.CategoryStructure, finding.Category);
        Assert.Equal(FindingSeverity.Error, finding.Severity);
        Assert.Equal(Confidence.Exact, finding.Confidence);
        Assert.Matches("^[0-9a-f]{64}$", finding.Fingerprint);
        Assert.Contains("a, b, c", finding.Message);
        Assert.Equal(3, finding.Evidence.Count);
        Assert.All(finding.Evidence, e => Assert.NotNull(e.Span));
        Assert.False(finding.EvidenceTruncated);
        Assert.Equal(1, result.Summary.ErrorCount);
    }

    [Fact]
    public void Cycles_rule_does_not_flag_acyclic_modules()
    {
        var graph = TestData.G(
            [TestData.N("a1", "src/a/A.cs"), TestData.N("b1", "src/b/B.cs")],
            [TestData.E("a1", "b1", file: "src/a/A.cs", line: 1)]);
        var analysis = TestData.AnalysisConfigJson(("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"));

        var result = TestData.Audit(TestData.Insight(graph, analysis));

        Assert.Empty(result.Findings);
        Assert.Empty(result.Suppressed);
    }

    [Fact]
    public void Forbidden_dependency_rule_matches_module_and_layer_selectors_with_source_spans()
    {
        var graph = TestData.G(
            [TestData.N("web1", "src/web/App.cs"), TestData.N("domain1", "src/domain/Entity.cs"), TestData.N("infra1", "src/infra/Repo.cs")],
            [
                TestData.E("web1", "domain1", file: "src/web/App.cs", line: 17),
                TestData.E("web1", "infra1", file: "src/web/App.cs", line: 23),
                TestData.E("domain1", "infra1", file: "src/domain/Entity.cs", line: 31),
            ]);
        var analysis = TestData.AnalysisConfigJson(
            ("web", "presentation", "src/web"), ("domain", "domain", "src/domain"), ("infra", "infrastructure", "src/infra"));
        var rules = """
            {"forbiddenDependencies":[
              {"from":"layer:presentation","to":"domain","reason":"Presentation may not use the domain directly."},
              {"from":"web","to":"infra"}
            ]}
            """;

        var result = TestData.Audit(TestData.Insight(graph, analysis), rules);

        var findings = result.Findings.Where(f => f.RuleId == RulesTexts.RuleForbiddenId).OrderBy(f => f.Fingerprint, StringComparer.Ordinal).ToList();
        Assert.Equal(2, findings.Count);
        Assert.All(findings, f =>
        {
            Assert.Equal(RulesTexts.RuleVersion, f.RuleVersion);
            Assert.Equal(FindingSeverity.Error, f.Severity);
            Assert.Equal(Confidence.Exact, f.Confidence);
            Assert.Single(f.Evidence);
            Assert.NotNull(f.Evidence[0].Span);
            Assert.Equal("src/web/App.cs", f.Evidence[0].Span!.FilePath);
        });
        Assert.Contains(findings, f => f.Message.Contains("Presentation may not use the domain directly.") && f.Evidence[0].Span!.StartLine == 17);
        Assert.Contains(findings, f => f.Evidence[0].Span!.StartLine == 23 && f.Message.Contains($"Module 'web' depends on 'infra'"));
        Assert.DoesNotContain(findings, f => f.Evidence[0].Span!.StartLine == 31);
    }

    [Fact]
    public void Layer_bypass_rule_flags_only_downward_skips_in_layer_order()
    {
        var graph = TestData.G(
            [
                TestData.N("web1", "src/web/App.cs"), TestData.N("api1", "src/api/Api.cs"),
                TestData.N("domain1", "src/domain/Entity.cs"), TestData.N("infra1", "src/infra/Repo.cs"),
            ],
            [
                TestData.E("web1", "api1", file: "src/web/App.cs", line: 1),
                TestData.E("api1", "domain1", file: "src/api/Api.cs", line: 2),
                TestData.E("web1", "domain1", file: "src/web/App.cs", line: 3),
                TestData.E("domain1", "web1", file: "src/domain/Entity.cs", line: 4),
            ]);
        var analysis = TestData.AnalysisConfigJson(
            ("web", "presentation", "src/web"), ("api", "application", "src/api"),
            ("domain", "domain", "src/domain"), ("infra", "infrastructure", "src/infra"));
        var rules = """{"layerOrder":["presentation","application","domain","infrastructure"]}""";

        var result = TestData.Audit(TestData.Insight(graph, analysis), rules);

        var finding = Assert.Single(result.Findings, f => f.RuleId == RulesTexts.RuleLayerBypassId);
        Assert.Equal(FindingSeverity.Warning, finding.Severity);
        Assert.Equal(Confidence.Exact, finding.Confidence);
        Assert.Contains("bypassing application", finding.Message);
        Assert.Equal(3, finding.Evidence.Single().Span!.StartLine);
        Assert.Matches("^[0-9a-f]{64}$", finding.Fingerprint);
    }

    [Fact]
    public void Isolated_component_rule_flags_only_modules_without_cross_module_dependencies()
    {
        var graph = TestData.G(
            [TestData.N("a1", "src/a/A.cs"), TestData.N("b1", "src/b/B.cs"), TestData.N("leaf1", "src/leaf/Leaf.cs"), TestData.N("lonely1", "src/lonely/Lonely.cs")],
            [
                TestData.E("a1", "b1", file: "src/a/A.cs", line: 1),
                TestData.E("b1", "leaf1", file: "src/b/B.cs", line: 2),
            ]);
        var analysis = TestData.AnalysisConfigJson(
            ("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"),
            ("leaf", "unclassified", "src/leaf"), ("lonely", "unclassified", "src/lonely"));

        var result = TestData.Audit(TestData.Insight(graph, analysis));

        var finding = Assert.Single(result.Findings);
        Assert.Equal(RulesTexts.RuleIsolatedId, finding.RuleId);
        Assert.Equal(FindingSeverity.Note, finding.Severity);
        Assert.Equal(Confidence.Exact, finding.Confidence);
        Assert.Contains("'lonely'", finding.Message);
        var evidence = Assert.Single(finding.Evidence);
        Assert.Equal("module", evidence.Kind);
        Assert.Equal("lonely", evidence.Module);
        Assert.Equal(["path:src/lonely"], evidence.Roots);
        Assert.Null(evidence.Span);
    }

    [Fact]
    public void Disabled_rules_are_not_evaluated()
    {
        var rules = """{"disabledRules":["arch.cycle","arch.isolated-component"]}""";

        var result = AnalyzeCycleGraph(rules);

        Assert.Empty(result.Findings);
        Assert.Equal(0, result.Summary.FindingCount);
    }

    [Fact]
    public void Baseline_suppresses_only_the_matching_rule_and_fingerprint()
    {
        var graph = TestData.G(
            [TestData.N("a1", "src/a/A.cs"), TestData.N("b1", "src/b/B.cs"), TestData.N("c1", "src/c/C.cs")],
            [
                TestData.E("a1", "b1", file: "src/a/A.cs", line: 1),
                TestData.E("b1", "a1", file: "src/b/B.cs", line: 2),
            ]);
        var analysis = TestData.AnalysisConfigJson(
            ("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"), ("c", "unclassified", "src/c"));
        var insight = TestData.Insight(graph, analysis);
        var all = TestData.Audit(insight);
        var cycle = all.Findings.Single(f => f.RuleId == RulesTexts.RuleCycleId);
        var isolated = all.Findings.Single(f => f.RuleId == RulesTexts.RuleIsolatedId);

        var matched = TestData.Audit(insight, baselineJson: $$"""{"schema":"baseline/1","suppressed":[{"ruleId":"{{cycle.RuleId}}","fingerprint":"{{cycle.Fingerprint}}"}]}""");
        Assert.Equal([isolated.Fingerprint], matched.Findings.Select(f => f.Fingerprint).ToArray());
        Assert.Equal([cycle.Fingerprint], matched.Suppressed.Select(f => f.Fingerprint).ToArray());
        Assert.Equal(2, matched.Summary.FindingCount);
        Assert.Equal(1, matched.Summary.ReportedCount);
        Assert.Equal(1, matched.Summary.SuppressedCount);
        Assert.Equal(0, matched.Summary.ErrorCount);
        Assert.Equal(1, matched.Summary.NoteCount);

        var wrongFingerprint = new string('0', 64);
        var mismatched = TestData.Audit(insight, baselineJson: $$"""{"schema":"baseline/1","suppressed":[{"ruleId":"{{cycle.RuleId}}","fingerprint":"{{wrongFingerprint}}"}]}""");
        Assert.Equal(2, mismatched.Findings.Count);
        Assert.Empty(mismatched.Suppressed);

        var wrongRule = TestData.Audit(insight, baselineJson: $$"""{"schema":"baseline/1","suppressed":[{"ruleId":"{{RulesTexts.RuleIsolatedId}}","fingerprint":"{{cycle.Fingerprint}}"}]}""");
        Assert.Equal(2, wrongRule.Findings.Count);
        Assert.Empty(wrongRule.Suppressed);
    }

    [Fact]
    public void Finding_fingerprints_are_stable_when_lines_move()
    {
        var analysis = TestData.AnalysisConfigJson(("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"));
        var rules = """{"forbiddenDependencies":[{"from":"a","to":"b"}]}""";
        var firstGraph = TestData.G(
            [TestData.N("a1", "src/a/A.cs", 1), TestData.N("b1", "src/b/B.cs", 1)],
            [TestData.E("a1", "b1", file: "src/a/A.cs", line: 1)]);
        var movedGraph = TestData.G(
            [TestData.N("a1", "src/a/A.cs", 80), TestData.N("b1", "src/b/B.cs", 90)],
            [TestData.E("a1", "b1", file: "src/a/A.cs", line: 79)]);
        var first = TestData.Audit(TestData.Insight(firstGraph, analysis), rules);
        var moved = TestData.Audit(TestData.Insight(movedGraph, analysis), rules);

        Assert.NotEqual(first.InsightId, moved.InsightId);
        Assert.Equal(
            first.Findings.Single(f => f.RuleId == RulesTexts.RuleForbiddenId).Fingerprint,
            moved.Findings.Single(f => f.RuleId == RulesTexts.RuleForbiddenId).Fingerprint);
    }

    [Fact]
    public void Finding_evidence_is_capped_at_twelve_edges_and_reports_truncation()
    {
        var nodes = Enumerable.Range(0, 5).Select(i => TestData.N($"m{i}", $"src/m{i}/M{i}.cs")).ToArray();
        var edges = new List<Edge>();
        for (var i = 0; i < 5; i++)
            for (var line = 1; line <= 3; line++)
                edges.Add(TestData.E($"m{i}", $"m{(i + 1) % 5}", file: $"src/m{i}/M{i}.cs", line: line));
        var graph = TestData.G(nodes, edges);
        var analysis = TestData.AnalysisConfigJson(Enumerable.Range(0, 5).Select(i => ($"m{i}", "unclassified", $"src/m{i}")).ToArray());

        var result = TestData.Audit(TestData.Insight(graph, analysis));

        var finding = Assert.Single(result.Findings, f => f.RuleId == RulesTexts.RuleCycleId);
        Assert.Equal(RuleEngine.MaxEvidencePerFinding, finding.Evidence.Count);
        Assert.True(finding.EvidenceTruncated);
    }

    [Fact]
    public void Audit_json_is_deterministic_and_carries_metadata_summary_and_evidence()
    {
        var graph = TestData.G(
            [TestData.N("web1", "web/App.cs"), TestData.N("api1", "api/Api.cs")],
            [TestData.E("web1", "api1", EdgeKinds.References, "web/App.cs", line: 12, confidence: Confidence.Heuristic)]);
        var rules = """{"forbiddenDependencies":[{"from":"path:web","to":"path:api","reason":"cross-layer call"}]}""";
        var insight = TestData.Insight(graph);
        var result = TestData.Audit(insight, rules);

        var first = result.ToJson();
        var second = TestData.Audit(insight, rules).ToJson();
        Assert.Equal(first, second);
        Assert.EndsWith("\n", first);
        Assert.DoesNotContain("\r", first);
        using var doc = TestData.Json(first);
        var root = doc.RootElement;
        Assert.Equal("audit/1", root.GetProperty("schema").GetString());
        Assert.Equal("snap-1", root.GetProperty("sourceSnapshotId").GetString());
        Assert.Equal(insight.InsightId, root.GetProperty("insightId").GetString());
        Assert.Equal(64, root.GetProperty("analysisConfigHash").GetString()!.Length);
        Assert.Equal(RulesConfig.Parse(rules).Hash(), root.GetProperty("rulesConfigHash").GetString());
        Assert.Equal("codeatlas-architecture", root.GetProperty("rulePack").GetProperty("id").GetString());
        Assert.Equal("1.2.0", root.GetProperty("rulePack").GetProperty("version").GetString());
        var summary = root.GetProperty("summary");
        Assert.Equal(1, summary.GetProperty("findingCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("reportedCount").GetInt32());
        Assert.Equal(0, summary.GetProperty("suppressedCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("errorCount").GetInt32());

        var finding = Assert.Single(root.GetProperty("findings").EnumerateArray());
        Assert.Equal(RulesTexts.RuleForbiddenId, finding.GetProperty("ruleId").GetString());
        Assert.Equal("1.0.0", finding.GetProperty("ruleVersion").GetString());
        Assert.Equal("structure", finding.GetProperty("category").GetString());
        Assert.Equal("error", finding.GetProperty("severity").GetString());
        Assert.Equal("heuristic", finding.GetProperty("confidence").GetString());
        Assert.Matches("^[0-9a-f]{64}$", finding.GetProperty("fingerprint").GetString());
        Assert.Contains("cross-layer call", finding.GetProperty("message").GetString());
        Assert.NotEmpty(finding.GetProperty("remediation").GetString()!);
        Assert.False(finding.GetProperty("evidenceTruncated").GetBoolean());
        var evidence = Assert.Single(finding.GetProperty("evidence").EnumerateArray());
        Assert.Equal("edge", evidence.GetProperty("kind").GetString());
        Assert.Equal("web1", evidence.GetProperty("from").GetString());
        Assert.Equal("references", evidence.GetProperty("edgeKind").GetString());
        Assert.Equal("api1", evidence.GetProperty("to").GetString());
        Assert.Equal("heuristic", evidence.GetProperty("confidence").GetString());
        var span = evidence.GetProperty("span");
        Assert.Equal("web/App.cs", span.GetProperty("file").GetString());
        Assert.Equal(12, span.GetProperty("startLine").GetInt32());
        Assert.Empty(root.GetProperty("suppressed").EnumerateArray());
        Assert.DoesNotContain(Path.GetTempPath(), first, StringComparison.Ordinal);
    }
}
