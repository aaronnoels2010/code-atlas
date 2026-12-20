using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Insights.Tests;

public sealed class ChangeImpactTests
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

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges, IEnumerable<Diagnostic>? diagnostics = null)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), diagnostics?.ToList() ?? []));
        return builder.Build();
    }

    private static SnapshotManifest M(string id) =>
        new(new SnapshotId(id), "ucg/1", new Dictionary<string, string> { ["test"] = "1.0" }, "cfg", null, 0, 0);

    private static (Graph Base, Graph Head) BuildFixture(bool unresolved = true, bool incomplete = false)
    {
        static Node[] Nodes(string coreName) =>
        [
            N("endpoint", NodeKinds.Endpoint, "GET /run", "src/api/Routes.cs"),
            N("handler", NodeKinds.Callable, "Handle", "src/api/Routes.cs"),
            N("service", NodeKinds.Callable, "Service", "src/core/Service.cs"),
            N("core", NodeKinds.Callable, coreName, "src/core/Work.cs"),
            N("test", NodeKinds.Callable, "WorkTests", "tests/WorkTests.cs", (CoreFacets.Test, "true")),
            N("maybe", NodeKinds.Callable, "Maybe", "src/other/Maybe.cs"),
        ];
        List<Edge> Edges()
        {
            var edges = new List<Edge>
            {
                E("handler", "endpoint", EdgeKinds.Exposes, "src/api/Routes.cs", line: 2),
                E("service", "core", EdgeKinds.Calls, "src/core/Service.cs", line: 5),
                E("handler", "service", EdgeKinds.Calls, "src/api/Routes.cs", line: 7),
                E("test", "core", EdgeKinds.Calls, "tests/WorkTests.cs", line: 9),
            };
            if (unresolved) edges.Add(E("maybe", "core", EdgeKinds.Calls, "src/other/Maybe.cs", Confidence.Unresolved, line: 3));
            return edges;
        }
        var baseGraph = G(Nodes("Work"), Edges());
        var headGraph = G(Nodes("Work2"), Edges(), incomplete ? [new Diagnostic("scan.truncated", "Scan hit budget.", null, "test")] : null);
        return (baseGraph, headGraph);
    }

    private static ChangeImpactReport Analyze((Graph Base, Graph Head) fixture, ChangeImpactOptions? options = null)
    {
        var analysis = AnalysisConfig.Parse(AnalysisJson);
        var baseManifest = M("snap-base");
        var headManifest = M("snap-head");
        var baseInsight = new InsightBuilder(analysis).Build(fixture.Base, baseManifest);
        var headInsight = new InsightBuilder(analysis).Build(fixture.Head, headManifest);
        return ChangeImpactAnalyzer.Analyze(fixture.Base, baseManifest, fixture.Head, headManifest, headInsight, baseInsight, options);
    }

    [Fact]
    public void Known_change_yields_affected_endpoint_and_test_grouped_by_file_and_module()
    {
        var report = Analyze(BuildFixture());

        Assert.Equal("change-impact/1", report.Schema);
        Assert.Equal("snap-base", report.BaseSnapshotId);
        Assert.Equal("snap-head", report.HeadSnapshotId);
        Assert.Equal("single-repository", report.Scope);
        Assert.Equal(Confidence.Unresolved, report.Confidence);
        Assert.False(report.Truncated);

        var changed = Assert.Single(report.ChangedSymbols);
        Assert.Equal("core", changed.Id);
        Assert.Equal("changed", changed.Change);
        Assert.Equal(["name"], changed.Fields);
        Assert.Equal("core", changed.ModuleId);

        Assert.Equal(5, report.AffectedSymbols.Count);
        var affected = report.AffectedSymbols.ToDictionary(a => a.Id);
        Assert.Equal(1, affected["service"].Depth);
        Assert.Equal(1, affected["test"].Depth);
        Assert.Equal(1, affected["maybe"].Depth);
        Assert.Equal(2, affected["handler"].Depth);
        Assert.Equal(3, affected["endpoint"].Depth);
        Assert.Equal(Confidence.Unresolved, affected["maybe"].Confidence);
        Assert.Equal(Confidence.Exact, affected["endpoint"].Confidence);
        Assert.Equal("core", affected["maybe"].RootChangeId);
        Assert.Equal(EdgeKinds.Exposes, affected["endpoint"].ViaEdgeKind);
        Assert.Equal("handler", affected["endpoint"].ViaNodeId);

        Assert.Contains(report.Groups.Files, g => g.Key == "src/core/Service.cs" && g.ModuleId == "core");
        Assert.Contains(report.Groups.Files, g => g.Key == "src/api/Routes.cs" && g.Items.Count == 2);
        Assert.Contains(report.Groups.Files, g => g.Key == "tests/WorkTests.cs");
        Assert.Contains(report.Groups.Modules, g => g.Key == "tests");
        var endpoint = Assert.Single(report.Groups.Endpoints);
        Assert.Equal("endpoint", endpoint.Key);
        var test = Assert.Single(report.Groups.Tests);
        Assert.Equal("test", test.Key);
        Assert.Empty(report.Groups.Jobs);

        var gap = Assert.Single(report.UnresolvedGaps);
        Assert.Equal("maybe", gap.From);
        Assert.Equal("core", gap.To);
        Assert.Equal(EdgeKinds.Calls, gap.Kind);
        Assert.Equal(Confidence.Unresolved, gap.Confidence);

        Assert.Equal(1, report.Summary.ChangedSymbolCount);
        Assert.Equal(5, report.Summary.AffectedSymbolCount);
        Assert.Equal(4, report.Summary.AffectedFileCount);
        Assert.Equal(1, report.Summary.AffectedEndpointCount);
        Assert.Equal(1, report.Summary.AffectedTestCount);
        Assert.Equal(1, report.Summary.UnresolvedGapCount);

        using var doc = JsonDocument.Parse(ChangeImpactJson.Render(report));
        var root = doc.RootElement;
        Assert.Equal("change-impact/1", root.GetProperty("schema").GetString());
        Assert.Equal("unresolved", root.GetProperty("confidence").GetString());
        Assert.False(root.GetProperty("flags").GetProperty("truncated").GetBoolean());
        Assert.Equal("maybe", root.GetProperty("unresolvedGaps")[0].GetProperty("from").GetString());
        Assert.Equal("endpoint", root.GetProperty("groups").GetProperty("endpoints")[0].GetProperty("key").GetString());
        Assert.Equal("test", root.GetProperty("groups").GetProperty("tests")[0].GetProperty("key").GetString());
    }

    [Fact]
    public void Clean_fixture_is_exact_and_deterministic()
    {
        var fixture = BuildFixture(unresolved: false);
        var first = Analyze(fixture);
        var second = Analyze(fixture);

        Assert.Equal(Confidence.Exact, first.Confidence);
        Assert.False(first.Truncated);
        Assert.False(first.IncompleteFacts);
        Assert.Empty(first.UnresolvedGaps);
        Assert.Equal(ChangeImpactJson.Render(first), ChangeImpactJson.Render(second));
        Assert.Contains(first.Groups.Endpoints, g => g.Key == "endpoint");
        Assert.Contains(first.Groups.Tests, g => g.Key == "test");
        Assert.All(first.AffectedSymbols, a => Assert.Equal(Confidence.Exact, a.Confidence));
    }

    [Fact]
    public void Depth_limit_is_flagged_and_never_claims_complete_impact()
    {
        var report = Analyze(BuildFixture(unresolved: false), new ChangeImpactOptions(MaxDepth: 2));

        Assert.True(report.Flags.ReachedDepthLimit);
        Assert.True(report.Truncated);
        Assert.Equal(Confidence.Unresolved, report.Confidence);
        Assert.DoesNotContain(report.AffectedSymbols, a => a.Id == "endpoint");
        Assert.Contains(report.AffectedSymbols, a => a.Id == "handler");
        using var doc = JsonDocument.Parse(ChangeImpactJson.Render(report));
        Assert.True(doc.RootElement.GetProperty("flags").GetProperty("reachedDepthLimit").GetBoolean());
        Assert.Equal(2, doc.RootElement.GetProperty("options").GetProperty("maxDepth").GetInt32());
    }

    [Fact]
    public void Node_cap_truncates_deterministically()
    {
        var report = Analyze(BuildFixture(unresolved: false), new ChangeImpactOptions(MaxNodes: 1));
        var again = Analyze(BuildFixture(unresolved: false), new ChangeImpactOptions(MaxNodes: 1));

        Assert.True(report.Flags.TruncatedByNodeCap);
        Assert.True(report.Truncated);
        Assert.Single(report.AffectedSymbols);
        Assert.Equal("service", report.AffectedSymbols[0].Id);
        Assert.Equal(ChangeImpactJson.Render(report), ChangeImpactJson.Render(again));
    }

    [Fact]
    public void Incomplete_graph_facts_downgrade_confidence()
    {
        var report = Analyze(BuildFixture(unresolved: false, incomplete: true));

        Assert.True(report.IncompleteFacts);
        Assert.True(report.Flags.IncompleteFacts);
        Assert.Equal(Confidence.Unresolved, report.Confidence);
        Assert.Equal(Confidence.Exact, report.AffectedSymbols.First(a => a.Id == "service").Confidence);
    }

    [Fact]
    public void Removed_symbol_uses_base_edges_to_find_remaining_callers()
    {
        var oldNode = N("old", NodeKinds.Callable, "Old", "src/core/Old.cs");
        var caller = N("caller", NodeKinds.Callable, "Caller", "src/api/Caller.cs");
        var baseGraph = G([oldNode, caller], [E("caller", "old", EdgeKinds.Calls, "src/api/Caller.cs")]);
        var headGraph = G([caller], []);
        var report = ChangeImpactAnalyzer.Analyze(baseGraph, M("base"), headGraph, M("head"));

        var changed = Assert.Single(report.ChangedSymbols);
        Assert.Equal("removed", changed.Change);
        Assert.Equal("old", changed.Id);
        var affected = Assert.Single(report.AffectedSymbols);
        Assert.Equal("caller", affected.Id);
        Assert.Equal(1, affected.Depth);
        Assert.Equal("old", affected.RootChangeId);
        Assert.Equal(Confidence.Exact, report.Confidence);
    }
}
