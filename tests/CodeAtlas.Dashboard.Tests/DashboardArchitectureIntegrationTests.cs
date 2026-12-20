using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard.Tests;

public sealed class DashboardArchitectureIntegrationTests
{
    private const string AnalysisJson = """
        {"schema":"analysis/1","modules":[
          {"id":"ui","name":"UI","layer":"ui","paths":["src/ui"]},
          {"id":"api","name":"API","layer":"api","paths":["src/api"]},
          {"id":"data","name":"Data","layer":"data","paths":["src/data"]}
        ]}
        """;

    private const string RulesJson = """
        {"schema":"rules/1","layerOrder":["ui","api","data"],
         "forbiddenDependencies":[{"from":"api","to":"data","reason":"API must not call data directly."}]}
        """;

    [Fact]
    public async Task Architecture_view_renders_all_three_subviews_and_finding_details_in_a_browser_like_harness()
    {
        var (graph, manifest) = BuildGraph();
        var insight = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson)).Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight, RulesConfig.Parse(RulesJson));
        var html = DashboardHtml.Render(graph, manifest, insight, audit);

        var temp = Path.Combine(Path.GetTempPath(), "codeatlas-dashboard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var htmlPath = Path.Combine(temp, "dashboard.html");
            File.WriteAllText(htmlPath, html, new UTF8Encoding(false));

            var scriptPath = Path.Combine(AppContext.BaseDirectory, "dashboard_architecture.test.mjs");
            Assert.True(File.Exists(scriptPath), "Test script was not copied to the test output directory: " + scriptPath);

            var start = new ProcessStartInfo("node")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            start.ArgumentList.Add(scriptPath);
            start.ArgumentList.Add(htmlPath);

            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start node.");
            var stdout = await process.StandardOutput.ReadToEndAsync();
            var stderr = await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();

            Assert.True(process.ExitCode == 0, $"node exited {process.ExitCode}\nstdout:\n{stdout}\nstderr:\n{stderr}");
            Assert.Contains("ok dashboard architecture views", stdout, StringComparison.Ordinal);
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private static (Graph Graph, SnapshotManifest Manifest) BuildGraph()
    {
        var empty = new Dictionary<string, string>(StringComparer.Ordinal);
        var ui = Node("n-ui", "src/ui/Button.cs", 10, empty);
        var api = Node("n-api", "src/api/Handler.cs", 20, empty);
        var data = Node("n-data", "src/data/Save.cs", 30, empty);
        var nodes = new[] { ui, api, data };
        var edges = new[]
        {
            Edge("n-ui", "n-api", "src/ui/Button.cs", 15, empty),
            Edge("n-api", "n-data", "src/api/Handler.cs", 25, empty),
        };

        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes, edges, []));
        var graph = builder.Build();
        var analyzers = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["test"] = "1.0" };
        var manifest = new SnapshotManifest(new SnapshotId(new string('b', 64)), "ucg/1", analyzers, "cfg-test", null,
            graph.Nodes.Count, graph.Edges.Count);
        return (graph, manifest);
    }

    private static Node Node(string id, string file, int line, IReadOnlyDictionary<string, string> facets) =>
        new(id, NodeKinds.Callable, id, new SourceSpan(file, line, 1, line, 10), "test", "1.0", facets);

    private static Edge Edge(string from, string to, string file, int line, IReadOnlyDictionary<string, string> facets) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan(file, line, 1, line, 10), "test", Confidence.Exact, facets);
}
