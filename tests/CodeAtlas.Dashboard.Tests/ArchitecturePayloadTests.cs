using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard.Tests;

public sealed class ArchitecturePayloadTests
{
    private const string Analysis = """
        {
          "schema": "analysis/1",
          "modules": [
            { "id": "ui", "name": "UI", "layer": "ui", "paths": ["src/ui"] },
            { "id": "api", "name": "API", "layer": "api", "paths": ["src/api"] },
            { "id": "core", "name": "Core", "layer": "core", "paths": ["src/core"] },
            { "id": "data", "name": "Data", "layer": "data", "paths": ["src/data"] },
            { "id": "docs", "name": "Docs", "layer": "docs", "paths": ["src/docs"] }
          ]
        }
        """;

    private const string Rules = """
        {
          "schema": "rules/1",
          "layerOrder": ["ui", "api", "core", "data"],
          "forbiddenDependencies": [
            { "from": "api", "to": "data", "reason": "API must use the domain layer" }
          ]
        }
        """;

    private sealed record Rendered(string Html, InsightSnapshot Insight, AuditResult Audit, JsonElement Payload)
    {
        public JsonElement Architecture => Payload.GetProperty("architecture");
    }

    [Fact]
    public void Architecture_payload_agrees_with_insight_counts_and_views()
    {
        var (graph, manifest) = SampleArchitectureGraph();
        var rendered = Render(graph, manifest, Analysis, Rules);
        var architecture = rendered.Architecture;

        Assert.Equal("architecture-view/1", architecture.GetProperty("schema").GetString());
        Assert.Equal(rendered.Insight.InsightId, architecture.GetProperty("insightId").GetString());
        Assert.Equal(rendered.Insight.SourceSnapshotId, architecture.GetProperty("sourceSnapshotId").GetString());
        Assert.Equal(rendered.Insight.AnalysisConfigHash, architecture.GetProperty("analysisConfigHash").GetString());
        Assert.Equal(rendered.Audit.RulesConfigHash, architecture.GetProperty("rulesConfigHash").GetString());
        Assert.Equal(rendered.Audit.RulePackId, architecture.GetProperty("rulePack").GetProperty("id").GetString());
        Assert.Equal(rendered.Audit.RulePackVersion, architecture.GetProperty("rulePack").GetProperty("version").GetString());

        var summary = architecture.GetProperty("summary");
        Assert.Equal(rendered.Insight.Metrics.ModuleCount, summary.GetProperty("moduleCount").GetInt32());
        Assert.Equal(rendered.Insight.Metrics.GraphNodeCount, summary.GetProperty("graphNodeCount").GetInt32());
        Assert.Equal(rendered.Insight.Metrics.GraphEdgeCount, summary.GetProperty("graphEdgeCount").GetInt32());
        Assert.Equal(rendered.Insight.Metrics.DependencyCount, summary.GetProperty("dependencyCount").GetInt32());
        Assert.Equal(rendered.Insight.Metrics.CrossModuleEdgeCount, summary.GetProperty("crossModuleEdgeCount").GetInt32());
        Assert.Equal(rendered.Insight.Metrics.CycleCount, summary.GetProperty("cycleCount").GetInt32());
        Assert.Equal(rendered.Audit.Findings.Count, summary.GetProperty("reportedFindingCount").GetInt32());
        Assert.Equal(rendered.Audit.Summary.SuppressedCount, summary.GetProperty("suppressedFindingCount").GetInt32());

        var moduleIds = Ids(architecture.GetProperty("modules"), "id");
        Assert.Equal(rendered.Insight.Modules.Select(m => m.Id), moduleIds);

        var dependencies = architecture.GetProperty("dependencies");
        Assert.Equal(rendered.Insight.Dependencies.Count, dependencies.GetArrayLength());
        var diagram = architecture.GetProperty("diagram");
        var diagramNodeIds = Ids(diagram.GetProperty("nodes"), "module");
        Assert.Equal(moduleIds, diagramNodeIds);
        Assert.Equal(dependencies.GetArrayLength(), diagram.GetProperty("edges").GetArrayLength());
        foreach (var edge in diagram.GetProperty("edges").EnumerateArray())
            Assert.Contains((edge.GetProperty("from").GetString()!, edge.GetProperty("to").GetString()!),
                dependencies.EnumerateArray().Select(d => (d.GetProperty("from").GetString()!, d.GetProperty("to").GetString()!)));

        var matrix = architecture.GetProperty("matrix");
        var columns = Ids(matrix.GetProperty("columns"));
        Assert.Equal(moduleIds, columns);
        var rows = matrix.GetProperty("rows");
        Assert.Equal(moduleIds, Ids(rows, "module"));
        var cellTotal = 0;
        foreach (var row in rows.EnumerateArray())
            foreach (var cell in row.GetProperty("cells").EnumerateArray())
            {
                Assert.Contains(cell.GetProperty("column").GetString()!, columns);
                cellTotal += cell.GetProperty("edgeCount").GetInt32();
            }
        Assert.Equal(rendered.Insight.Metrics.CrossModuleEdgeCount, cellTotal);

        var treemap = architecture.GetProperty("treemap");
        var treemapItems = treemap.GetProperty("items");
        Assert.Equal(moduleIds, Ids(treemapItems, "module"));
        foreach (var item in treemapItems.EnumerateArray())
        {
            Assert.True(item.GetProperty("x").GetDouble() >= 0 && item.GetProperty("x").GetDouble() + item.GetProperty("width").GetDouble() <= treemap.GetProperty("width").GetDouble() + 0.01);
            Assert.True(item.GetProperty("y").GetDouble() >= 0 && item.GetProperty("y").GetDouble() + item.GetProperty("height").GetDouble() <= treemap.GetProperty("height").GetDouble() + 0.01);
        }

        Assert.Equal(moduleIds.Count, treemapItems.GetArrayLength());
    }

    [Fact]
    public void Architecture_findings_link_modules_nodes_and_source_spans()
    {
        var (graph, manifest) = SampleArchitectureGraph();
        var rendered = Render(graph, manifest, Analysis, Rules);
        var architecture = rendered.Architecture;

        var findings = architecture.GetProperty("findings");
        Assert.Equal(rendered.Audit.Findings.Count, findings.GetArrayLength());
        foreach (var finding in findings.EnumerateArray())
        {
            Assert.False(string.IsNullOrWhiteSpace(finding.GetProperty("ruleId").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(finding.GetProperty("ruleVersion").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(finding.GetProperty("message").GetString()));
            Assert.NotEmpty(finding.GetProperty("evidence").EnumerateArray());
        }

        var forbidden = findings.EnumerateArray().Single(f => f.GetProperty("ruleId").GetString() == "arch.forbidden-dependency");
        Assert.Equal("error", forbidden.GetProperty("severity").GetString());
        var forbiddenModules = Ids(forbidden.GetProperty("modules"));
        Assert.Contains("api", forbiddenModules);
        Assert.Contains("data", forbiddenModules);
        var edgeEvidence = forbidden.GetProperty("evidence").EnumerateArray().First(e => e.GetProperty("kind").GetString() == "edge");
        Assert.Equal("n-api", edgeEvidence.GetProperty("from").GetString());
        Assert.Equal("n-data", edgeEvidence.GetProperty("to").GetString());
        var span = edgeEvidence.GetProperty("span");
        Assert.Equal("src/api/Handler.cs", span.GetProperty("file").GetString());
        Assert.Equal(25, span.GetProperty("startLine").GetInt32());
        Assert.Equal(1, span.GetProperty("startColumn").GetInt32());
        Assert.Equal(25, span.GetProperty("endLine").GetInt32());
        Assert.Equal(10, span.GetProperty("endColumn").GetInt32());

        var api = architecture.GetProperty("modules").EnumerateArray().Single(m => m.GetProperty("id").GetString() == "api");
        Assert.Contains(api.GetProperty("findingRefs").EnumerateArray(),
            f => f.GetProperty("ruleId").GetString() == "arch.forbidden-dependency");

        var nodeLinks = architecture.GetProperty("nodeFindingLinks");
        Assert.Contains(nodeLinks.EnumerateArray(), l =>
            l.GetProperty("node").GetString() == "n-api" &&
            l.GetProperty("ruleId").GetString() == "arch.forbidden-dependency");

        var nodes = rendered.Payload.GetProperty("nodes");
        Assert.Equal("api", nodes.EnumerateArray().Single(n => n.GetProperty("id").GetString() == "n-api").GetProperty("module").GetString());
        Assert.Equal("data", nodes.EnumerateArray().Single(n => n.GetProperty("id").GetString() == "n-data").GetProperty("module").GetString());
    }

    [Fact]
    public void Architecture_payload_has_deterministic_caps_for_a_large_fixture()
    {
        const int moduleCount = 205;
        const int configuredModuleCount = 200;
        var modules = Enumerable.Range(0, configuredModuleCount).Select(i => new
        {
            id = $"m{i:D3}", name = $"Module {i:D3}", layer = "app", paths = new[] { $"m{i:D3}" },
        }).ToArray();
        var analysis = JsonSerializer.Serialize(new { schema = "analysis/1", modules });
        var nodes = Enumerable.Range(0, moduleCount).Select(i =>
            new Node($"n{i:D3}", NodeKinds.Callable, $"F{i:D3}", new SourceSpan($"m{i:D3}/F.cs", 1, 1, 1, 5), "test", "1.0", new Dictionary<string, string>())).ToList();
        var edges = new List<Edge>();
        for (var from = 0; from < 24; from++)
            for (var to = 0; to < 24; to++)
                if (from != to)
                    edges.Add(new Edge($"n{from:D3}", $"n{to:D3}", EdgeKinds.Calls, new SourceSpan($"m{from:D3}/F.cs", 2, 1, 2, 9), "test", Confidence.Exact, new Dictionary<string, string>()));
        var graph = new Graph(nodes, edges, []);

        var rendered = Render(graph, GraphManifest(graph), analysis, """{"schema":"rules/1"}""");
        var architecture = rendered.Architecture;
        var modulesJson = architecture.GetProperty("modules");
        Assert.Equal(200, modulesJson.GetArrayLength());
        Assert.Equal(moduleCount, rendered.Insight.Modules.Count);
        Assert.Equal(moduleCount, rendered.Insight.Metrics.ModuleCount);

        var caps = architecture.GetProperty("caps");
        AssertCapped(caps.GetProperty("modules"), 200, moduleCount, 200);
        AssertCapped(caps.GetProperty("dependencies"), 500, 552, 500);
        AssertCapped(caps.GetProperty("findings"), 100, rendered.Audit.Findings.Count, 100);

        var dependencies = architecture.GetProperty("dependencies");
        Assert.Equal(500, dependencies.GetArrayLength());
        var diagram = architecture.GetProperty("diagram");
        Assert.Equal(200, diagram.GetProperty("nodes").GetArrayLength());
        Assert.Equal(500, diagram.GetProperty("edges").GetArrayLength());
        var matrix = architecture.GetProperty("matrix");
        Assert.Equal(200, matrix.GetProperty("columns").GetArrayLength());
        Assert.Equal(200, matrix.GetProperty("rows").GetArrayLength());
        Assert.Equal(200, architecture.GetProperty("treemap").GetProperty("items").GetArrayLength());
        var cellTotal = matrix.GetProperty("rows").EnumerateArray()
            .SelectMany(r => r.GetProperty("cells").EnumerateArray()).Sum(c => c.GetProperty("edgeCount").GetInt32());
        Assert.Equal(dependencies.EnumerateArray().Sum(d => d.GetProperty("edgeCount").GetInt32()), cellTotal);

        var first = architecture.ToString();
        var second = Render(graph, GraphManifest(graph), analysis, """{"schema":"rules/1"}""").Architecture.ToString();
        Assert.Equal(first, second);
    }

    [Fact]
    public void Architecture_payload_caps_cycles()
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        for (var i = 0; i < 51; i++)
        {
            var a = $"n{2 * i:D3}";
            var b = $"n{2 * i + 1:D3}";
            var fa = $"m{2 * i:D3}/F.cs";
            var fb = $"m{2 * i + 1:D3}/F.cs";
            nodes.Add(new Node(a, NodeKinds.Callable, a, new SourceSpan(fa, 1, 1, 1, 5), "test", "1.0", new Dictionary<string, string>()));
            nodes.Add(new Node(b, NodeKinds.Callable, b, new SourceSpan(fb, 1, 1, 1, 5), "test", "1.0", new Dictionary<string, string>()));
            edges.Add(new Edge(a, b, EdgeKinds.Calls, new SourceSpan(fa, 2, 1, 2, 5), "test", Confidence.Exact, new Dictionary<string, string>()));
            edges.Add(new Edge(b, a, EdgeKinds.Calls, new SourceSpan(fb, 2, 1, 2, 5), "test", Confidence.Exact, new Dictionary<string, string>()));
        }
        var graph = new Graph(nodes, edges, []);

        var rendered = Render(graph, GraphManifest(graph), """{"schema":"analysis/1","modules":[]}""", """{"schema":"rules/1"}""");
        var architecture = rendered.Architecture;

        Assert.Equal(51, rendered.Insight.Metrics.CycleCount);
        AssertCapped(architecture.GetProperty("caps").GetProperty("cycles"), 50, 51, 50);
        Assert.Equal(50, architecture.GetProperty("cycles").GetArrayLength());
    }

    [Fact]
    public void Architecture_payload_is_safe_for_an_empty_graph()
    {
        var graph = new Graph([], [], []);
        var rendered = Render(graph, GraphManifest(graph), """{"schema":"analysis/1","modules":[]}""", """{"schema":"rules/1"}""");
        var architecture = rendered.Architecture;

        Assert.Equal(0, architecture.GetProperty("summary").GetProperty("moduleCount").GetInt32());
        Assert.Equal(0, architecture.GetProperty("modules").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("dependencies").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("diagram").GetProperty("nodes").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("diagram").GetProperty("edges").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("matrix").GetProperty("columns").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("matrix").GetProperty("rows").GetArrayLength());
        Assert.Equal(0, architecture.GetProperty("treemap").GetProperty("items").GetArrayLength());
        Assert.False(architecture.GetProperty("caps").GetProperty("modules").GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public void Architecture_payload_escapes_repository_text_and_keeps_the_script_safe()
    {
        const string hostile = "</script><img src=x onerror=alert(1)>";
        var graph = new Graph(
        [
            new Node("n", NodeKinds.Callable, "Run", new SourceSpan("src/ui/Button.cs", 1, 1, 1, 3), "test", "1.0", new Dictionary<string, string>()),
        ], [], []);
        var analysis = JsonSerializer.Serialize(new
        {
            schema = "analysis/1",
            modules = new[] { new { id = "ui", name = hostile, layer = "ui", paths = new[] { "src/ui" } } },
        });
        var rendered = Render(graph, GraphManifest(graph), analysis, """{"schema":"rules/1"}""");

        Assert.DoesNotContain(hostile, rendered.Html);
        Assert.Equal(hostile, rendered.Architecture.GetProperty("modules")[0].GetProperty("name").GetString());
        Assert.Equal(hostile, rendered.Architecture.GetProperty("treemap").GetProperty("items")[0].GetProperty("label").GetString());
        Assert.Contains("\\u003C/script\\u003E", rendered.Html);
    }

    private static void AssertCapped(JsonElement cap, int limit, int total, int shown)
    {
        Assert.Equal(limit, cap.GetProperty("limit").GetInt32());
        Assert.Equal(total, cap.GetProperty("total").GetInt32());
        Assert.Equal(shown, cap.GetProperty("shown").GetInt32());
        Assert.True(cap.GetProperty("truncated").GetBoolean());
    }

    private static (Graph Graph, SnapshotManifest Manifest) SampleArchitectureGraph()
    {
        var nodes = new List<Node>
        {
            Node("n-ui", "Button", "src/ui/Button.cs", 10),
            Node("n-api", "Handle", "src/api/Handler.cs", 20),
            Node("n-core", "Logic", "src/core/Logic.cs", 30),
            Node("n-data", "Save", "src/data/Save.cs", 40),
            Node("n-docs", "Readme", "src/docs/Readme.cs", 50),
        };
        var edges = new List<Edge>
        {
            Edge("n-ui", "n-api", "src/ui/Button.cs", 15),
            Edge("n-ui", "n-core", "src/ui/Button.cs", 16),
            Edge("n-api", "n-data", "src/api/Handler.cs", 25),
            Edge("n-api", "n-core", "src/api/Handler.cs", 26),
            Edge("n-core", "n-api", "src/core/Logic.cs", 32),
        };
        var graph = new Graph(nodes, edges, []);
        return (graph, GraphManifest(graph));
    }

    private static Node Node(string id, string name, string file, int line) =>
        new(id, NodeKinds.Callable, name, new SourceSpan(file, line, 1, line, 10), "test", "1.0", new Dictionary<string, string>());

    private static Edge Edge(string from, string to, string file, int line) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan(file, line, 1, line, 10), "test", Confidence.Exact, new Dictionary<string, string>());

    private static SnapshotManifest GraphManifest(Graph graph) =>
        new(new SnapshotId(new string('a', 64)), "ucg/1",
            new SortedDictionary<string, string>(StringComparer.Ordinal) { ["test"] = "1.0" }, "config-hash", null, graph.Nodes.Count, graph.Edges.Count);

    private static Rendered Render(Graph graph, SnapshotManifest manifest, string analysisJson, string rulesJson)
    {
        var insight = new InsightBuilder(AnalysisConfig.Parse(analysisJson)).Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight, RulesConfig.Parse(rulesJson));
        var html = DashboardHtml.Render(graph, manifest, insight, audit);
        using var document = JsonDocument.Parse(PayloadElement(html));
        return new Rendered(html, insight, audit, document.RootElement.Clone());
    }

    private static string PayloadElement(string html)
    {
        var match = System.Text.RegularExpressions.Regex.Match(html,
            """<script type="application/json" id="snapshot-data">(.*?)</script>""",
            System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.True(match.Success, "snapshot-data element is missing");
        return match.Groups[1].Value;
    }

    private static List<string> Ids(JsonElement array, string property) =>
        array.EnumerateArray().Select(e => e.GetProperty(property).GetString()!).ToList();

    private static List<string> Ids(JsonElement array) =>
        array.EnumerateArray().Select(e => e.GetString()!).ToList();
}
