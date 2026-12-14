using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class BaseCallTests
{
    private const string Code =
        """
        namespace N {
          public class A { public virtual void M() { } }
          public class B : A { public override void M() { base.M(); } }
          public class C : A { public override void M() { } }
          public class D { public void Go(A a) { a.M(); } }
        }
        """;

    private static List<Edge> CallsFrom(Graph graph, string caller) =>
        graph.Edges.Where(e => e.Kind == EdgeKinds.Calls && e.From == $"cs:Lib:N/{caller}/M()" || e.Kind == EdgeKinds.Calls && e.From == $"cs:Lib:N/{caller}/Go(N.A)").ToList();

    [Fact]
    public void A_base_call_has_one_exact_edge_to_the_base_method_and_no_dispatch_to_overrides()
    {
        using var repo = new TempRepo().Write("Lib/Code.cs", Code).Project("Lib/Lib.csproj", "Lib", ["Lib/Code.cs"]);
        var (graph, _, _) = repo.Analyze();

        var edge = Assert.Single(CallsFrom(graph, "B"));
        Assert.Equal("cs:Lib:N/A/M()", edge.To);
        Assert.Equal(Confidence.Exact, edge.Confidence);
        Assert.DoesNotContain("dotnet.dispatch", edge.Facets.Keys);
    }

    [Fact]
    public void A_virtual_call_through_a_variable_still_dispatches_to_every_override()
    {
        using var repo = new TempRepo().Write("Lib/Code.cs", Code).Project("Lib/Lib.csproj", "Lib", ["Lib/Code.cs"]);
        var (graph, _, _) = repo.Analyze();

        var edges = CallsFrom(graph, "D");
        Assert.Contains(edges, e => e.To == "cs:Lib:N/A/M()" && e.Confidence == Confidence.Exact);
        Assert.Contains(edges, e => e.To == "cs:Lib:N/B/M()" && e.Confidence == Confidence.Heuristic);
        Assert.Contains(edges, e => e.To == "cs:Lib:N/C/M()" && e.Confidence == Confidence.Heuristic);
    }
}
