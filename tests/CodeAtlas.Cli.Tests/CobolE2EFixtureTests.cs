using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>The two COBOL fixtures through the real CLI against their README oracles (nodes, edges, kinds, confidence, facets, spans, diagnostics).</summary>
public class CobolE2EFixtureTests
{
    private static async Task CheckAgainstReadme(string fixture, string repo, int nodes, int edges, int diagnostics)
    {
        var scan = await CobolE2ESupport.Scan(repo);
        Assert.True(scan.Code == 0, scan.Err);
        var oracle = CobolReadmeOracle.Read(fixture);
        Assert.Equal(nodes, oracle.Nodes.Count);
        Assert.Equal(edges, oracle.Edges.Count);
        Assert.Equal(diagnostics, oracle.Diagnostics.Count);

        // The full graph may hold other analyzers' or the scanner's facts; the COBOL facts are compared exactly.
        var graph = scan.Graph;
        var allNodes = graph.Nodes.Select(CobolE2ESupport.NodeKey).ToList();
        var cobolNodes = scan.CobolNodes.Select(CobolE2ESupport.NodeKey).ToList();
        var cobolEdges = scan.CobolEdges.Select(CobolE2ESupport.EdgeKey).ToList();
        var cobolDiagnostics = scan.CobolDiagnostics.Select(CobolE2ESupport.DiagnosticKey).ToList();

        // Every README node exists in the full graph (file nodes may come from the scanner or the analyzer), with the exact key.
        var missingNodes = oracle.Nodes.Except(allNodes).ToList();
        Assert.True(missingNodes.Count == 0, "nodes missing from the full graph:\n" + string.Join("\n", missingNodes));
        var extraCobolNodes = cobolNodes.Except(oracle.Nodes).ToList();
        Assert.True(extraCobolNodes.Count == 0, "cobol nodes not in the README:\n" + string.Join("\n", extraCobolNodes));

        // The full scan has nothing beyond the README: the scanner adds no node of its own (file nodes are cobol-extracted) and no other analyzer runs.
        Assert.Equal(nodes, cobolNodes.Count);
        Assert.Equal(nodes, graph.Nodes.Count);
        var edgeDiff = CobolE2ESupport.Diff(oracle.Edges, cobolEdges);
        Assert.True(edgeDiff == "", "edges (cobol-extracted):" + edgeDiff);
        Assert.Equal(edges, cobolEdges.Count);
        Assert.Equal(edges, graph.Edges.Count);   // no other extractor adds an edge to these repos

        var diagnosticDiff = CobolE2ESupport.Diff(oracle.Diagnostics, cobolDiagnostics);
        Assert.True(diagnosticDiff == "", "diagnostics:" + diagnosticDiff);
        Assert.Equal(diagnostics, graph.Diagnostics.Count);   // no isolation.*, scan.* or other diagnostic

        Assert.Empty(SchemaValidator.Validate(graph));
        Assert.True(scan.Manifest.AnalyzerVersions.ContainsKey("cobol"));
    }

    [Fact]
    public Task CobolIbmMatchesItsReadme() =>
        CheckAgainstReadme("cobol-ibm", CobolE2ESupport.Fixture("cobol-ibm"), nodes: 73, edges: 86, diagnostics: 1);

    [Fact]
    public Task CobolFreeMainConfigMatchesItsReadme() =>
        CheckAgainstReadme("cobol-free", CobolE2ESupport.Fixture("cobol-free"), nodes: 23, edges: 25, diagnostics: 0);
}
