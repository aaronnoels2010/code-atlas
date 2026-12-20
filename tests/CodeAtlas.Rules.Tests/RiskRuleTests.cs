using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Rules.Tests;

public class RiskRuleTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string kind, string? file = null, Dictionary<string, string>? facets = null, int line = 1)
    {
        var span = file is null ? null : new SourceSpan(file, line, 1, line, 8);
        return new Node(id, kind, id, span, "test", "1.0", facets ?? NoFacets);
    }

    private static Edge E(string from, string to, string kind, string? file = null, int line = 1,
        Confidence confidence = Confidence.Exact) =>
        new(from, to, kind, file is null ? null : new SourceSpan(file, line, 1, line, 8), "test", confidence, NoFacets);

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), []));
        return builder.Build();
    }

    private static (Graph Graph, AuditResult Audit) SecurityFixture()
    {
        var graph = G(
            [
                N("ep-orphan", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["http.method"] = "GET", ["http.path"] = "/orphan" }),
                N("ep-ok", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["http.method"] = "GET", ["http.path"] = "/ok" }),
                N("handler-ok", NodeKinds.Callable, "src/api/Routes.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 5),
                N("ep-benign", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["http.method"] = "GET", ["http.path"] = "/benign" }),
                N("handler-benign", NodeKinds.Callable, "src/api/Routes.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 20),
                N("ext::System.Diagnostics.Process.Start", NodeKinds.External),
                N("ext::System.Console.WriteLine", NodeKinds.External),
                N("ep-test", NodeKinds.Endpoint, facets: new Dictionary<string, string> { ["core.test"] = "true" }),
            ],
            [
                E("handler-ok", "ep-ok", EdgeKinds.Exposes, "src/api/Routes.cs", 6),
                E("handler-ok", "ext::System.Diagnostics.Process.Start", EdgeKinds.Calls, "src/api/Routes.cs", 8),
                E("handler-benign", "ep-benign", EdgeKinds.Exposes, "src/api/Routes.cs", 21),
                E("handler-benign", "ext::System.Console.WriteLine", EdgeKinds.Calls, "src/api/Routes.cs", 22),
            ]);
        var insight = TestData.Insight(graph);
        return (graph, TestData.Audit(insight));
    }

    [Fact]
    public void Security_rules_have_must_flag_and_must_not_flag_cases_with_confidence_and_evidence()
    {
        var (_, audit) = SecurityFixture();
        var gap = Assert.Single(audit.Findings, f => f.RuleId == RulesTexts.RuleEndpointInventoryId);
        Assert.Equal("ep-orphan", gap.Evidence.Single().FromNode);
        Assert.Equal(Confidence.Exact, gap.Confidence);
        Assert.Equal(FindingSeverity.Warning, gap.Severity);
        Assert.Equal(RulesTexts.CategorySecurity, gap.Category);

        var sink = Assert.Single(audit.Findings, f => f.RuleId == RulesTexts.RuleSensitiveSinkId);
        Assert.Contains("ep-ok", sink.Message);
        Assert.Contains("Process.Start", sink.Message);
        Assert.Contains("not data-flow proof", sink.Message);
        Assert.Equal(Confidence.Heuristic, sink.Confidence);
        Assert.NotEqual(Confidence.Exact, sink.Confidence);
        var step = Assert.Single(sink.Evidence);
        Assert.Equal("handler-ok", step.FromNode);
        Assert.Equal("ext::System.Diagnostics.Process.Start", step.ToNode);
        Assert.Equal("src/api/Routes.cs", step.Span!.FilePath);

        Assert.DoesNotContain(audit.Findings, f => f.Message.Contains("benign", StringComparison.Ordinal));
        Assert.DoesNotContain(audit.Findings, f => f.Message.Contains("ep-test", StringComparison.Ordinal));
        Assert.DoesNotContain(audit.Findings, f => f.RuleId == RulesTexts.RuleEndpointInventoryId && f.Message.Contains("ep-ok", StringComparison.Ordinal));

        Assert.Equal(4, audit.RequiresFacts.Count);
        Assert.Contains(audit.RequiresFacts, r => r.RuleId == "sec.taint-data-flow" && r.RequiredFacts.Contains("source-sink-taint"));
        Assert.Contains(audit.RequiresFacts, r => r.RuleId == "sec.auth-bypass");
        Assert.Contains(audit.RequiresFacts, r => r.RuleId == "perf.n-plus-one");
        Assert.Contains(audit.RequiresFacts, r => r.RuleId == "perf.runtime-blocking");
        Assert.DoesNotContain(audit.Findings, f => audit.RequiresFacts.Any(r => r.RuleId == f.RuleId));
        using var json = JsonDocument.Parse(audit.ToJson());
        Assert.Equal(4, json.RootElement.GetProperty("requiresFacts").GetArrayLength());

        var disabled = TestData.Audit(TestData.Insight(SecurityFixture().Graph),
            """{"disabledRules":["sec.endpoint-sensitive-sink"]}""");
        Assert.DoesNotContain(disabled.Findings, f => f.RuleId == RulesTexts.RuleSensitiveSinkId);
        Assert.Contains(disabled.Findings, f => f.RuleId == RulesTexts.RuleEndpointInventoryId);
    }

    [Fact]
    public void Performance_rules_respect_thresholds_and_do_not_flag_benign_calls()
    {
        var graph = G(
            [
                N("core", NodeKinds.Callable, "src/core/Core.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 10),
                N("c1", NodeKinds.Callable, "src/core/C1.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 2),
                N("c2", NodeKinds.Callable, "src/core/C2.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 2),
                N("c3", NodeKinds.Callable, "src/core/C3.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 2),
                N("worker", NodeKinds.Callable, "src/worker/Worker.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 5),
                N("benign", NodeKinds.Callable, "src/worker/Benign.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 5),
                N("ext::System.Threading.Thread.Sleep", NodeKinds.External),
                N("ext::System.Console.WriteLine", NodeKinds.External),
            ],
            [
                E("c1", "core", EdgeKinds.Calls, "src/core/C1.cs", 3),
                E("c2", "core", EdgeKinds.Calls, "src/core/C2.cs", 3),
                E("c3", "core", EdgeKinds.Calls, "src/core/C3.cs", 3),
                E("worker", "ext::System.Threading.Thread.Sleep", EdgeKinds.Calls, "src/worker/Worker.cs", 6),
                E("benign", "ext::System.Console.WriteLine", EdgeKinds.Calls, "src/worker/Benign.cs", 6),
            ]);
        var insight = TestData.Insight(graph);
        var defaults = TestData.Audit(insight);
        Assert.DoesNotContain(defaults.Findings, f => f.RuleId == RulesTexts.RuleHighFanInId);
        var blocking = Assert.Single(defaults.Findings, f => f.RuleId == RulesTexts.RuleBlockingCallId);
        Assert.Equal("worker", blocking.Evidence.Single().FromNode);
        Assert.Equal("ext::System.Threading.Thread.Sleep", blocking.Evidence.Single().ToNode);
        Assert.Equal(Confidence.Heuristic, blocking.Confidence);
        Assert.Equal(FindingSeverity.Note, blocking.Severity);
        Assert.DoesNotContain(defaults.Findings, f => f.Message.Contains("WriteLine", StringComparison.Ordinal));

        var tuned = TestData.Audit(insight, """{"thresholds":{"highFanIn":3}}""");
        var fanIn = Assert.Single(tuned.Findings, f => f.RuleId == RulesTexts.RuleHighFanInId);
        Assert.Equal("core", fanIn.Evidence.First().ToNode);
        Assert.Equal(3, fanIn.Evidence.Count);
        Assert.Equal(Confidence.Exact, fanIn.Confidence);
        Assert.Contains("threshold 3", fanIn.Message);
        Assert.Equal(tuned.ToJson(), TestData.Audit(TestData.Insight(graph), """{"thresholds":{"highFanIn":3}}""").ToJson());

        var above = TestData.Audit(insight, """{"thresholds":{"highFanIn":4}}""");
        Assert.DoesNotContain(above.Findings, f => f.RuleId == RulesTexts.RuleHighFanInId);

        var disabled = TestData.Audit(insight, """{"disabledRules":["perf.high-fan-in","perf.blocking-call"],"thresholds":{"highFanIn":2}}""");
        Assert.DoesNotContain(disabled.Findings, f => f.RuleId == RulesTexts.RuleHighFanInId || f.RuleId == RulesTexts.RuleBlockingCallId);

        Assert.Throws<RulesConfigException>(() => RulesConfig.Parse("""{"thresholds":{"highFanIn":1}}"""));
        Assert.Throws<RulesConfigException>(() => RulesConfig.Parse("""{"thresholds":{"other":2}}"""));
    }

    [Fact]
    public void Incomplete_facts_downgrade_risk_findings_to_unresolved()
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(
            [
                N("ep-gap", NodeKinds.Endpoint),
                N("worker", NodeKinds.Callable, "src/worker/Worker.cs", new Dictionary<string, string> { ["dotnet.accessibility"] = "public" }, 5),
                N("ext::System.Threading.Thread.Sleep", NodeKinds.External),
            ],
            [E("worker", "ext::System.Threading.Thread.Sleep", EdgeKinds.Calls, "src/worker/Worker.cs", 6)],
            [new Diagnostic("scan.too-many-elements", "truncated", null, "test")]));
        var audit = TestData.Audit(TestData.Insight(builder.Build()));
        Assert.All(audit.Findings.Where(f => f.Category is RulesTexts.CategorySecurity or RulesTexts.CategoryPerformance),
            f => Assert.Equal(Confidence.Unresolved, f.Confidence));
    }

    [Fact]
    public void Health_summary_uses_explicit_budgets_and_consistent_rule_counts()
    {
        var (_, audit) = SecurityFixture();
        var defaultHealth = HealthEvaluator.Evaluate(audit);
        Assert.Equal("health/1", defaultHealth.Schema);
        Assert.Equal("clear", defaultHealth.Status);
        Assert.Equal(audit.Summary.ReportedCount, defaultHealth.Summary.ReportedCount);
        Assert.Equal(defaultHealth.SecurityFindingCount, audit.Findings.Count(f => f.Category == "security"));
        Assert.Equal(defaultHealth.PerformanceFindingCount, audit.Findings.Count(f => f.Category == "performance"));
        Assert.Equal(2, defaultHealth.SecurityFindingCount);
        Assert.Equal(defaultHealth.Rules.Sum(r => r.Reported), audit.Findings.Count);
        Assert.Equal(4, defaultHealth.RequiresFacts.Count);
        Assert.All(defaultHealth.RequiresFacts, r => Assert.Equal("requires-facts", r.Status));
        Assert.DoesNotContain("\"score\"", defaultHealth.ToJson(), StringComparison.Ordinal);
        Assert.Equal(HealthJson.Render(defaultHealth), HealthEvaluator.Evaluate(audit).ToJson());

        var attention = HealthEvaluator.Evaluate(audit, HealthConfig.Parse("""{"schema":"health/1","maxWarnings":0}"""));
        Assert.Equal("attention", attention.Status);
        Assert.Contains(attention.Basis, b => b.Contains("maxWarnings 0", StringComparison.Ordinal));

        var strict = HealthEvaluator.Evaluate(audit, HealthConfig.Parse("""{"maxErrors":0,"maxWarnings":2}"""));
        Assert.Equal("clear", strict.Status);

        Assert.Throws<HealthConfigException>(() => HealthConfig.Parse("""{"maxErrors":-1}"""));
        Assert.Throws<HealthConfigException>(() => HealthConfig.Parse("""{"unknown":1}"""));
        Assert.Throws<HealthConfigException>(() => HealthConfig.Parse("""{"schema":"other/1"}"""));
    }
}
