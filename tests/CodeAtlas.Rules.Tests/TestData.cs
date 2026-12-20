using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Insights;

namespace CodeAtlas.Rules.Tests;

internal static class TestData
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    public static Node N(string id, string file, int line = 1)
    {
        var span = new SourceSpan(file, line, 1, line, 2);
        // Existing architecture-rule fixtures model public entry points so debt rules stay focused in DebtRuleTests.
        var facets = new Dictionary<string, string> { ["dotnet.accessibility"] = "public" };
        return new Node(id, NodeKinds.Callable, id, span, "test", "1.0", facets);
    }

    public static Edge E(string from, string to, string kind = EdgeKinds.Calls, string? file = null, int line = 1,
        Confidence confidence = Confidence.Exact)
    {
        var span = file is null ? null : new SourceSpan(file, line, 1, line, 2);
        return new Edge(from, to, kind, span, "test", confidence, NoFacets);
    }

    public static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), []));
        return builder.Build();
    }

    public static SnapshotManifest M(string id = "snap-1") =>
        new(new SnapshotId(id), "ucg/1", new Dictionary<string, string> { ["test"] = "1.0" }, "cfg", null, 0, 0);

    public static InsightSnapshot Insight(Graph graph, string? analysisJson = null, string manifestId = "snap-1") =>
        new InsightBuilder(analysisJson is null ? null : AnalysisConfig.Parse(analysisJson)).Build(graph, M(manifestId));

    public static AuditResult Audit(InsightSnapshot insight, string? rulesJson = null, string? baselineJson = null) =>
        new RuleEngine().Analyze(insight,
            rulesJson is null ? null : RulesConfig.Parse(rulesJson),
            baselineJson is null ? null : Baseline.Parse(baselineJson));

    public static string AnalysisConfigJson(params (string Id, string Layer, string Path)[] modules)
    {
        var items = modules.Select(m => $$"""{"id":"{{m.Id}}","layer":"{{m.Layer}}","paths":["{{m.Path}}"]}""");
        return $$"""{"schema":"analysis/1","modules":[{{string.Join(",", items)}}]}""";
    }

    public static JsonDocument Json(string text) => JsonDocument.Parse(text);
}
