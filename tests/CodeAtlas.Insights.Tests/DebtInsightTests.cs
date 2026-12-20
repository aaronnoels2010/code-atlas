using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.History;

namespace CodeAtlas.Insights.Tests;

public sealed class DebtInsightTests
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

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges, IEnumerable<Diagnostic>? diagnostics = null)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), diagnostics?.ToList() ?? []));
        return builder.Build();
    }

    private static SnapshotManifest M(string id = "snap-debt") =>
        new(new SnapshotId(id), "ucg/1", new Dictionary<string, string> { ["test"] = "1.0" }, "cfg", null, 0, 0);

    private static InsightSnapshot Build(Graph graph, HistoryReadResult? history = null)
    {
        var builder = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson));
        return history is null
            ? builder.Build(graph, M())
            : builder.Build(graph, M(), history);
    }

    [Fact]
    public void Dead_candidate_is_heuristic_and_excludes_entry_points_tests_generated_exports_and_public_symbols()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs"),
                N("live", NodeKinds.Callable, "Live", "src/app/Api.cs"),
                N("dead", NodeKinds.Callable, "Unused", "src/app/Dead.cs"),
                N("test", NodeKinds.Callable, "TestOnly", "src/app/Dead.cs", (CoreFacets.Test, "true")),
                N("gen", NodeKinds.Callable, "GenOnly", "src/app/Dead.cs", (CoreFacets.Generated, "true")),
                N("exported", NodeKinds.Callable, "Exported", "src/app/Dead.cs", ("ts.exported", "true")),
                N("public", NodeKinds.Callable, "PublicApi", "src/app/Dead.cs", ("dotnet.accessibility", "public")),
            ],
            [E("endpoint:http", "live")]);

        var insight = Build(graph);
        var debt = insight.Debt;

        Assert.True(debt.TraversalComplete);
        Assert.False(debt.IncompleteFacts);
        Assert.Equal(1, debt.EntryPointCount);
        var candidate = Assert.Single(debt.UnreferencedCandidates);
        Assert.Equal("dead", candidate.NodeId);
        Assert.Equal("app", candidate.ModuleId);
        Assert.Equal(Confidence.Heuristic, candidate.Confidence);
        Assert.NotEqual(Confidence.Exact, candidate.Confidence);
        Assert.Equal(InsightTexts.UnreferencedReason, candidate.Reason);

        using var json = JsonDocument.Parse(insight.ToJson());
        var debtJson = json.RootElement.GetProperty("debt");
        Assert.True(debtJson.GetProperty("traversalComplete").GetBoolean());
        var candidates = debtJson.GetProperty("unreferencedCandidates");
        Assert.Equal(1, candidates.GetArrayLength());
        Assert.Equal("dead", candidates[0].GetProperty("node").GetString());
        Assert.Equal("heuristic", candidates[0].GetProperty("confidence").GetString());
    }

    [Fact]
    public void Unresolved_links_are_grouped_and_downgrade_unreferenced_candidates_to_unresolved()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs"),
                N("live", NodeKinds.Callable, "Live", "src/app/Api.cs"),
                N("ext", NodeKinds.External, "Missing", "src/app/Api.cs"),
                N("dead", NodeKinds.Callable, "Unused", "src/app/Dead.cs"),
            ],
            [
                E("endpoint:http", "live"),
                E("live", "ext", file: "src/app/Api.cs", confidence: Confidence.Unresolved, line: 1),
                E("live", "ext", file: "src/app/Api.cs", confidence: Confidence.Unresolved, line: 2),
            ]);

        var insight = Build(graph);
        var debt = insight.Debt;

        var link = Assert.Single(debt.UnresolvedLinks);
        Assert.Equal("app", link.ModuleId);
        Assert.Equal("ext", link.ToNode);
        Assert.Equal(EdgeKinds.Calls, link.EdgeKind);
        Assert.Equal(2, link.EdgeCount);
        Assert.Equal(2, link.Evidence.Count);
        Assert.True(debt.TraversalComplete);

        var candidate = Assert.Single(debt.UnreferencedCandidates);
        Assert.Equal("dead", candidate.NodeId);
        Assert.Equal(Confidence.Unresolved, candidate.Confidence);
        Assert.NotEqual(Confidence.Exact, candidate.Confidence);
        Assert.Equal(InsightTexts.UnreferencedUnresolvedReason, candidate.Reason);
    }

    [Fact]
    public void Truncated_reachability_is_diagnostic_and_never_reports_a_certain_dead_candidate()
    {
        var nodes = new List<Node> { N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs") };
        var edges = new List<Edge>();
        const int chainLength = FlowQueries.MaxVisited + 5;
        for (var i = 0; i < chainLength; i++)
            nodes.Add(N("n" + i, NodeKinds.Callable, "N" + i, "src/app/Chain.cs", ("dotnet.accessibility", "public")));
        edges.Add(E("endpoint:http", "n0"));
        for (var i = 1; i < chainLength; i++)
            edges.Add(E("n" + (i - 1), "n" + i));
        nodes.Add(N("dead", NodeKinds.Callable, "Unused", "src/app/Dead.cs"));

        var insight = Build(G(nodes, edges));
        var debt = insight.Debt;

        Assert.False(debt.TraversalComplete);
        Assert.Equal(FlowQueries.MaxVisited, debt.VisitedNodeCount);
        Assert.Contains(insight.Diagnostics, d => d.Code == InsightTexts.CodeReachabilityTruncated);
        var candidate = Assert.Single(debt.UnreferencedCandidates);
        Assert.Equal("dead", candidate.NodeId);
        Assert.Equal(Confidence.Unresolved, candidate.Confidence);
        Assert.NotEqual(Confidence.Exact, candidate.Confidence);
        using var json = JsonDocument.Parse(insight.ToJson());
        Assert.Contains(json.RootElement.GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("code").GetString() == InsightTexts.CodeReachabilityTruncated);
    }

    [Fact]
    public void Incomplete_graph_facts_downgrade_candidates_to_unresolved()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs"),
                N("dead", NodeKinds.Callable, "Unused", "src/app/Dead.cs"),
            ],
            [],
            [new Diagnostic("scan.truncated", "Scan hit its budget.", null, "test")]);

        var insight = Build(graph);

        Assert.True(insight.Debt.IncompleteFacts);
        var candidate = Assert.Single(insight.Debt.UnreferencedCandidates);
        Assert.Equal(Confidence.Unresolved, candidate.Confidence);
        Assert.NotEqual(Confidence.Exact, candidate.Confidence);
    }

    [Fact]
    public void History_ranks_hotspots_and_flags_ownership_concentration_deterministically()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs"),
                N("app1", NodeKinds.Callable, "App1", "src/app/A.cs"),
                N("app2", NodeKinds.Callable, "App2", "src/app/A.cs"),
                N("lib1", NodeKinds.Callable, "Lib1", "src/lib/B.cs"),
            ],
            [
                E("endpoint:http", "app1"),
                E("app1", "lib1"),
                E("app2", "lib1"),
            ]);
        var history = new HistoryReadResult(
            new HistorySnapshot(
                "history/1", "digest-debt", "history-config-hash", 6, false,
                [
                    new HistoryFile("src/app/A.cs", 4, 12, 3, 100, 400,
                        [new HistoryAuthor("Alice", 3), new HistoryAuthor("Bob", 1)]),
                    new HistoryFile("src/lib/B.cs", 2, 4, 1, 200, 300,
                        [new HistoryAuthor("Alice", 1), new HistoryAuthor("Bob", 1)]),
                ]),
            []);

        var first = Build(graph, history);
        var second = Build(graph, history);
        Assert.Equal(first.InsightId, second.InsightId);
        Assert.Equal(first.ToJson(), second.ToJson());

        var debt = first.Debt;
        Assert.Equal(2, debt.Hotspots.Count);
        Assert.Equal("src/app/A.cs", debt.Hotspots[0].Path);
        Assert.Equal("app", debt.Hotspots[0].ModuleId);
        Assert.Equal(1, debt.Hotspots[0].Rank);
        Assert.Equal(1, debt.Hotspots[0].FanIn);
        Assert.Equal(2, debt.Hotspots[0].FanOut);
        Assert.Equal(16, debt.Hotspots[0].Score);
        Assert.Equal("src/lib/B.cs", debt.Hotspots[1].Path);
        Assert.Equal(2, debt.Hotspots[1].Rank);
        Assert.Equal(2, debt.Hotspots[1].FanIn);
        Assert.Equal(6, debt.Hotspots[1].Score);
        Assert.True(debt.Hotspots[0].Score > debt.Hotspots[1].Score);

        Assert.Equal(2, debt.Ownership.Count);
        var app = debt.Ownership[0];
        Assert.Equal("app", app.ModuleId);
        Assert.Equal("Alice", app.TopAuthor);
        Assert.Equal(7500, app.TopAuthorShareBasisPoints);
        Assert.True(app.Concentrated);
        var lib = debt.Ownership[1];
        Assert.Equal("lib", lib.ModuleId);
        Assert.Equal(2, lib.AuthorCount);
        Assert.Equal(5000, lib.TopAuthorShareBasisPoints);
        Assert.False(lib.Concentrated);

        using var json = JsonDocument.Parse(first.ToJson());
        var houses = json.RootElement.GetProperty("debt").GetProperty("hotspots");
        Assert.Equal("src/app/A.cs", houses[0].GetProperty("path").GetString());
        Assert.Equal(16, houses[0].GetProperty("score").GetInt64());
        Assert.True(json.RootElement.GetProperty("debt").GetProperty("ownership")[0]
            .GetProperty("concentrated").GetBoolean());
    }

    [Fact]
    public void Without_history_there_are_no_hotspots_or_ownership_entries()
    {
        var graph = G(
            [
                N("endpoint:http", NodeKinds.Endpoint, "GET /", "src/app/Api.cs"),
                N("live", NodeKinds.Callable, "Live", "src/app/Api.cs"),
            ],
            [E("endpoint:http", "live")]);

        var insight = Build(graph);

        Assert.Empty(insight.Debt.Hotspots);
        Assert.Empty(insight.Debt.Ownership);
        Assert.Empty(insight.Debt.UnreferencedCandidates);
    }
}
