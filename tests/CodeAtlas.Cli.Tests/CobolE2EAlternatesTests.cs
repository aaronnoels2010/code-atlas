using System.Text.Json.Nodes;

namespace CodeAtlas.Cli.Tests;

/// <summary>The same free-format source under the configs of `fixtures/cobol-free/README.md` section 0b: MAIN, A (no config), B (fixed), C (no overrides).</summary>
public class CobolE2EAlternatesTests
{
    private const string FixedConfig = """{"analyzers":{"cobol":{"sourceFormat":"fixed"}}}""";

    private static string WithoutOverrides()
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(CobolE2ESupport.Fixture("cobol-free"), ".codeatlas.json")))!;
        node["analyzers"]!["cobol"]!.AsObject().Remove("overrides");
        return node.ToJsonString();
    }

    private static readonly CobolReadmeOracle Main = CobolReadmeOracle.Read("cobol-free");
    private static bool Legacy(string key) => key.Contains("legacy/", StringComparison.Ordinal);
    private static IEnumerable<string> Keys(CobolScan s) => s.CobolNodes.Select(CobolE2ESupport.NodeKey).Concat(s.CobolEdges.Select(CobolE2ESupport.EdgeKey));
    private static readonly string[] AllFiles =
        ["file::src/INVOICE.cbl", "file::src/TAXCALC.cbl", "file::legacy/OLDREP.cbl", "file::lib/CUSTDATA.cob", "file::lib/TAXRATES.cob"];

    /// <summary>The facts of the files other than legacy/: nodes and edges that do not involve it, plus the external nodes that those edges point to
    /// (an external node has no path: one that only legacy/ points to, such as GHOSTPGM when legacy/ is read as free, belongs to legacy/).</summary>
    private static HashSet<string> NonLegacy(IEnumerable<string> nodes, IEnumerable<string> edges)
    {
        var keptEdges = edges.Where(e => !Legacy(e)).ToList();
        var targets = keptEdges.Select(e => e.Split('|')[1]).ToHashSet(StringComparer.Ordinal);
        var keptNodes = nodes.Where(n => !Legacy(n) && (!n.StartsWith("ext::", StringComparison.Ordinal) || targets.Contains(n.Split('|')[0])));
        return keptNodes.Concat(keptEdges).ToHashSet(StringComparer.Ordinal);
    }

    private static async Task<CobolScan> ScanConfig(string? config)
    {
        var scan = await CobolE2ESupport.Scan(CobolE2ESupport.CopyWithConfig("cobol-free", config));
        Assert.True(scan.Code == 0, scan.Err);
        Assert.DoesNotContain(scan.Graph.Diagnostics, d => d.Code.StartsWith("isolation.", StringComparison.Ordinal));
        return scan;
    }

    [Fact]
    public async Task A_no_config_finds_the_formats_but_not_the_copybooks_or_the_timeout_paragraph()
    {
        var a = await ScanConfig(null);
        var ids = a.CobolNodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var keys = Keys(a).ToHashSet(StringComparer.Ordinal);

        // MUST be present: programs, the 5 file nodes, paragraphs except TIMEOUT, three data items, four edges exactly as in MAIN.
        foreach (var id in AllFiles) Assert.Contains(id, ids);
        foreach (var node in Main.Nodes.Where(n => n.Contains("|callable|", StringComparison.Ordinal) && !n.StartsWith("cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT|", StringComparison.Ordinal)))
            Assert.Contains(node, keys);
        foreach (var node in Main.Nodes.Where(n => n.StartsWith("cobol::src/INVOICE.cbl#INVOICE/D:WS-TOTAL|", StringComparison.Ordinal)
                     || n.StartsWith("cobol::src/TAXCALC.cbl#TAXCALC/D:LS-AMOUNT|", StringComparison.Ordinal)
                     || n.StartsWith("cobol::legacy/OLDREP.cbl#OLDREP/D:WS-LINE|", StringComparison.Ordinal)))
            Assert.Contains(node, keys);
        foreach (var (from, to) in new[] { ("INVOICE/P:MAIN-PARA|cobol::src/TAXCALC.cbl#TAXCALC|", ""), ("INVOICE/P:MAIN-PARA|cobol::src/INVOICE.cbl#INVOICE/P:DONE-PARA|", ""),
                     ("TAXCALC/P:CALC-PARA|cobol::src/TAXCALC.cbl#TAXCALC/P:ROUND-PARA|", ""), ("OLDREP/P:REPORT-PARA|cobol::src/INVOICE.cbl#INVOICE|", "") })
        {
            var expected = Main.Edges.Single(e => e.Contains(from, StringComparison.Ordinal));
            Assert.Contains(expected, keys);
            _ = to;
        }

        // Diagnostics: copy-missing at INVOICE line 7 and TAXCALC line 6; format-detected for INVOICE (directive) and TAXCALC (heuristic), none for OLDREP.
        var diagnostics = a.CobolDiagnostics.Select(CobolE2ESupport.DiagnosticKey).ToList();
        Assert.Contains("cobol.copy-missing|src/INVOICE.cbl|7", diagnostics);
        Assert.Contains("cobol.copy-missing|src/TAXCALC.cbl|6", diagnostics);
        Assert.Contains(a.CobolDiagnostics, d => d.Code == "cobol.format-detected" && d.Span?.FilePath == "src/INVOICE.cbl");
        Assert.Contains(a.CobolDiagnostics, d => d.Code == "cobol.format-detected" && d.Span?.FilePath == "src/TAXCALC.cbl");
        Assert.DoesNotContain(a.CobolDiagnostics, d => d.Code == "cobol.format-detected" && d.Span?.FilePath == "legacy/OLDREP.cbl");

        // MUST be absent.
        Assert.DoesNotContain(a.CobolEdges, e => e.Kind == "depends_on" && e.To.StartsWith("file::lib/", StringComparison.Ordinal));
        foreach (var name in new[] { "CUST-DATA", "CUST-ID", "CUST-NAME", "TAX-RATES", "TAX-RATE" })
            Assert.DoesNotContain(a.CobolNodes, n => n.Kind == "field" && n.Name == name);
        Assert.DoesNotContain("cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT", ids);
        Assert.DoesNotContain(a.CobolEdges, e => e.To == "cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT");
        Assert.DoesNotContain(a.CobolEdges, e => e.Kind == "calls" && e.From == "cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT");
    }

    [Fact]
    public async Task B_sourceFormat_fixed_degrades_the_free_files_and_keeps_legacy_exact()
    {
        var b = await ScanConfig(FixedConfig);
        var ids = b.CobolNodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var keys = Keys(b).ToHashSet(StringComparer.Ordinal);

        foreach (var id in AllFiles) Assert.Contains(id, ids);
        // Every fact of legacy/OLDREP.cbl exactly as in MAIN (nodes, and edges that start in it or in its file).
        var legacyNodes = Main.Nodes.Where(Legacy).ToList();
        var legacyEdges = Main.Edges.Where(e => e.Split('|')[0].Contains("legacy/", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(legacyNodes);
        Assert.NotEmpty(legacyEdges);
        // README difference (oracle imprecision, not an analyzer defect): with `fixed` for every file INVOICE.cbl no longer parses as a program, so the
        // CALL of REPORT-PARA cannot resolve to it. The README says "exactly as in MAIN"; the only possible fact is the same edge to the external program,
        // Unresolved, with the same span and facet. Every other legacy fact is exact.
        const string callToInvoice = "cobol::legacy/OLDREP.cbl#OLDREP/P:REPORT-PARA|cobol::src/INVOICE.cbl#INVOICE|calls|Exact|cobol.call=static|legacy/OLDREP.cbl:12:12-12:26";
        const string callToExternal = "cobol::legacy/OLDREP.cbl#OLDREP/P:REPORT-PARA|ext::cobol:program:INVOICE|calls|Unresolved|cobol.call=static|legacy/OLDREP.cbl:12:12-12:26";
        Assert.Contains(callToInvoice, legacyEdges);
        foreach (var k in legacyNodes.Concat(legacyEdges.Where(e => e != callToInvoice))) Assert.Contains(k, keys);
        Assert.Contains(callToExternal, keys);

        // Absent: PERFORM and CALL starting in column 5 and COPY starting in column 1 lose their facts.
        Assert.DoesNotContain(b.CobolEdges, e => e.Kind == "calls" && e.From.EndsWith("P:CALC-PARA", StringComparison.Ordinal) && e.To.EndsWith("P:ROUND-PARA", StringComparison.Ordinal));
        Assert.DoesNotContain(b.CobolEdges, e => e.Kind == "calls" && e.From.EndsWith("P:MAIN-PARA", StringComparison.Ordinal) && e.To == "cobol::src/TAXCALC.cbl#TAXCALC");
        Assert.DoesNotContain(b.CobolEdges, e => e.Kind == "depends_on" && e.To.StartsWith("file::lib/", StringComparison.Ordinal));

        // The full MAIN fact set of the two free files is not reproduced.
        var mainFree = Main.Nodes.Concat(Main.Edges).Where(k => !Legacy(k)).ToHashSet(StringComparer.Ordinal);
        var bFree = keys.Where(k => !Legacy(k)).ToHashSet(StringComparer.Ordinal);
        Assert.False(mainFree.SetEquals(bFree));
    }

    [Fact]
    public async Task C_without_overrides_keeps_the_other_four_files_and_changes_legacy()
    {
        var c = await ScanConfig(WithoutOverrides());
        var keys = Keys(c).ToHashSet(StringComparer.Ordinal);
        foreach (var id in AllFiles) Assert.Contains(id, c.CobolNodes.Select(n => n.Id));

        // Identical to MAIN for src/* and lib/* (every fact that does not involve legacy/), and no diagnostic from them (MAIN has none).
        var mainOthers = NonLegacy(Main.Nodes, Main.Edges);
        var actualOthers = NonLegacy(c.CobolNodes.Select(CobolE2ESupport.NodeKey), c.CobolEdges.Select(CobolE2ESupport.EdgeKey));
        Assert.True(mainOthers.SetEquals(actualOthers), CobolE2ESupport.Diff(mainOthers, actualOthers));
        Assert.DoesNotContain(c.CobolDiagnostics, d => d.Span?.FilePath != "legacy/OLDREP.cbl");

        // The facts and diagnostics whose origin is legacy/OLDREP.cbl differ from MAIN.
        var legacyActual = keys.Where(Legacy).Concat(c.CobolDiagnostics.Where(d => d.Span?.FilePath == "legacy/OLDREP.cbl").Select(CobolE2ESupport.DiagnosticKey)).ToHashSet(StringComparer.Ordinal);
        var legacyExpected = Main.Nodes.Concat(Main.Edges).Where(Legacy).ToHashSet(StringComparer.Ordinal);
        Assert.False(legacyExpected.SetEquals(legacyActual));
    }

    [Fact]
    public async Task The_four_configs_give_four_different_snapshot_ids()
    {
        var main = await ScanConfig(File.ReadAllText(Path.Combine(CobolE2ESupport.Fixture("cobol-free"), ".codeatlas.json")));
        var a = await ScanConfig(null);
        var b = await ScanConfig(FixedConfig);
        var c = await ScanConfig(WithoutOverrides());
        var ids = new[] { main.Id, a.Id, b.Id, c.Id };
        Assert.All(ids, id => Assert.Matches("^[0-9a-f]{64}$", id));
        Assert.Equal(4, ids.Distinct().Count());
    }
}
