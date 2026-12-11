using System.Text.Json;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Source;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

/// <summary>Read, format and preprocess over the fixtures. The expected values come from the README oracles of the fixtures.</summary>
public sealed class FixtureSourceTests
{
    private static readonly string[] Extensions = [".cbl", ".cpy", ".cob"];

    private sealed class Repo
    {
        public required PhaseContext Context { get; init; }
        public required DiagnosticBag Bag { get; init; }
        public required IReadOnlyList<string> Paths { get; init; }

        public ExpandedSource Expand(string path)
        {
            var profile = Context.Settings.Resolve(path);
            var file = SourcePhases.Read(Context, path, profile)!;
            var formatted = SourcePhases.Format(Context, file, profile);
            return SourcePhases.Preprocess(Context, formatted, profile);
        }

        public IReadOnlyList<Diagnostic> Diagnostics => Bag.ToList();
    }

    private static string FixtureDir(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "fixtures", name))) dir = dir.Parent;
        Assert.NotNull(dir);
        return Path.Combine(dir!.FullName, "fixtures", name);
    }

    private static Repo Open(string fixture, string? settingsJson = "<fixture>")
    {
        var root = FixtureDir(fixture);
        var paths = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .Where(p => Extensions.Contains(Path.GetExtension(p), StringComparer.OrdinalIgnoreCase))
            .OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (settingsJson == "<fixture>") settingsJson = ReadFixtureSection(root);
        var settings = settingsJson is null ? CobolSettings.Empty : Parse(settingsJson);
        var bag = new DiagnosticBag();
        var files = paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(root, p)).Length)).ToList();
        var ctx = new PhaseContext(new WorkOrder(root, files, []), settings, bag, new BudgetTracker(bag), CancellationToken.None);
        return new Repo { Context = ctx, Bag = bag, Paths = paths };
    }

    private static string? ReadFixtureSection(string root)
    {
        var file = Path.Combine(root, ".codeatlas.json");
        if (!File.Exists(file)) return null;
        using var doc = JsonDocument.Parse(File.ReadAllText(file));
        return doc.RootElement.GetProperty("analyzers").GetProperty("cobol").GetRawText();
    }

    private static CobolSettings Parse(string json)
    {
        Assert.True(CobolSettings.TryParse(json, out var s, out var problems), string.Join("; ", problems));
        return s!;
    }

    // ---- cobol-ibm

    /// <summary>
    /// The README of the fixture says the default profile searches copy/ and src/copybooks. The profile table (DialectProfiles.cs) sets
    /// the same default copybookPaths, so the fixture tests state that default explicitly for clarity.
    /// </summary>
    private static Repo OpenIbm() => Open("cobol-ibm", """{"copybookPaths":["copy","src/copybooks"]}""");

    [Fact]
    public void IbmEveryFileReadsFormatsAndExpandsWithExactlyTheOneDocumentedDiagnostic()
    {
        var repo = OpenIbm();
        Assert.Equal(7, repo.Paths.Count);
        foreach (var p in repo.Paths) repo.Expand(p);
        var d = Assert.Single(repo.Diagnostics);
        Assert.Equal("cobol.copy-missing", d.Code);
        Assert.Equal("src/ORDERS.cbl", d.Span!.FilePath);
        Assert.Equal(38, d.Span.StartLine);
        Assert.Contains("NOCOPY1", d.Message);
    }

    [Fact]
    public void IbmCopyFactsOfOrders()
    {
        var repo = OpenIbm();
        var e = repo.Expand("src/ORDERS.cbl");
        Assert.Equal(["ORDREC", "DATES", "CUSTREC", "NOCOPY1"], e.Copies.Select(c => c.Name));
        Assert.Equal(["src/ORDERS.cbl", "copy/ORDREC.cpy", "src/ORDERS.cbl", "src/ORDERS.cbl"], e.Copies.Select(c => c.FromPath));
        Assert.Equal(["copy/ORDREC.cpy", "copy/DATES.cpy", "copy/CUSTREC.cpy", null], e.Copies.Select(c => c.ResolvedPath));
        Assert.Equal(new SourceSpan("src/ORDERS.cbl", 36, 8, 36, 19), e.Copies[0].Span);
        Assert.Equal(new SourceSpan("copy/ORDREC.cpy", 5, 12, 5, 22), e.Copies[1].Span);
        Assert.Equal(new SourceSpan("src/ORDERS.cbl", 37, 8, 37, 51), e.Copies[2].Span);
        Assert.Equal(new SourceSpan("src/ORDERS.cbl", 38, 8, 38, 20), e.Copies[3].Span);
        Assert.Equal(new ReplacingPair(":TAG:", "ORD"), Assert.Single(e.Copies[2].Replacing));
        Assert.Empty(e.Copies[0].Replacing);
        Assert.DoesNotContain(e.Copies, c => c.IsSqlInclude);
    }

    [Fact]
    public void IbmExpandedLinesPointIntoTheCopybooks()
    {
        var e = OpenIbm().Expand("src/ORDERS.cbl");
        var rec = Line(e, "01  ORD-REC.");
        Assert.Equal(new SourcePosition("copy/ORDREC.cpy", 2, 12), rec.Locate(rec.Text.IndexOf("ORD-REC", StringComparison.Ordinal)));
        var yyyy = Line(e, "ORD-YYYY");
        Assert.Equal(new SourcePosition("copy/DATES.cpy", 2, 20), yyyy.Locate(yyyy.Text.IndexOf("ORD-YYYY", StringComparison.Ordinal)));
    }

    [Fact]
    public void IbmReplacingGivesTheReplacedNameWithTheOriginalSpan()
    {
        var e = OpenIbm().Expand("src/ORDERS.cbl");
        var l = Line(e, "ORD-CUST-REC.");
        var at = l.Text.IndexOf("ORD-CUST-REC", StringComparison.Ordinal);
        Assert.Equal(new SourceSpan("copy/CUSTREC.cpy", 2, 12, 2, 26), l.LocateSpan(at, at + "ORD-CUST-REC".Length));
        var id = Line(e, "ORD-CUST-ID");
        var j = id.Text.IndexOf("ORD-CUST-ID", StringComparison.Ordinal);
        Assert.Equal(new SourceSpan("copy/CUSTREC.cpy", 3, 16, 3, 29), id.LocateSpan(j, j + "ORD-CUST-ID".Length));
        Assert.DoesNotContain(e.Lines, x => x.Text.Contains(":TAG:"));
    }

    [Fact]
    public void IbmContinuedLiteralIsOneLogicalLineWithExactPositions()
    {
        var e = OpenIbm().Expand("src/ORDERS.cbl");
        var l = Line(e, "'THIS LITERAL IS LONG AND CONTINUES ON THE NEXT LINE OF SOURCE CODE'.");
        var at = l.Text.IndexOf("SOURCE", StringComparison.Ordinal);
        Assert.Equal(new SourcePosition("src/ORDERS.cbl", 34, 68), l.Locate(at));
        Assert.Equal(new SourcePosition("src/ORDERS.cbl", 35, 13), l.Locate(at + 5));   // the E of the continuation line
    }

    [Fact]
    public void IbmCommentsDebugLinesInlineCommentsAndSequenceTextGiveNoLines()
    {
        var e = OpenIbm().Expand("src/ORDERS.cbl");
        Assert.DoesNotContain(e.Lines, l => l.Text.Contains("NOWHERE-PARA") || l.Text.Contains("DEBUGPGM") || l.Text.Contains("COMMENT LINE"));
        Assert.DoesNotContain(e.Lines, l => l.Text.Contains("ORDERS3"));
        Assert.Contains(e.Lines, l => l.Text.Trim() == "PERFORM INIT-PARA");
        Assert.Contains(e.Lines, l => l.Text.Trim().StartsWith("EXEC SQL INCLUDE SQLINC END-EXEC"));
    }

    [Fact]
    public void IbmEveryLogicalLineStartsInsideTheRepoAndColumnsStayInTheFile()
    {
        var repo = OpenIbm();
        foreach (var path in repo.Paths)
            foreach (var l in repo.Expand(path).Lines)
            {
                var s = l.Start;
                Assert.Contains(s.File, repo.Paths);
                Assert.InRange(s.Column, 1, 80);
            }
    }

    private static LogicalLine Line(ExpandedSource e, string contains) =>
        e.Lines.First(l => l.Text.Contains(contains, StringComparison.Ordinal));

    // ---- cobol-free

    [Fact]
    public void FreeMainConfigGivesTheTwoCopiesAndNoDiagnostics()
    {
        var repo = Open("cobol-free");
        var invoice = repo.Expand("src/INVOICE.cbl");
        var tax = repo.Expand("src/TAXCALC.cbl");
        repo.Expand("legacy/OLDREP.cbl");
        repo.Expand("lib/CUSTDATA.cob");
        repo.Expand("lib/TAXRATES.cob");
        Assert.Empty(repo.Diagnostics);
        var c1 = Assert.Single(invoice.Copies);
        Assert.Equal(("CUSTDATA", "lib/CUSTDATA.cob"), (c1.Name, c1.ResolvedPath));
        Assert.Equal(new SourceSpan("src/INVOICE.cbl", 7, 1, 7, 14), c1.Span);
        var c2 = Assert.Single(tax.Copies);
        Assert.Equal(("TAXRATES", "lib/TAXRATES.cob"), (c2.Name, c2.ResolvedPath));
        Assert.Equal(new SourceSpan("src/TAXCALC.cbl", 6, 1, 6, 14), c2.Span);
        Assert.Contains(invoice.Lines, l => l.Text.Trim().StartsWith("01 CUST-DATA") && l.Start.File == "lib/CUSTDATA.cob");
        Assert.DoesNotContain(tax.Lines, l => l.Text.Contains("GHOSTPGM"));
    }

    [Fact]
    public void FreeMainConfigReadsTheLegacyFileAsFixedAndTheOthersAsFree()
    {
        var repo = Open("cobol-free");
        var legacy = repo.Expand("legacy/OLDREP.cbl");
        Assert.Equal("IDENTIFICATION DIVISION.", legacy.Lines[0].Text);
        Assert.Equal(new SourcePosition("legacy/OLDREP.cbl", 1, 8), legacy.Lines[0].Locate(0));
        Assert.DoesNotContain(legacy.Lines, l => l.Text.Contains("GHOSTPGM") || l.Text.Contains("OLDREP0"));
        var literal = legacy.Lines.First(l => l.Text.Trim().StartsWith("'A LONG LITERAL"));
        Assert.EndsWith("AND ENDS HERE'.", literal.Text);
        var invoice = repo.Expand("src/INVOICE.cbl");
        Assert.Equal("IDENTIFICATION DIVISION.", invoice.Lines[0].Text);        // the directive line is not text
    }

    [Fact]
    public void FreeWithoutConfigNotesTheMissingCopybooksAndTheDetectedFormats()
    {
        var repo = Open("cobol-free", null);
        foreach (var p in repo.Paths) repo.Expand(p);
        var missing = repo.Diagnostics.Where(d => d.Code == "cobol.copy-missing").ToList();
        Assert.Equal([("src/INVOICE.cbl", 7), ("src/TAXCALC.cbl", 6)], missing.Select(d => (d.Span!.FilePath, d.Span.StartLine)).OrderBy(x => x.FilePath, StringComparer.Ordinal));
        var detected = repo.Diagnostics.Where(d => d.Code == "cobol.format-detected").ToList();
        Assert.Contains(detected, d => d.Span!.FilePath == "src/INVOICE.cbl" && d.Message.Contains("directive"));
        Assert.Contains(detected, d => d.Span!.FilePath == "src/TAXCALC.cbl" && d.Message.Contains("heuristic"));
        Assert.DoesNotContain(detected, d => d.Span!.FilePath == "legacy/OLDREP.cbl");
        Assert.DoesNotContain(repo.Expand("src/INVOICE.cbl").Copies, c => c.ResolvedPath is not null);
    }

    [Fact]
    public void FreeAllFixedDegradesWithoutThrowingAndLosesTheCopyStatements()
    {
        var repo = Open("cobol-free", """{"sourceFormat":"fixed"}""");
        foreach (var p in repo.Paths) Assert.NotNull(repo.Expand(p));
        Assert.Empty(repo.Expand("src/INVOICE.cbl").Copies);
        Assert.Empty(repo.Expand("src/TAXCALC.cbl").Copies);
        var main = Open("cobol-free");
        Assert.Equal(main.Expand("legacy/OLDREP.cbl").Lines.Select(l => l.Text), repo.Expand("legacy/OLDREP.cbl").Lines.Select(l => l.Text));
    }

    [Fact]
    public void FreeWithoutOverridesReadsTheLegacyFileDifferently()
    {
        var withOverride = Open("cobol-free").Expand("legacy/OLDREP.cbl");
        var without = Open("cobol-free", """{"sourceFormat":"free","copybookPaths":["lib"],"copybookExtensions":[".cob"]}""").Expand("legacy/OLDREP.cbl");
        Assert.NotEqual(withOverride.Lines.Select(l => l.Text), without.Lines.Select(l => l.Text));
        var invoiceMain = Open("cobol-free").Expand("src/INVOICE.cbl");
        var invoiceC = Open("cobol-free", """{"sourceFormat":"free","copybookPaths":["lib"],"copybookExtensions":[".cob"]}""").Expand("src/INVOICE.cbl");
        Assert.Equal(invoiceMain.Lines.Select(l => l.Text), invoiceC.Lines.Select(l => l.Text));
    }

    [Fact]
    public void FixtureResultsAreIdenticalOnASecondRun()
    {
        static string Dump(Repo r) => string.Join("\n", r.Paths.SelectMany(p => r.Expand(p).Lines.Select(l => l.Text + "@" + l.Locate(0))));
        Assert.Equal(Dump(OpenIbm()), Dump(OpenIbm()));
        Assert.Equal(Dump(Open("cobol-free")), Dump(Open("cobol-free")));
    }
}
