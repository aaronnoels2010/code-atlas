using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>F1 of run 20261208-phase2-ucg-core: a node Id made by a linker and by an analyzer with different content must not abort the scan.</summary>
public class LinkerConflictTests
{
    private const string ConflictId = "ext::http GET /api/x";

    [Fact]
    public async Task An_aspx_Inherits_naming_an_http_route_and_a_js_fetch_to_the_same_route_scan_with_one_conflict_diagnostic()
    {
        var repo = CliHarness.CopyOf(Path.Combine(CliHarness.FixtureRoot, "WebFormsApp"), "repo");
        var aspx = Path.Combine(repo, "Default.aspx");
        File.WriteAllText(aspx, File.ReadAllText(aspx).Replace("Inherits=\"WebFormsApp._Default\"", "Inherits=\"http GET /api/x\""));
        File.WriteAllText(Path.Combine(repo, "app.js"), "fetch('/api/x');\n");

        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", repo, "--out", dir);

        Assert.True(r.Code == 0, r.Err);
        var (graph, _) = SnapshotReader.Read(dir);
        var d = Assert.Single(graph.Diagnostics, d => d.Code == "scan.node-conflict");
        Assert.Contains(ConflictId, d.Message);
        Assert.Single(graph.Nodes, n => n.Id == ConflictId);
        Assert.Contains("Repaired 1 element(s)", r.Err);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    private sealed class ConflictLinker(Node node) : ILinker
    {
        public string Id => "conflict";
        public string Version => "1";
        public GraphFragment Link(Graph graph, CancellationToken cancellationToken = default) => new([node], [], []);
    }

    private sealed class NodeAnalyzer(Node node) : IAnalyzer
    {
        public string Id => "nodes";
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => new([node], [], []);
    }

    private static Node N(string name) => new("t::x", NodeKinds.Namespace, name, null, "t", "1", new Dictionary<string, string>());

    [Fact]
    public async Task A_linker_node_that_conflicts_with_an_analyzer_node_keeps_the_analyzer_node_and_exits_0()
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", CliHarness.FixtureRoot, "--out", dir], new StringReader(""), o, e,
            new ScanPipeline([new NodeAnalyzer(N("analyzer"))], [new ConflictLinker(N("linker"))]), CancellationToken.None);

        Assert.True(code == 0, e.ToString());
        var (graph, _) = SnapshotReader.Read(dir);
        Assert.Equal("analyzer", graph.Nodes.Single(n => n.Id == "t::x").Name);
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.node-conflict");
    }

    [Fact]
    public async Task The_same_Id_conflicting_in_the_analyzers_and_in_the_linker_is_reported_once()
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", CliHarness.FixtureRoot, "--out", dir], new StringReader(""), o, e,
            new ScanPipeline([new NodeAnalyzer(N("a")), new NodeAnalyzer(N("b"))], [new ConflictLinker(N("c"))]), CancellationToken.None);

        Assert.True(code == 0, e.ToString());
        var (graph, _) = SnapshotReader.Read(dir);
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.node-conflict");
        Assert.Contains("Repaired 1 element(s)", e.ToString());
    }
}
