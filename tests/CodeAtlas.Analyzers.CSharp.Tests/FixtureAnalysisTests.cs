using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class FixtureAnalysisTests
{
    private const string Add = "cs:Lib:Lib/Calculator/Add(int,int)";
    private const string IAdd = "cs:Lib:Lib/ICalculator/Add(int,int)";
    private const string Handler = "cs:WebFormsApp:WebFormsApp/_Default/SubmitButton_Click(object,System.EventArgs)";

    private static readonly Lazy<(Graph Graph, GraphFragment CSharp, GraphFragment WebForms)> Result =
        new(() => FixtureWorkOrder.Analyze(FixtureWorkOrder.Create()));

    private static Graph Graph => Result.Value.Graph;
    private static InMemoryGraphQuery Query => new(Graph);

    [Fact]
    public void TestProjectAndGeneratedFileNodesCarryCoreFacets()
    {
        using var repo = new TempRepo()
            .Write("L/A.cs", "public class Foo { public void Run() { } }")
            .Write("L/Gen.g.cs", "public class GenThing { public void Run() { } }")
            .Write("T/B.cs", "public class BarTests { public void Check() { } }")
            .Project("L/L.csproj", "L", ["L/A.cs", "L/Gen.g.cs"])
            .Project("T/T.csproj", "T", ["T/B.cs"], kind: ProjectKinds.Test);
        var f = repo.Analyze().CSharp;

        Assert.Equal("true", f.Nodes.Single(n => n.Id == "cs:T:BarTests").Facets[CoreFacets.Test]);
        Assert.Equal("true", f.Nodes.Single(n => n.Id == "cs:T:BarTests/Check()").Facets[CoreFacets.Test]);
        Assert.Equal("true", f.Nodes.Single(n => n.Id == "cs:L:GenThing").Facets[CoreFacets.Generated]);
        Assert.False(f.Nodes.Single(n => n.Id == "cs:L:Foo").Facets.ContainsKey(CoreFacets.Test));
        Assert.False(f.Nodes.Single(n => n.Id == "cs:L:Foo").Facets.ContainsKey(CoreFacets.Generated));
    }

    [Fact]
    public void CallersOfAddAreExactlyTheFourExpectedCallers()
    {
        var callers = Query.Callers(Add).Select(e => e.From).Distinct().Order(StringComparer.Ordinal).ToArray();
        string[] expected =
        [
            "cs:ConsoleApp:Program/<Main>$(string[])",
            "cs:CoreWeb:CoreWeb/Controllers/CalcController/Add(int,int)",
            "cs:Lib:Lib/Calculator/Twice(int)",
            Handler,
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal).ToArray(), callers);
    }

    [Fact]
    public void InterfaceCallGivesExactEdgeToInterfaceAndHeuristicEdgeToImplementation()
    {
        var web = "cs:CoreWeb:CoreWeb/Controllers/CalcController/Add(int,int)";
        var edges = Query.Callees(web).Where(e => e.To is Add or IAdd).ToList();
        Assert.Contains(edges, e => e.To == IAdd && e.Confidence == Confidence.Exact);
        Assert.Contains(edges, e => e.To == Add && e.Confidence == Confidence.Heuristic);
    }

    [Fact]
    public void DirectCallsAreExact()
    {
        Assert.All(Query.Callers(Add).Where(e => e.From != "cs:CoreWeb:CoreWeb/Controllers/CalcController/Add(int,int)"),
            e => Assert.Equal(Confidence.Exact, e.Confidence));
    }

    [Fact]
    public void InheritsAndImplements()
    {
        Assert.Contains(Query.EdgesFrom("cs:Lib:Lib/ScientificCalculator", EdgeKinds.Inherits), e => e.To == "cs:Lib:Lib/Calculator" && e.Confidence == Confidence.Exact);
        Assert.Contains(Query.EdgesFrom("cs:Lib:Lib/Calculator", EdgeKinds.Implements), e => e.To == "cs:Lib:Lib/ICalculator");
    }

    [Fact]
    public void SqrtCallsFrameworkMathAsExternalNode()
    {
        var sqrt = Query.Callees("cs:Lib:Lib/ScientificCalculator/Sqrt(int)").Single(e => e.To.StartsWith("ext::System.Math.Sqrt", StringComparison.Ordinal));
        Assert.Equal(Confidence.Exact, sqrt.Confidence);
        Assert.Equal(NodeKinds.External, Query.GetNode(sqrt.To)!.Kind);
    }

    [Fact]
    public void ProjectNodeCarriesKindAndLegacyFacets()
    {
        var p = Query.GetNode("proj::WebFormsApp/WebFormsApp.csproj")!;
        Assert.Equal(ProjectKinds.AspNetWebForms, p.Facets["dotnet.projectKind"]);
        Assert.Equal("true", p.Facets["dotnet.legacy"]);
        Assert.Contains(Query.EdgesFrom(p.Id, EdgeKinds.DependsOn), e => e.To == "proj::Lib/Lib.csproj");
        Assert.Contains(Query.EdgesFrom(p.Id, EdgeKinds.Contains), e => e.To == "file::WebFormsApp/Default.aspx.cs");
    }

    [Fact]
    public void MembersHaveSpansAndDeclaresEdges()
    {
        var node = Query.GetNode(Add)!;
        Assert.Equal(NodeKinds.Callable, node.Kind);
        Assert.Equal("Lib/Calculator.cs", node.Span!.FilePath);
        Assert.Equal(7, node.Span.StartLine);
        Assert.Contains(Query.EdgesTo(Add, EdgeKinds.Declares), e => e.From == "cs:Lib:Lib/Calculator");
        Assert.Equal(NodeKinds.Field, Query.GetNode("cs:CoreWeb:CoreWeb/Controllers/CalcController/_calc")!.Kind);
    }

    [Fact]
    public void UnboundSystemWebBaseTypeIsUnresolvedWithDiagnostic()
    {
        var inh = Query.EdgesFrom("cs:WebFormsApp:WebFormsApp/_Default", EdgeKinds.Inherits).Single();
        Assert.Equal(Confidence.Unresolved, inh.Confidence);
        Assert.StartsWith("ext::", inh.To);
        Assert.Contains(Graph.Diagnostics, d => d.Span?.FilePath == "WebFormsApp/Default.aspx.cs");
    }

    [Fact]
    public void UnboundCallsAreKeptAsUnresolvedEdgesWithDiagnostic()
    {
        var edge = Query.Callees("cs:CoreWeb:Program/<Main>$(string[])").Single(e => e.To.Contains("WebApplication.CreateBuilder"));
        Assert.Equal(Confidence.Unresolved, edge.Confidence);
        Assert.Contains(Graph.Diagnostics, d => d.Message.Contains("WebApplication.CreateBuilder"));
    }

    [Fact]
    public void DefaultAspxLinksToCodeBehindTypeAndHandler()
    {
        var cb = Query.EdgesFrom("file::WebFormsApp/Default.aspx", EdgeKinds.CodeBehind).Single();
        Assert.Equal("cs:WebFormsApp:WebFormsApp/_Default", cb.To);
        Assert.Equal(Confidence.Exact, cb.Confidence);
        Assert.NotNull(Query.GetNode(cb.To));

        var h = Query.EdgesFrom("file::WebFormsApp/Default.aspx", EdgeKinds.HandlesEvent).Single();
        Assert.Equal(Handler, h.To);
        Assert.Equal("SubmitButton", h.Facets["webforms.control"]);
        Assert.Equal("Click", h.Facets["webforms.event"]);
        Assert.Equal(NodeKinds.Callable, Query.GetNode(h.To)!.Kind);
    }

    [Theory]
    [InlineData("WebFormsApp/Site.Master", "WebFormsApp/WebFormsApp/SiteMaster")]
    [InlineData("WebFormsApp/Global.asax", "WebFormsApp/WebFormsApp/Global")]
    public void MissingCodeBehindGivesDiagnosticAndUnresolvedEdge(string markup, string inheritsTail)
    {
        var edge = Query.EdgesFrom("file::" + markup, EdgeKinds.CodeBehind).Single();
        Assert.Equal(Confidence.Unresolved, edge.Confidence);
        Assert.StartsWith("ext::", edge.To);
        Assert.EndsWith(inheritsTail.Split('/')[^1], edge.To);
        Assert.Contains(Graph.Diagnostics, d => d.Span?.FilePath == markup);
    }

    [Fact]
    public void GraphBuildsAndAllEdgeTargetsExist()
    {
        var ids = Graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        Assert.All(Graph.Edges, e =>
        {
            Assert.Contains(e.From, ids);
            Assert.Contains(e.To, ids);
        });
    }

    [Fact]
    public void ProjectCycleGivesDiagnosticAndNoCrash()
    {
        var root = FixtureWorkOrder.FixtureRoot;
        var empty = new Dictionary<string, string>();
        var order = new WorkOrder(root, [],
        [
            new("Lib/Lib.csproj", "Lib", ProjectKinds.ClassLibrary, false, ["Lib/Calculator.cs"], ["ConsoleApp/ConsoleApp.csproj"], [], empty),
            new("ConsoleApp/ConsoleApp.csproj", "ConsoleApp", ProjectKinds.Console, false, ["ConsoleApp/Program.cs"], ["Lib/Lib.csproj"], [], empty),
        ]);
        var fragment = new CSharpAnalyzer().Analyze(order);
        Assert.Contains(fragment.Diagnostics, d => d.Code == "csharp.project-cycle");
    }

    [Fact]
    public void TwoRunsGiveIdenticalSnapshotIds()
    {
        var temp = Path.Combine(Path.GetTempPath(), "codeatlas-" + Guid.NewGuid().ToString("N"));
        try
        {
            var inputs = new SnapshotInputs(new Dictionary<string, string> { ["csharp-roslyn"] = "0.1.0" }, "cfg", null);
            var a = SnapshotWriter.Write(FixtureWorkOrder.Analyze(FixtureWorkOrder.Create()).Graph, inputs, Path.Combine(temp, "a"));
            var b = SnapshotWriter.Write(FixtureWorkOrder.Analyze(FixtureWorkOrder.Create()).Graph, inputs, Path.Combine(temp, "b"));
            Assert.Equal(a, b);
            Assert.Equal(File.ReadAllText(Path.Combine(temp, "a", "graph.jsonl")), File.ReadAllText(Path.Combine(temp, "b", "graph.jsonl")));
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }
}
