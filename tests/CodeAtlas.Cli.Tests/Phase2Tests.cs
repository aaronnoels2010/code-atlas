using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class ScanUcg1Tests
{
    [Fact]
    public async Task Scan_of_csharp_mixed_is_valid_ucg1_and_lists_the_linker()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var (graph, manifest) = SnapshotReader.Read(dir);
        Assert.Equal("ucg/1", manifest.Schema);
        Assert.Equal("0.1.0", manifest.AnalyzerVersions["link.http-routes"]);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task Scan_of_web_js_gives_endpoints_callsites_and_consumes_edges_from_the_readme()
    {
        var (_, dir) = await CliHarness.ScanFixture(CliHarness.WebJsRoot);
        var (graph, manifest) = SnapshotReader.Read(dir);
        Assert.Equal("ucg/1", manifest.Schema);
        Assert.Equal("0.1.0", manifest.AnalyzerVersions["link.http-routes"]);
        Assert.Empty(SchemaValidator.Validate(graph));

        Assert.Equal(6, graph.Nodes.Count(n => n.Kind == NodeKinds.Endpoint));
        Assert.Equal(7, graph.Nodes.Count(n => n.Kind == NodeKinds.CallSite));
        var consumes = graph.Edges.Where(e => e.Kind == EdgeKinds.Consumes).ToList();
        Assert.Equal(9, consumes.Count);
        Assert.Equal(2, graph.Diagnostics.Count(d => d.Code == "link.http-dynamic"));
        Assert.Equal(1, graph.Diagnostics.Count(d => d.Code == "link.http-no-endpoint"));

        string Row(string callsite) => string.Join(";", consumes.Where(e => e.From == callsite)
            .Select(e => $"{e.To}={e.Confidence}").Order(StringComparer.Ordinal));
        Assert.Equal("endpoint::GET /api/orders=Exact", Row("callsite::web/app.js#6:9"));
        Assert.Equal("endpoint::GET /api/orders/new=Heuristic;endpoint::GET /api/orders/{}=Heuristic", Row("callsite::web/app.js#7:9"));
        Assert.Equal("endpoint::POST /api/orders=Exact", Row("callsite::web/app.js#8:9"));
        Assert.Equal("ext::http <dynamic>=Unresolved", Row("callsite::web/app.js#9:9"));
        Assert.Equal("ext::http GET /api/missing=Unresolved", Row("callsite::web/app.js#10:9"));
        Assert.Equal("endpoint::GET /api/orders/new=Heuristic;endpoint::GET /api/orders/{}=Heuristic", Row("callsite::web/app.js#11:9"));
        Assert.Equal("ext::http <dynamic>=Unresolved", Row("callsite::web/app.js#12:9"));
    }

    [Theory]
    [InlineData("csharp-mixed")]
    [InlineData("web-js")]
    public async Task Scanning_a_copy_in_another_directory_or_the_same_directory_twice_gives_the_same_id(string fixture)
    {
        var root = fixture == "web-js" ? CliHarness.WebJsRoot : CliHarness.FixtureRoot;
        var a = await CliHarness.ScanFixture(root);
        var again = await CliHarness.ScanFixture(root);
        var copy = await CliHarness.ScanFixture(CliHarness.CopyOf(root, Path.Combine("elsewhere", "copy-of-" + fixture)));
        Assert.Equal(a.Id, again.Id);
        Assert.Equal(a.Id, copy.Id);
    }

    private sealed class InvalidFragmentAnalyzer : IAnalyzer
    {
        public string Id => "bad";
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) =>
            new([new Node("bad::x", "bogus", "x", null, "bad", "1", new Dictionary<string, string>())], [], []);
    }

    // Changed by contract (fix round 2): UCG003 no longer aborts; the node is dropped with a scan.element-dropped diagnostic.
    [Fact]
    public async Task Invalid_merged_graph_gives_exit_0_an_element_dropped_diagnostic_and_a_valid_snapshot()
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var outDir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", CliHarness.FixtureRoot, "--out", outDir], new StringReader(""), o, e,
            new ScanPipeline([new InvalidFragmentAnalyzer()], []), CancellationToken.None);
        Assert.Equal(0, code);
        var (graph, _) = SnapshotReader.Read(outDir);
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.element-dropped" && d.Message.Contains("UCG003"));
        Assert.DoesNotContain(graph.Nodes, n => n.Id == "bad::x");
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task Search_rejects_a_ucg0_snapshot_naming_both_versions()
    {
        var dir = Path.Combine(CliHarness.TempDir(), "old");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "graph.jsonl"), "");
        File.WriteAllText(Path.Combine(dir, "manifest.json"),
            """{"snapshotId":"00","schema":"ucg/0","analyzerVersions":{},"configHash":"00","commit":null,"nodeCount":0,"edgeCount":0,"diagnosticCount":0}""");
        var r = await CliHarness.Run("search", "x", "--snapshot", dir);
        Assert.Equal(1, r.Code);
        Assert.Contains("ucg/0", r.Err);
        Assert.Contains("ucg/1", r.Err);
        Assert.Equal("", r.Out);
    }
}

public class DiffCommandTests
{
    private const string Twice = "cs:Lib:Lib/Calculator/Twice(int)";

    private static async Task<CliResult> DiffAfterEdit(string from, string to)
    {
        var a = await CliHarness.ScanFixture();
        var root = CliHarness.CopyOf(CliHarness.FixtureRoot, "m");
        var file = Path.Combine(root, "Lib", "Calculator.cs");
        var text = File.ReadAllText(file);
        Assert.Contains(from, text);
        File.WriteAllText(file, text.Replace(from, to));
        var b = await CliHarness.ScanFixture(root);
        return await CliHarness.Run("diff", a.Dir, b.Dir);
    }

    [Fact]
    public async Task Changing_one_call_on_the_same_line_lists_only_that_callables_changed_edges()
    {
        // Same length as the original text, so no span moves: only the call edge changes.
        var r = await DiffAfterEdit("Add(a, a);", "Twice(a) ;");
        Assert.Equal(1, r.Code);
        Assert.Equal(
        [
            $"+ edge {Twice} calls {Twice}",
            $"- edge {Twice} calls cs:Lib:Lib/Calculator/Add(int,int)",
        ], r.OutLines);
    }

    [Fact]
    public async Task Changing_one_call_to_a_longer_text_adds_only_moved_lines_for_that_callable()
    {
        var r = await DiffAfterEdit("Add(a, a);", "Helper.Normalize(a);");
        Assert.Equal(1, r.Code);
        Assert.Equal(
        [
            $"> node {Twice}",
            $"+ edge {Twice} calls cs:Lib:Lib/Helper/Normalize(int)",
            $"- edge {Twice} calls cs:Lib:Lib/Calculator/Add(int,int)",
            $"> edge cs:Lib:Lib/Calculator declares {Twice}",
        ], r.OutLines);
    }

    [Fact]
    public async Task Inserting_a_blank_line_gives_only_moved_lines_and_ignore_moves_empties_the_diff()
    {
        var a = await CliHarness.ScanFixture();
        var root = CliHarness.CopyOf(CliHarness.FixtureRoot, "m");
        var file = Path.Combine(root, "Lib", "Calculator.cs");
        File.WriteAllText(file, "\n" + File.ReadAllText(file));
        var b = await CliHarness.ScanFixture(root);

        var r = await CliHarness.Run("diff", a.Dir, b.Dir);
        Assert.Equal(1, r.Code);
        Assert.NotEmpty(r.OutLines);
        Assert.All(r.OutLines, l => Assert.StartsWith("> ", l));

        var ignored = await CliHarness.Run("diff", a.Dir, b.Dir, "--ignore-moves");
        Assert.Equal(0, ignored.Code);
        Assert.Equal("", ignored.Out);
        var flagFirst = await CliHarness.Run("diff", "--ignore-moves", a.Dir, b.Dir);
        Assert.Equal(0, flagFirst.Code);
    }

    [Fact]
    public async Task Identical_snapshots_give_exit_0_and_empty_stdout()
    {
        var a = await CliHarness.ScanFixture();
        var b = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("diff", a.Dir, b.Dir);
        Assert.Equal(0, r.Code);
        Assert.Equal("", r.Out);
    }

    [Theory]
    [InlineData("diff")]
    [InlineData("diff", "a")]
    [InlineData("diff", "a", "b", "c")]
    [InlineData("diff", "a", "b", "--bogus")]
    public async Task Usage_errors_give_exit_2(params string[] args)
    {
        var r = await CliHarness.Run(args);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("diff", r.Err);
    }

    [Fact]
    public async Task Missing_snapshot_gives_exit_1_with_a_message_and_nothing_on_stdout()
    {
        var a = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("diff", a.Dir, Path.Combine(CliHarness.TempDir(), "nope"));
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.NotEqual("", r.Err.Trim());
    }

    [Fact]
    public async Task Changing_one_fetch_url_lists_the_changed_callsite_and_consumes_entries()
    {
        var a = await CliHarness.ScanFixture(CliHarness.WebJsRoot);
        var root = CliHarness.CopyOf(CliHarness.WebJsRoot, "w");
        var file = Path.Combine(root, "web", "app.js");
        File.WriteAllText(file, File.ReadAllText(file).Replace("fetch(\"/api/missing\")", "fetch(\"/health\")"));
        var b = await CliHarness.ScanFixture(root);

        var r = await CliHarness.Run("diff", a.Dir, b.Dir);
        Assert.Equal(1, r.Code);
        Assert.Contains("~ node callsite::web/app.js#10:9 name,facets", r.OutLines);
        Assert.Contains("+ edge callsite::web/app.js#10:9 consumes endpoint::GET /health", r.OutLines);
        Assert.Contains("- edge callsite::web/app.js#10:9 consumes ext::http GET /api/missing", r.OutLines);
        Assert.Contains(r.OutLines, l => l.StartsWith("- diag link.http-no-endpoint|", StringComparison.Ordinal));
    }
}
