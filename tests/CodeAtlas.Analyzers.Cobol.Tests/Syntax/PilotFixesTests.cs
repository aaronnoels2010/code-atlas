using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Tests.Source;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>
/// CardDemo pilot fixes (run 20261211-carddemo-pilot-fixes):
/// F1 variable EXEC CICS operands (FILE/QUEUE/TRANSID) give a dynamic external fact, as PROGRAM already did.
/// F2 missing DFH*/CMQ* system copybooks give no cobol.copy-missing in profiles that parse CICS
/// (ibm-enterprise, microfocus); gnucobol has no such prefixes (see DialectProfiles), so a missing
/// DFHBMSCA member there still gives the diagnostic. A member present in the repo always wins.
/// </summary>
public sealed class PilotFixesTests
{
    private const string Main = "cobol::a.cbl#P1/P:MAIN-PARA";

    private static string[] CicsProgram(params string[] procedure) =>
        ["IDENTIFICATION DIVISION.", "PROGRAM-ID. P1.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
         "    01 WS-FILE PIC X(8).", "    01 WS-Q PIC X(8).", "    01 WS-T PIC X(4).", "    01 WS-PGM PIC X(8).",
         "PROCEDURE DIVISION.", "MAIN-PARA.", .. procedure];

    private static string Facets(IReadOnlyDictionary<string, string> f) =>
        string.Join(",", f.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));

    private static Edge Ref(GraphFragment f, string to) =>
        Assert.Single(f.Edges, e => e.Kind == EdgeKinds.References && e.From == Main && e.To == to);

    // ---------- F1: variable CICS operands ----------

    [Fact]
    public void VariableFileOperandGivesDynamicExternalReferencesEdge()
    {
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram("    EXEC CICS READ FILE(WS-FILE) END-EXEC.", "    GOBACK.")));
        var node = SyntaxKit.Node(f, "ext::cics:file:WS-FILE");
        Assert.Equal(NodeKinds.External, node.Kind);
        var e = Ref(f, "ext::cics:file:WS-FILE");
        Assert.Equal(Confidence.Unresolved, e.Confidence);
        Assert.Equal("cobol.cics=read,cobol.cics.dynamic=true", Facets(e.Facets));
    }

    [Fact]
    public void VariableQueueAndTransidOperandsGiveDynamicExternalReferencesEdges()
    {
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram(
            "    EXEC CICS WRITEQ QUEUE(WS-Q) END-EXEC.", "    EXEC CICS START TRANSID(WS-T) END-EXEC.", "    GOBACK.")));
        Assert.Equal(NodeKinds.External, SyntaxKit.Node(f, "ext::cics:queue:WS-Q").Kind);
        Assert.Equal(NodeKinds.External, SyntaxKit.Node(f, "ext::cics:transid:WS-T").Kind);
        var q = Ref(f, "ext::cics:queue:WS-Q");
        Assert.Equal((Confidence.Unresolved, "cobol.cics=writeq,cobol.cics.dynamic=true"), (q.Confidence, Facets(q.Facets)));
        var t = Ref(f, "ext::cics:transid:WS-T");
        Assert.Equal((Confidence.Unresolved, "cobol.cics=start,cobol.cics.dynamic=true"), (t.Confidence, Facets(t.Facets)));
    }

    [Fact]
    public void VariableProgramOperandKeepsItsDynamicCallTreatment()
    {
        // Parity anchor: PROGRAM dynamic is a calls edge, Unresolved, cobol.call=dynamic (unchanged by F1).
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram("    EXEC CICS LINK PROGRAM(WS-PGM) END-EXEC.", "    GOBACK.")));
        var e = Assert.Single(f.Edges, x => x.Kind == EdgeKinds.Calls && x.From == Main);
        Assert.Equal("ext::cobol:program:WS-PGM", e.To);
        Assert.Equal((Confidence.Unresolved, "cobol.call=dynamic"), (e.Confidence, Facets(e.Facets)));
    }

    [Fact]
    public void LiteralFileOperandKeepsExactStaticTreatment()
    {
        // Guard for ParserTests.CicsReferenceVerbs literal facts: output shape is unchanged.
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram("    EXEC CICS READ FILE('MYFILE') END-EXEC.", "    GOBACK.")));
        var e = Ref(f, "ext::cics:file:MYFILE");
        Assert.Equal((Confidence.Exact, "cobol.cics=read"), (e.Confidence, Facets(e.Facets)));
    }

    // ---------- F2: system copybook prefixes through the full analyzer ----------

    private static string Program(params string[] workingStorage) => string.Join("\n",
        ["       IDENTIFICATION DIVISION.", "       PROGRAM-ID. P1.", "       DATA DIVISION.", "       WORKING-STORAGE SECTION.",
         .. workingStorage, "       PROCEDURE DIVISION.", "           STOP RUN.", ""]);

    private static GraphFragment Run(SourceEnv env, string? settings = null)
    {
        var files = env.Paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(env.Root, p)).Length)).ToList();
        var dict = settings is null ? null : new Dictionary<string, string> { ["cobol"] = new CobolAnalyzer().CheckSettings(settings).CanonicalJson! };
        return new CobolAnalyzer().Analyze(new WorkOrder(env.Root, files, [], null, dict));
    }

    private static Edge[] Deps(GraphFragment f) => f.Edges.Where(e => e.Kind == EdgeKinds.DependsOn).ToArray();

    [Theory]
    [InlineData(null, "ibm-enterprise (default)")]
    [InlineData("""{"dialect":"ibm-enterprise","sourceFormat":"fixed"}""", "ibm")]
    [InlineData("""{"dialect":"microfocus","sourceFormat":"fixed"}""", "microfocus")]
    public void MissingSystemPrefixCopiesGiveNoDiagnosticAndNoEdge(string? settings, string _)
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY DFHBMSCA.", "           COPY CMQODV."));
        var f = Run(env, settings);
        Assert.Empty(Deps(f));
        Assert.DoesNotContain(f.Diagnostics, d => d.Code == "cobol.copy-missing");
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void PresentSystemPrefixCopyStillGivesTheDependsOnEdge()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY DFHBMSCA.")).Add("src/DFHBMSCA.cpy", "       01 X PIC X.\n");
        var f = Run(env);
        Assert.Equal("file::src/DFHBMSCA.cpy", Assert.Single(Deps(f)).To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void GnuCobolHasNoSystemPrefixesSoAMissingDfhCopyStillGivesTheDiagnostic()
    {
        // gnucobol execBlocks is SQL only: its toolchain supplies no CICS/MQ copybooks, so DFH*/CMQ*
        // prefixes are not system prefixes there (unlike SQLCA/SQLDA, which are in every profile).
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY DFHBMSCA."));
        var f = Run(env, """{"dialect":"gnucobol","sourceFormat":"fixed"}""");
        Assert.Empty(Deps(f));
        Assert.Contains(f.Diagnostics, d => d.Code == "cobol.copy-missing" && d.Message.Contains("DFHBMSCA"));
    }

    [Fact]
    public void GnuCobolPresentDfhCopyStillResolves()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY DFHBMSCA.")).Add("src/DFHBMSCA.cpy", "       01 X PIC X.\n");
        var f = Run(env, """{"dialect":"gnucobol","sourceFormat":"fixed"}""");
        Assert.Equal("file::src/DFHBMSCA.cpy", Assert.Single(Deps(f)).To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void MissingSystemPrefixSqlIncludeGivesNoDiagnosticAndNoEdge()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           EXEC SQL INCLUDE DFHBMSCA END-EXEC."));
        var f = Run(env);
        Assert.Empty(Deps(f));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void PresentSystemPrefixSqlIncludeStillGivesTheEdge()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           EXEC SQL INCLUDE CMQODV END-EXEC.")).Add("src/CMQODV.cpy", "       01 X PIC X.\n");
        var f = Run(env);
        Assert.Equal("file::src/CMQODV.cpy", Assert.Single(Deps(f)).To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void MissingNonSystemCopyStillGivesTheDiagnostic()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY NOCOPY1."));
        var f = Run(env);
        Assert.Equal("cobol.copy-missing", Assert.Single(f.Diagnostics).Code);
    }

    // ---------- fix round 1: synonyms, browse guard, quoted lower-case member, empty-prefix guard ----------

    [Fact]
    public void BrowseVerbsGiveNoExternalFileFact()
    {
        // Guard: READNEXT/READPREV stay outside the supported CICS verb set (ExecFacts.Cics default case).
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram(
            "    EXEC CICS READNEXT FILE(WS-FILE) END-EXEC.", "    EXEC CICS READPREV FILE(WS-FILE) END-EXEC.", "    GOBACK.")));
        Assert.DoesNotContain(f.Nodes, n => n.Id == "ext::cics:file:WS-FILE");
        Assert.DoesNotContain(f.Edges, e => e.Facets.ContainsKey("cobol.cics"));
        Assert.DoesNotContain(f.Edges, e => e.Kind == EdgeKinds.References && e.From == Main);
    }

    [Fact]
    public void VariableDatasetOperandGivesDynamicExternalReferencesEdge()
    {
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram("    EXEC CICS READ DATASET(WS-FILE) END-EXEC.", "    GOBACK.")));
        Assert.Equal(NodeKinds.External, SyntaxKit.Node(f, "ext::cics:file:WS-FILE").Kind);
        var e = Ref(f, "ext::cics:file:WS-FILE");
        Assert.Equal((Confidence.Unresolved, "cobol.cics=read,cobol.cics.dynamic=true"), (e.Confidence, Facets(e.Facets)));
    }

    [Fact]
    public void VariableQnameOperandGivesDynamicExternalReferencesEdge()
    {
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", CicsProgram("    EXEC CICS WRITEQ QNAME(WS-Q) END-EXEC.", "    GOBACK.")));
        Assert.Equal(NodeKinds.External, SyntaxKit.Node(f, "ext::cics:queue:WS-Q").Kind);
        var e = Ref(f, "ext::cics:queue:WS-Q");
        Assert.Equal((Confidence.Unresolved, "cobol.cics=writeq,cobol.cics.dynamic=true"), (e.Confidence, Facets(e.Facets)));
    }

    [Fact]
    public void QuotedLowercaseSystemCopyGivesNoDiagnosticAndNoEdge()
    {
        // CopyStatements unquotes the literal member; the preprocessor upper-cases it before the system check.
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY \"dfhbmsca\"."));
        var f = Run(env);
        Assert.Empty(Deps(f));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void AnEmptySystemPrefixMatchesNothing()
    {
        var p = DialectProfiles.Get("ibm-enterprise") with { SystemIncludePrefixes = [""] };
        Assert.False(p.IsSystemInclude("ANYTHING"));
        Assert.False(p.IsSystemInclude("DFHBMSCA"));
        Assert.True(p.IsSystemInclude("SQLCA"));
    }
}
