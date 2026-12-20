using System.Text.Json;
using System.Text.RegularExpressions;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard.Tests;

public sealed class BlastRadiusTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string name, string file) =>
        new(id, NodeKinds.Callable, name, new SourceSpan(file, 1, 1, 2, 2), "test", "1", NoFacets);

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(nodes.ToList(), edges.ToList(), []));
        return b.Build();
    }

    private static SnapshotManifest M(string id) =>
        new(new SnapshotId(id), "ucg/1", new Dictionary<string, string> { ["test"] = "1" }, "cfg", null, 0, 0);

    private static JsonElement Payload(string html)
    {
        var match = Regex.Match(html, "<script type=\"application/json\" id=\"snapshot-data\">([\\s\\S]*?)</script>");
        Assert.True(match.Success);
        return JsonDocument.Parse(match.Groups[1].Value).RootElement.Clone();
    }

    private static (Graph Base, Graph Head, SnapshotManifest BaseManifest, SnapshotManifest HeadManifest) Fixture(int callers)
    {
        var baseNodes = new List<Node> { N("core", "Work", "src/core/Work.cs") };
        var headNodes = new List<Node> { N("core", "Work2", "src/core/Work.cs") };
        var baseEdges = new List<Edge>();
        var headEdges = new List<Edge>();
        for (var i = 0; i < callers; i++)
        {
            var id = $"c{i:D3}";
            var node = N(id, "Caller" + i, "src/callers/Caller.cs");
            baseNodes.Add(node);
            headNodes.Add(node);
            var edge = new Edge(id, "core", EdgeKinds.Calls, new SourceSpan("src/callers/Caller.cs", 3, 1, 3, 2), "test", Confidence.Exact, NoFacets);
            baseEdges.Add(edge);
            headEdges.Add(edge);
        }
        return (G(baseNodes, baseEdges), G(headNodes, headEdges), M("base"), M("head"));
    }

    [Fact]
    public void Blast_radius_payload_matches_shared_report_and_caps_lists()
    {
        var (baseGraph, headGraph, baseManifest, headManifest) = Fixture(120);
        var report = ChangeImpactAnalyzer.Analyze(baseGraph, baseManifest, headGraph, headManifest,
            options: new ChangeImpactOptions(MaxNodes: 150));
        Assert.Equal(120, report.AffectedSymbols.Count);

        var insight = new InsightBuilder().Build(headGraph, headManifest);
        var audit = new RuleEngine().Analyze(insight);
        var html1 = DashboardHtml.Render(headGraph, headManifest, insight, audit, report);
        var html2 = DashboardHtml.Render(headGraph, headManifest, insight, audit, report);
        Assert.Equal(html1, html2);

        var blast = Payload(html1).GetProperty("architecture").GetProperty("blastRadius");
        Assert.True(blast.GetProperty("available").GetBoolean());
        Assert.Equal(report.BaseSnapshotId, blast.GetProperty("baseSnapshotId").GetString());
        Assert.Equal(report.HeadSnapshotId, blast.GetProperty("headSnapshotId").GetString());
        Assert.Equal("single-repository", blast.GetProperty("scope").GetString());
        Assert.Equal(report.Confidence.ToString().ToLowerInvariant(), blast.GetProperty("confidence").GetString());
        Assert.Equal(100, blast.GetProperty("affectedSymbols").GetArrayLength());
        Assert.Equal(120, blast.GetProperty("caps").GetProperty("affectedSymbols").GetProperty("total").GetInt32());
        Assert.True(blast.GetProperty("caps").GetProperty("affectedSymbols").GetProperty("truncated").GetBoolean());
        Assert.True(blast.GetProperty("caps").GetProperty("truncated").GetBoolean());
        Assert.Equal("src/callers/Caller.cs", blast.GetProperty("groups").GetProperty("files")[0].GetProperty("key").GetString());
    }

    [Fact]
    public void Without_a_report_blast_radius_is_unavailable()
    {
        var (_, headGraph, _, headManifest) = Fixture(1);
        var insight = new InsightBuilder().Build(headGraph, headManifest);
        var audit = new RuleEngine().Analyze(insight);
        var blast = Payload(DashboardHtml.Render(headGraph, headManifest, insight, audit))
            .GetProperty("architecture").GetProperty("blastRadius");
        Assert.False(blast.GetProperty("available").GetBoolean());
    }
}
