using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>
/// The REAL analyzer (read, format, preprocess, scan, parse, link, emit through <see cref="CobolAnalyzer"/>) on a work order built from the fixture
/// folders, against the README oracles. The node and edge tables are READ from the README (not generated).
/// </summary>
public sealed class OracleTests
{
    private static GraphFragment Run(string fixture, bool useConfig)
    {
        var root = Path.Combine(ReadmeOracle.FindRepoRoot(), "fixtures", fixture);
        var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(p => Path.GetExtension(p).ToLowerInvariant() is ".cbl" or ".cob" or ".cpy")
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(root, p)).Length))
            .ToList();
        var analyzer = new CobolAnalyzer();
        Dictionary<string, string>? settings = null;
        var config = Path.Combine(root, ".codeatlas.json");
        if (useConfig && File.Exists(config))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(config));
            var check = analyzer.CheckSettings(doc.RootElement.GetProperty("analyzers").GetProperty("cobol").GetRawText());
            Assert.True(check.IsOk, string.Join("; ", check.ProblemMessages));
            settings = new Dictionary<string, string> { ["cobol"] = check.CanonicalJson! };
        }
        return analyzer.Analyze(new WorkOrder(root, files, [], null, settings));
    }

    private static void Check(string fixture, int nodes, int edges, params string[] diagnostics)
    {
        var fragment = Run(fixture, useConfig: true);
        var oracle = ReadmeOracle.Read(fixture);

        Assert.Equal(nodes, oracle.Nodes.Count);
        Assert.Equal(edges, oracle.Edges.Count);

        var actualNodes = fragment.Nodes.Select(ReadmeOracle.Key).ToList();
        var actualEdges = fragment.Edges.Select(ReadmeOracle.Key).ToList();
        Assert.True(Diff(oracle.Nodes, actualNodes) == "", "nodes: " + Diff(oracle.Nodes, actualNodes));
        Assert.True(Diff(oracle.Edges, actualEdges) == "", "edges: " + Diff(oracle.Edges, actualEdges));
        Assert.Equal(nodes, fragment.Nodes.Count);
        Assert.Equal(edges, fragment.Edges.Count);
        Assert.Equal(diagnostics, fragment.Diagnostics.Select(d => $"{d.Code}|{d.Span?.FilePath}|{d.Span?.StartLine}").ToArray());
        Assert.Empty(SchemaValidator.Validate(fragment));
    }

    private static string Diff(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var e = expected.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var a = actual.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var missing = e.Except(a).ToList();
        var extra = a.Except(e).ToList();
        return missing.Count == 0 && extra.Count == 0 ? "" : "\nMISSING:\n" + string.Join("\n", missing) + "\nEXTRA:\n" + string.Join("\n", extra);
    }

    [Fact]
    public void CobolIbmMatchesItsReadmeOracle() =>
        Check("cobol-ibm", nodes: 73, edges: 86, "cobol.copy-missing|src/ORDERS.cbl|38");

    [Fact]
    public void CobolFreeMainConfigMatchesItsReadmeOracle() => Check("cobol-free", nodes: 23, edges: 25);
}
