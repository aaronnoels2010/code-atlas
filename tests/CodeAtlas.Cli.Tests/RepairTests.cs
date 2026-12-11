using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class ScanRepairTests
{
    private sealed class FragmentAnalyzer(string id, GraphFragment fragment) : IAnalyzer
    {
        public string Id => id;
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => fragment;
    }

    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string kind = NodeKinds.Namespace, string name = "n", SourceSpan? span = null, string extractor = "t") =>
        new(id, kind, name, span, extractor, "1", NoFacets);

    private static Edge E(string from, string to, string kind = EdgeKinds.Calls) => new(from, to, kind, null, "t", Confidence.Exact, NoFacets);

    private static async Task<(int Code, string Out, string Err, string Dir)> Scan(string repo, params GraphFragment[] fragments)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var analyzers = fragments.Select((f, i) => (IAnalyzer)new FragmentAnalyzer("t" + i, f)).ToList();
        var code = await CliApp.RunAsync(["scan", repo, "--out", dir], new StringReader(""), o, e,
            new ScanPipeline(analyzers, []), CancellationToken.None);
        return (code, o.ToString(), e.ToString(), dir);
    }

    private static Task<(int Code, string Out, string Err, string Dir)> Scan(params GraphFragment[] fragments) => Scan(CliHarness.FixtureRoot, fragments);

    private static void AssertClean(string dir) => Assert.Empty(SchemaValidator.Validate(SnapshotReader.Read(dir).Graph));

    [Fact]
    public async Task Dropped_elements_give_one_diagnostic_each_the_stderr_line_and_a_valid_snapshot()
    {
        var r = await Scan(new GraphFragment([N("t::ok"), N("t::emptyname", name: ""), N("t::unknown", kind: "bogus")], [E("t::ok", "t::ok", "badkind")], []));
        Assert.Equal(0, r.Code);
        Assert.Contains("Repaired 3 element(s); see diagnostics scan.*.", r.Err);
        Assert.Matches("^[0-9a-f]+\n$", r.Out);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        var dropped = graph.Diagnostics.Where(d => d.Code == "scan.element-dropped").ToList();
        Assert.Equal(3, dropped.Count);
        Assert.All(dropped, d => { Assert.Equal("codeatlas-cli", d.Extractor); Assert.Null(d.Span); });
        Assert.DoesNotContain(graph.Nodes, n => n.Id is "t::emptyname" or "t::unknown");
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task A_bad_span_is_repaired_and_the_element_survives_without_a_span()
    {
        var bad = new SourceSpan("a.cs", 5, 1, 2, 1);
        var r = await Scan(new GraphFragment([N("t::a", span: bad)], [], []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.Null(graph.Nodes.Single(n => n.Id == "t::a").Span);
        Assert.Single(graph.Diagnostics, d => d.Code == "scan.element-repaired");
        Assert.DoesNotContain(graph.Diagnostics, d => d.Code == "scan.element-dropped");
        Assert.Contains("Repaired 1 element(s)", r.Err);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task A_node_id_added_twice_with_different_content_keeps_the_first_and_gives_one_conflict_diagnostic()
    {
        var r = await Scan(new GraphFragment([N("t::x", name: "first")], [], []), new GraphFragment([N("t::x", name: "second")], [], []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.Equal("first", graph.Nodes.Single(n => n.Id == "t::x").Name);
        var d = Assert.Single(graph.Diagnostics, d => d.Code == "scan.node-conflict");
        Assert.Contains("t::x", d.Message);
        Assert.Equal("codeatlas-cli", d.Extractor);
        Assert.Contains("Repaired 1 element(s)", r.Err);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task More_than_100_dropped_elements_give_100_diagnostics_and_one_more_diagnostic()
    {
        var nodes = new[] { N("t::ok") }.Concat(Enumerable.Range(0, 150).Select(i => N($"t::bad{i}", kind: "bogus"))).ToList();
        var r = await Scan(new GraphFragment(nodes, [], []));
        Assert.Equal(0, r.Code);
        var (graph, _) = SnapshotReader.Read(r.Dir);
        Assert.Equal(100, graph.Diagnostics.Count(d => d.Code == "scan.element-dropped"));
        var more = Assert.Single(graph.Diagnostics, d => d.Code == "scan.element-dropped-more");
        Assert.Contains("50", more.Message);
        Assert.Contains("Repaired 150 element(s)", r.Err);
        Assert.Empty(SchemaValidator.Validate(graph));
    }

    [Fact]
    public async Task Repair_is_deterministic_across_runs_and_working_directories()
    {
        var fragment = new GraphFragment([N("t::ok"), N("t::bad", kind: "bogus"), N("t::span", span: new SourceSpan("a.cs", 5, 1, 2, 1))], [E("t::ok", "t::gone")], []);
        var a = await Scan(fragment);
        var again = await Scan(fragment);
        var copy = await Scan(CliHarness.CopyOf(CliHarness.FixtureRoot, Path.Combine("elsewhere", "copy")), fragment);
        Assert.Equal(0, a.Code);
        Assert.Equal(a.Out, again.Out);
        Assert.Equal(a.Out, copy.Out);
    }

    [Theory]
    [InlineData("csharp-mixed")]
    [InlineData("web-js")]
    public async Task Real_fixtures_need_no_repair(string fixture)
    {
        var root = CliHarness.CopyOf(fixture == "web-js" ? CliHarness.WebJsRoot : CliHarness.FixtureRoot, fixture);
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", root, "--out", dir);
        Assert.Equal(0, r.Code);
        Assert.DoesNotContain("Repaired", r.Err);
        Assert.DoesNotContain(SnapshotReader.Read(dir).Graph.Diagnostics, d => d.Code.StartsWith("scan.", StringComparison.Ordinal));
    }

    private static string Repo(params (string Path, string Content)[] files)
    {
        var root = CliHarness.TempDir();
        foreach (var (p, c) in files)
        {
            var full = Path.Combine(root, p);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, c);
        }
        return root;
    }

    private const string Csproj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>";

    public static TheoryData<string> RealRepoCases => new()
    {
        "blank-project-name", "aspx-inherits-dot", "aspx-and-cs-same-type", "extension-block",
    };

    [Theory]
    [MemberData(nameof(RealRepoCases))]
    public async Task Real_repos_that_once_aborted_scan_with_exit_0_and_a_valid_snapshot(string name)
    {
        var repo = name switch
        {
            "blank-project-name" => Repo((".csproj", Csproj), ("A.cs", "class A { }")),
            "aspx-inherits-dot" => Repo(("W/P.csproj", Csproj), ("W/P.aspx", "<%@ Page Language=\"C#\" Inherits=\"A.\" %>")),
            "aspx-and-cs-same-type" => Repo(("W/P.csproj", Csproj), ("W/P.aspx", "<%@ Page Language=\"C#\" Inherits=\"Missing.Base\" %>"),
                ("W/P.cs", "class P : Missing.Base { }")),
            _ => Repo(("E.csproj", Csproj), ("E.cs", "static class E { extension(string s) { public int Len => s.Length; } }")),
        };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", repo, "--out", dir);
        Assert.Equal(0, r.Code);
        AssertClean(dir);
    }
}
