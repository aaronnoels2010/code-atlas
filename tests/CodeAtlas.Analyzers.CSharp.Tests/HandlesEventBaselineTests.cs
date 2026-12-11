using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Captured before ADR-002: the count and confidence of handles_event edges on csharp-mixed must not drop.</summary>
public sealed class HandlesEventBaselineTests
{
    [Fact]
    public void HandlesEventEdgesOnCsharpMixedKeepCountAndConfidence()
    {
        var edges = FixtureWorkOrder.Analyze(FixtureWorkOrder.Create()).WebForms.Edges
            .Where(e => e.Kind == EdgeKinds.HandlesEvent).ToList();
        var edge = Assert.Single(edges);
        Assert.Equal(Confidence.Exact, edge.Confidence);
    }
}
