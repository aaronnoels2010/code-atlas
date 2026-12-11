using CodeAtlas.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class FixRound1Tests
{
    private const string Directive = "<%@ Page Language=\"C#\" CodeBehind=\"Page.aspx.cs\" Inherits=\"P.Page\" %>\n";
    private const string PlainPage = "namespace P { public partial class Page { protected void Go(object s, System.EventArgs e) { } } }";

    private static TempRepo WebRepo(string markup, string code = PlainPage) =>
        new TempRepo()
            .Write("P/Page.aspx", markup)
            .Write("P/Page.aspx.cs", code)
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);

    private static void MustFinish(Action work, int seconds = 10)
    {
        var task = Task.Run(work);
        Assert.True(task.Wait(TimeSpan.FromSeconds(seconds)), $"analysis did not finish within {seconds} s");
        task.GetAwaiter().GetResult();
    }

    // ---------- 1: regex hang, size cap, timeout ----------

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CraftedAspxDoesNotHang(bool closed)
    {
        var markup = Directive + "<a runat=\"server\" " + new string('a', 200_000) + (closed ? " />" : "");
        using var repo = WebRepo(markup);
        MustFinish(() => new WebFormsAnalyzer().Analyze(repo.Order()));
    }

    [Fact]
    public void MarkupLargerThanOneMiBGivesDiagnosticAndIsSkipped()
    {
        using var repo = WebRepo(Directive + new string(' ', 1024 * 1024 + 1));
        var fragment = new WebFormsAnalyzer().Analyze(repo.Order());
        Assert.Contains(fragment.Diagnostics, d => d.Code == "webforms.file-too-large");
        Assert.Empty(fragment.Edges);
    }

    [Fact]
    public void RegexTimeoutGivesDiagnosticNotException()
    {
        var longDirective = "<%@ Page Inherits=\"P.Page\" " + string.Concat(Enumerable.Repeat("a=\"b\" ", 120_000)) + "%>";
        using var repo = WebRepo(longDirective);
        var fragment = new WebFormsAnalyzer(TimeSpan.FromMilliseconds(1)).Analyze(repo.Order());
        Assert.Contains(fragment.Diagnostics, d => d.Code == "webforms.regex-timeout");
    }

    // ---------- 2: method ID collisions ----------

    [Fact]
    public void GenericArityAndRefKindsAreInMethodIds()
    {
        const string code = """
            public class C
            {
                public void M<T>(int x) { }
                public void M(int x) { }
                public void R(int x) { }
                public void R(ref int x) { }
                public void O(out int x) { x = 0; }
                public void I(in int x) { }
            }
            """;
        using var repo = new TempRepo().Write("L/C.cs", code).Project("L/L.csproj", "L", ["L/C.cs"]);
        var ids = repo.Analyze().CSharp.Nodes.Select(n => n.Id).ToHashSet();
        foreach (var expected in new[] { "M`1(int)", "M(int)", "R(int)", "R(ref int)", "O(out int)", "I(in int)" })
            Assert.Contains("cs:L:C/" + expected, ids);
        Assert.DoesNotContain(repo.Analyze().CSharp.Diagnostics, d => d.Code == "csharp.id-collision");
    }

    [Fact]
    public void RealIdCollisionGivesDiagnosticAndKeepsFirst()
    {
        const string code = """
            namespace N1 { public class Item { } }
            namespace N2 { public class Item { } }
            public class C
            {
                public void P(N1.Item i) { }
                public void P(N1.Item j) { }
            }
            """;
        using var repo = new TempRepo().Write("L/C.cs", code).Project("L/L.csproj", "L", ["L/C.cs"]);
        var cs = repo.Analyze().CSharp;
        var kept = Assert.Single(cs.Nodes, n => n.Id == "cs:L:C/P(N1.Item)");
        Assert.Equal(5, kept.Span!.StartLine);
        Assert.Contains(cs.Diagnostics, d => d.Code == "csharp.id-collision" && d.Span?.StartLine == 6);
    }

    [Fact]
    public void SyntaxIdBuilderFollowsTheSameRules()
    {
        const string code = """
            public class C
            {
                public void M<T>(int x) { }
                public void R(ref int x) { }
                public void O(out int x) { x = 0; }
                public void I(in int x) { }
                public void Add(int a, int b) { }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(code);
        var compilation = CSharpCompilation.Create("L", [tree], CoreRefs());
        var model = compilation.GetSemanticModel(tree);
        foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(method)!;
            Assert.Equal(SymbolIds.Member("L", symbol), SymbolIds.Method("L", method));
        }
    }

    private static IEnumerable<MetadataReference> CoreRefs() => CSharpAnalyzer.CoreReferences.Value;

    // ---------- 3: duplicate project names ----------

    [Fact]
    public void DuplicateProjectNamesGetUniqueSegmentAndDiagnostic()
    {
        const string lib = "namespace C { public class A { public static int F() => 1; } }";
        const string app = "namespace X { public class B { public int G() => C.A.F(); } }";
        using var repo = new TempRepo()
            .Write("src/Common/A.cs", lib).Write("tests/Common/A.cs", lib).Write("src/App/B.cs", app)
            .Project("src/Common/Common.csproj", "Common", ["src/Common/A.cs"])
            .Project("tests/Common/Common.csproj", "Common", ["tests/Common/A.cs"])
            .Project("src/App/App.csproj", "App", ["src/App/B.cs"], ["../../tests/Common/Common.csproj"]);
        var cs = repo.Analyze().CSharp;
        var ids = cs.Nodes.Select(n => n.Id).ToHashSet();
        Assert.Contains("cs:Common:C/A/F()", ids);
        Assert.Contains("cs:Common@tests.Common:C/A/F()", ids);
        Assert.Contains(cs.Diagnostics, d => d.Code == "csharp.duplicate-project-name");
        Assert.Contains(cs.Edges, e => e.Kind == EdgeKinds.DependsOn && e.From == "proj::src/App/App.csproj" && e.To == "proj::tests/Common/Common.csproj");
        Assert.Contains(cs.Edges, e => e.Kind == EdgeKinds.Calls && e.To == "cs:Common@tests.Common:C/A/F()" && e.Confidence == Confidence.Exact);
    }

    // ---------- 4: handles_event targets ----------

    [Fact]
    public void EveryHandlesEventTargetExistsAsNode()
    {
        const string code = """
            namespace P
            {
                public class Outer { public class Inner { } }
                public partial class Page
                {
                    protected void A(object s, Outer.Inner i) { }
                    protected void B(object s, (int, string) t) { }
                    protected void C(object s, Unknown u) { }
                    protected void D<T>(object s, ref int r) { }
                }
            }
            """;
        const string markup = Directive +
            "<asp:Button ID=\"b1\" runat=\"server\" OnClick=\"A\" />\n<asp:Button ID=\"b2\" runat=\"server\" OnClick=\"B\" />\n" +
            "<asp:Button ID=\"b3\" runat=\"server\" OnClick=\"C\" />\n<asp:Button ID=\"b4\" runat=\"server\" OnClick=\"D\" />\n";
        using var repo = WebRepo(markup, code);
        var (graph, _, web) = repo.Analyze();
        var ids = graph.Nodes.Select(n => n.Id).ToHashSet();
        var handles = web.Edges.Where(e => e.Kind == EdgeKinds.HandlesEvent).ToList();
        Assert.Equal(4, handles.Count);
        Assert.All(handles, e => Assert.Contains(e.To, ids));
        Assert.All(handles.Where(e => e.Confidence == Confidence.Exact), e => Assert.StartsWith("cs:", e.To));
        Assert.Contains(handles, e => e.To == "cs:P:P/Page/A(object,P.Outer.Inner)" && e.Confidence == Confidence.Exact);
        Assert.Contains(handles, e => e.To == "cs:P:P/Page/B(object,(int, string))" && e.Confidence == Confidence.Exact);
        Assert.Contains(handles, e => e.To == "cs:P:P/Page/D`1(object,ref int)" && e.Confidence == Confidence.Exact);
        Assert.Contains(handles, e => e.Confidence == Confidence.Unresolved && e.To.StartsWith("ext::", StringComparison.Ordinal));
        Assert.Contains(web.Diagnostics, d => d.Code == "webforms.handler-id-unverified");
    }

    // ---------- 5: root escape ----------

    [Fact]
    public void CodeBehindOutsideRootIsRejectedBeforeTouchingTheFileSystem()
    {
        using var repo = new TempRepo()
            .Write("P/Page.aspx", "<%@ Page CodeBehind=\"../../outside.cs\" Inherits=\"P.Page\" %>")
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);
        File.WriteAllText(Path.Combine(repo.Container, "outside.cs"), "namespace P { public class Page { } }");
        var fragment = new WebFormsAnalyzer().Analyze(repo.Order());
        Assert.Contains(fragment.Diagnostics, d => d.Code == "webforms.code-behind-outside-root");
        var edge = Assert.Single(fragment.Edges, e => e.Kind == EdgeKinds.CodeBehind);
        Assert.Equal(Confidence.Unresolved, edge.Confidence);
    }

    [Fact]
    public void ProjectReferenceLeavingTheRootGivesNoDependsOnEdge()
    {
        const string code = "public class C { }";
        using var repo = new TempRepo().Write("Common/C.cs", code).Write("A/A.cs", code)
            .Project("Common/Common.csproj", "Common", ["Common/C.cs"])
            .Project("A/A.csproj", "A", ["A/A.cs"], ["../../elsewhere/Common.csproj"]);
        var cs = repo.Analyze().CSharp;
        Assert.DoesNotContain(cs.Edges, e => e.Kind == EdgeKinds.DependsOn);
        Assert.Contains(cs.Diagnostics, d => d.Code == "csharp.project-reference-outside-root");
    }

    // ---------- 6: version ----------

    [Fact]
    public void VersionCarriesRuntimeVersionAndSnapshotIdFollowsIt()
    {
        Assert.Equal("0.2.0+rt" + Environment.Version, new CSharpAnalyzer().Version);
        using var repo = new TempRepo().Write("L/C.cs", "public class C { }").Project("L/L.csproj", "L", ["L/C.cs"]);
        var temp = Path.Combine(repo.Container, "snap");
        string Snapshot(CSharpAnalyzer analyzer, string dir)
        {
            var builder = new GraphBuilder();
            builder.Add(analyzer.Analyze(repo.Order()));
            var inputs = new SnapshotInputs(new Dictionary<string, string> { [analyzer.Id] = analyzer.Version }, "cfg", null);
            return SnapshotWriter.Write(builder.Build(), inputs, Path.Combine(temp, dir)).ToString();
        }
        Assert.NotEqual(Snapshot(new CSharpAnalyzer("9.9.9.9"), "a"), Snapshot(new CSharpAnalyzer("8.8.8.8"), "b"));
    }

    // ---------- 7: local functions ----------

    [Fact]
    public void CallToLocalFunctionGivesEdgeFromEnclosingMember()
    {
        const string code = """
            public class C
            {
                public int Run()
                {
                    int Twice(int x) => x * 2;
                    return Twice(3);
                }
            }
            """;
        using var repo = new TempRepo().Write("L/C.cs", code).Project("L/L.csproj", "L", ["L/C.cs"]);
        var cs = repo.Analyze().CSharp;
        const string local = "cs:L:C/Run()/Twice(int)";
        var node = Assert.Single(cs.Nodes, n => n.Id == local);
        Assert.Equal(NodeKinds.Callable, node.Kind);
        Assert.Equal("local", node.Facets["dotnet.methodKind"]);
        Assert.Contains(cs.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cs:L:C/Run()" && e.To == local && e.Confidence == Confidence.Exact);
        Assert.Contains(cs.Edges, e => e.Kind == EdgeKinds.Declares && e.From == "cs:L:C/Run()" && e.To == local);
    }

    // ---------- 8: diagnostics are location independent ----------

    [Fact]
    public void FixtureDiagnosticsAreIdenticalInTwoRootsAndHaveNoAbsolutePaths()
    {
        using var a = new TempRepo();
        using var b = new TempRepo();
        CopyFixture(FixtureWorkOrder.FixtureRoot, a.Root);
        CopyFixture(FixtureWorkOrder.FixtureRoot, b.Root);
        var da = FixtureWorkOrder.Analyze(FixtureWorkOrder.Create(a.Root)).Graph.Diagnostics;
        var db = FixtureWorkOrder.Analyze(FixtureWorkOrder.Create(b.Root)).Graph.Diagnostics;
        Assert.NotEmpty(da);
        Assert.Equal(da, db);
        Assert.DoesNotContain(da, d => d.Message.Contains(a.Root, StringComparison.Ordinal) || d.Message.Contains(a.Container, StringComparison.Ordinal));
    }

    [Fact]
    public void ReadFailureMessageHasNoAbsolutePathAndNoExceptionText()
    {
        FragmentWithMissingMarkup(out var diagsA, out var rootA);
        FragmentWithMissingMarkup(out var diagsB, out _);
        var failure = Assert.Single(diagsA, d => d.Code == "webforms.read-failed");
        Assert.DoesNotContain(rootA, failure.Message, StringComparison.Ordinal);
        Assert.Equal(diagsA, diagsB);
    }

    private static void FragmentWithMissingMarkup(out IReadOnlyList<CodeAtlas.Core.Diagnostic> diagnostics, out string root)
    {
        using var repo = new TempRepo().Scanned("P/Gone.aspx").Project("P/P.csproj", "P", []);
        root = repo.Root;
        diagnostics = new WebFormsAnalyzer().Analyze(repo.Order()).Diagnostics;
    }

    private static void CopyFixture(string from, string to)
    {
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, file);
            var parts = rel.Split(Path.DirectorySeparatorChar);
            if (parts.Contains("bin") || parts.Contains("obj")) continue;
            var target = Path.Combine(to, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }
}
