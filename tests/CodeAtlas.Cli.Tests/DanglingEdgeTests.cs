using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class DanglingEdgeRepairTests
{
    private sealed class FragmentAnalyzer(GraphFragment fragment) : IAnalyzer
    {
        public string Id => "dangling";
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => fragment;
    }

    private static Node Good() => new("dangling::a", NodeKinds.Namespace, "a", null, "dangling", "1", new Dictionary<string, string>());

    private static Edge Dangling(int i) =>
        new("dangling::a", $"dangling::missing{i}", EdgeKinds.Calls, null, "dangling", Confidence.Exact, new Dictionary<string, string>());

    private static async Task<(int Code, string Out, string Err, string Dir)> Scan(GraphFragment fragment)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", CliHarness.FixtureRoot, "--out", dir], new StringReader(""), o, e,
            new ScanPipeline([new FragmentAnalyzer(fragment)], []), CancellationToken.None);
        return (code, o.ToString(), e.ToString(), dir);
    }

    [Fact]
    public async Task A_dangling_edge_is_dropped_with_one_diagnostic_and_the_snapshot_is_valid()
    {
        var r = await Scan(new([Good()], [Dangling(1)], []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.DoesNotContain(graph.Edges, e => e.To == "dangling::missing1");
        var d = Assert.Single(graph.Diagnostics, d => d.Code == "scan.dangling-edge-dropped");
        Assert.Equal("codeatlas-cli", d.Extractor);
        Assert.Null(d.Span);
        Assert.Contains("dangling::a", d.Message);
        Assert.Contains("dangling::missing1", d.Message);
        Assert.Empty(SchemaValidator.Validate(graph));
        Assert.Contains($"{graph.Diagnostics.Count} diagnostics", r.Err);
    }

    [Fact]
    public async Task More_than_100_dangling_edges_give_100_diagnostics_and_one_more_diagnostic()
    {
        var r = await Scan(new([Good()], Enumerable.Range(0, 150).Select(Dangling).ToList(), []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.Equal(100, graph.Diagnostics.Count(d => d.Code == "scan.dangling-edge-dropped"));
        var more = Assert.Single(graph.Diagnostics, d => d.Code == "scan.dangling-edge-dropped-more");
        Assert.Contains("50", more.Message);
        Assert.Equal("codeatlas-cli", more.Extractor);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    // Changed by contract (fix round 2): another issue no longer aborts; it is dropped and reported next to the dangling edge.
    [Fact]
    public async Task A_dangling_edge_with_another_issue_gives_both_diagnostics_and_a_valid_snapshot()
    {
        var bad = new Node("bad::x", "bogus", "x", null, "dangling", "1", new Dictionary<string, string>());
        var r = await Scan(new([Good(), bad], [Dangling(1)], []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.dangling-edge-dropped");
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.element-dropped");
        Assert.DoesNotContain(graph.Nodes, n => n.Id == "bad::x");
        Assert.Empty(SchemaValidator.Validate(graph));
    }
}

public class CliNitTests
{
    [Theory]
    [InlineData("diff", "a", "-x", "b")]
    [InlineData("diff", "-x", "a", "b")]
    [InlineData("diff", "a", "b", "-x")]
    [InlineData("search", "foo", "--snapshot", "d", "-x")]
    [InlineData("search", "-x", "--snapshot", "d")]
    public async Task A_single_dash_token_is_an_unknown_option_and_is_named(params string[] args)
    {
        var r = await CliHarness.Run(args);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("'-x'", r.Err);
    }

    [Fact]
    public async Task A_lone_dash_is_still_a_positional()
    {
        var r = await CliHarness.Run("diff", "-", "-");
        Assert.NotEqual(2, r.Code);
    }

    [Theory]
    [InlineData("diff")]
    [InlineData("search")]
    [InlineData("callers")]
    [InlineData("callees")]
    public async Task An_unreadable_snapshot_message_has_one_prefix(string command)
    {
        var missing = Path.Combine(CliHarness.TempDir(), "nope");
        var args = command == "diff" ? new[] { "diff", missing, missing } : [command, "x", "--snapshot", missing];
        var r = await CliHarness.Run(args);
        Assert.Equal(1, r.Code);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(r.Err, "Cannot read snapshot"));
        Assert.Contains($"Cannot read snapshot '{missing}'", r.Err);
    }
}
