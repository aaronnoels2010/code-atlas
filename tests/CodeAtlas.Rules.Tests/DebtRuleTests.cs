using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.History;
using CodeAtlas.Insights;

namespace CodeAtlas.Rules.Tests;

public sealed class DebtRuleTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();
    private const string AnalysisJson = """
        {"schema":"analysis/1","modules":[
          {"id":"app","name":"App","layer":"ui","paths":["src/app"]},
          {"id":"lib","name":"Lib","layer":"core","paths":["src/lib"]}
        ]}
        """;

    private static Node N(string id, string kind, string name, string file, params (string, string)[] facets) =>
        new(id, kind, name, new SourceSpan(file, 1, 1, 2, 2), "test", "1.0",
            facets.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal));

    private static Edge E(string from, string to, string kind = EdgeKinds.Calls, string? file = null,
        Confidence confidence = Confidence.Exact, int line = 1) =>
        new(from, to, kind, file is null ? null : new SourceSpan(file, line, 1, line, 2), "test", confidence, NoFacets);

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), []));
        return builder.Build();
    }

    private static (Graph Graph, HistoryReadResult History) Fixture()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/A.cs"),
                N("live", NodeKinds.Callable, "Live", "src/app/A.cs", ("dotnet.accessibility", "public")),
                N("ext", NodeKinds.External, "Missing", "src/app/A.cs"),
                N("dead", NodeKinds.Callable, "Unused", "src/app/Dead.cs"),
                N("lib1", NodeKinds.Callable, "Lib1", "src/lib/B.cs", ("dotnet.accessibility", "public")),
            ],
            [
                E("endpoint:http", "live"),
                E("live", "ext", file: "src/app/A.cs", confidence: Confidence.Unresolved, line: 1),
                E("live", "ext", file: "src/app/A.cs", confidence: Confidence.Unresolved, line: 2),
                E("live", "lib1"),
            ]);
        var history = new HistoryReadResult(
            new HistorySnapshot(
                "history/1", "digest-rules", "history-config-hash", 4, false,
                [
                    new HistoryFile("src/app/A.cs", 4, 12, 3, 100, 400,
                        [new HistoryAuthor("Alice", 3), new HistoryAuthor("Bob", 1)]),
                    new HistoryFile("src/lib/B.cs", 2, 4, 1, 200, 300,
                        [new HistoryAuthor("Alice", 1), new HistoryAuthor("Bob", 1)]),
                ]),
            []);
        return (graph, history);
    }

    private static InsightSnapshot Insight(Graph graph, HistoryReadResult history) =>
        new InsightBuilder(AnalysisConfig.Parse(AnalysisJson)).Build(graph, TestData.M(), history);

    [Fact]
    public void Debt_rules_report_candidates_unresolved_links_and_history_signals_with_evidence()
    {
        var (graph, history) = Fixture();
        var insight = Insight(graph, history);

        var result = TestData.Audit(insight);
        var debt = result.Findings.Where(f => f.RuleId.StartsWith("debt.", StringComparison.Ordinal)).ToList();

        var candidate = Assert.Single(debt, f => f.RuleId == RulesTexts.RuleUnreferencedId);
        Assert.Equal(RulesTexts.CategoryDebt, candidate.Category);
        Assert.Equal(RulesTexts.RuleDebtVersion, candidate.RuleVersion);
        Assert.Equal(FindingSeverity.Warning, candidate.Severity);
        Assert.Equal(Confidence.Unresolved, candidate.Confidence);
        Assert.NotEqual(Confidence.Exact, candidate.Confidence);
        Assert.Contains("Unreferenced candidate", candidate.Message);
        Assert.Equal("dead", Assert.Single(candidate.Evidence).FromNode);

        var unresolved = Assert.Single(debt, f => f.RuleId == RulesTexts.RuleUnresolvedLinkId);
        Assert.Equal(FindingSeverity.Warning, unresolved.Severity);
        Assert.Equal(Confidence.Unresolved, unresolved.Confidence);
        Assert.Equal(2, unresolved.Evidence.Count);

        var hotspots = debt.Where(f => f.RuleId == RulesTexts.RuleHotspotId).ToList();
        Assert.Equal(2, hotspots.Count);
        var hotspot = Assert.Single(hotspots, f => Assert.Single(f.Evidence).Path == "src/app/A.cs");
        Assert.Equal(FindingSeverity.Note, hotspot.Severity);
        Assert.Equal(Confidence.Heuristic, hotspot.Confidence);
        Assert.Contains("Hotspot #1", hotspot.Message);

        var ownership = Assert.Single(debt, f => f.RuleId == RulesTexts.RuleOwnershipId);
        Assert.Equal(FindingSeverity.Note, ownership.Severity);
        Assert.Equal(Confidence.Heuristic, ownership.Confidence);
        Assert.Equal("app", Assert.Single(ownership.Evidence).Module);

        using var json = JsonDocument.Parse(result.ToJson());
        var findings = json.RootElement.GetProperty("findings").EnumerateArray().ToList();
        var hotspotJson = findings.Single(f => f.GetProperty("ruleId").GetString() == RulesTexts.RuleHotspotId
            && f.GetProperty("evidence")[0].GetProperty("path").GetString() == "src/app/A.cs");
        Assert.Equal("src/app/A.cs",
            hotspotJson.GetProperty("evidence")[0].GetProperty("path").GetString());
        Assert.Equal("1.2.0", json.RootElement.GetProperty("rulePack").GetProperty("version").GetString());
    }

    [Fact]
    public void Debt_rules_can_be_disabled_and_balanced_ownership_is_not_flagged()
    {
        var (graph, history) = Fixture();
        var balancedHistory = new HistoryReadResult(
            new HistorySnapshot(
                "history/1", "digest-balanced", "history-config-hash", 2, false,
                [
                    new HistoryFile("src/app/A.cs", 2, 2, 0, 100, 200,
                        [new HistoryAuthor("Alice", 1), new HistoryAuthor("Bob", 1)]),
                ]),
            []);
        var insight = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson))
            .Build(graph, TestData.M(), balancedHistory);
        var result = TestData.Audit(insight,
            """{"disabledRules":["debt.unreferenced-candidate","debt.unresolved-link"]}""");

        Assert.DoesNotContain(result.Findings, f => f.RuleId == RulesTexts.RuleUnreferencedId);
        Assert.DoesNotContain(result.Findings, f => f.RuleId == RulesTexts.RuleUnresolvedLinkId);
        Assert.DoesNotContain(result.Findings, f => f.RuleId == RulesTexts.RuleOwnershipId);

        var disabled = TestData.Audit(Insight(graph, history),
            """{"disabledRules":["debt.unreferenced-candidate","debt.unresolved-link","debt.hotspot","debt.ownership-concentration"]}""");
        Assert.DoesNotContain(disabled.Findings, f => f.RuleId.StartsWith("debt.", StringComparison.Ordinal));
    }
}
