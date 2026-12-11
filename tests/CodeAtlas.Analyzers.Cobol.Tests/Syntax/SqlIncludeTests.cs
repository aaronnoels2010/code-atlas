using CodeAtlas.Analyzers.Cobol.Tests.Source;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary><c>EXEC SQL INCLUDE x END-EXEC</c> through the real phases: a depends_on edge by the one copybook lookup, no expansion.</summary>
public sealed class SqlIncludeTests
{
    private static string Program(params string[] workingStorage) => string.Join("\n",
        ["       IDENTIFICATION DIVISION.", "       PROGRAM-ID. P1.", "       DATA DIVISION.", "       WORKING-STORAGE SECTION.",
         .. workingStorage, "       PROCEDURE DIVISION.", "           STOP RUN.", ""]);

    private const string Include = "           EXEC SQL INCLUDE {0} END-EXEC.";

    private static string Inc(string name) => string.Format(Include, name);

    private static GraphFragment Run(SourceEnv env, string? settings = null)
    {
        var files = env.Paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(env.Root, p)).Length)).ToList();
        var dict = settings is null ? null : new Dictionary<string, string> { ["cobol"] = new CobolAnalyzer().CheckSettings(settings).CanonicalJson! };
        return new CobolAnalyzer().Analyze(new WorkOrder(env.Root, files, [], null, dict));
    }

    private static Edge[] Deps(GraphFragment f) => f.Edges.Where(e => e.Kind == EdgeKinds.DependsOn).ToArray();

    [Fact]
    public void FoundInTheOwnFolder()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLINC"))).Add("src/SQLINC.cpy", "       01 X PIC X.\n");
        var f = Run(env);
        var e = Assert.Single(Deps(f));
        Assert.Equal("file::src/A.cbl", e.From);
        Assert.Equal("file::src/SQLINC.cpy", e.To);
        Assert.Equal(Confidence.Exact, e.Confidence);
        Assert.Equal("SQLINC", e.Facets["cobol.copy"]);
        Assert.Equal(new SourceSpan("src/A.cbl", 5, 12, 5, 44), e.Span);   // the whole EXEC block
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void FoundThroughCopybookPaths()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLINC"))).Add("inc/sub/SQLINC.cpy", "       01 X PIC X.\n");
        var f = Run(env, """{"copybookPaths":["inc/sub"]}""");
        Assert.Equal("file::inc/sub/SQLINC.cpy", Assert.Single(Deps(f)).To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void TheOwnFolderWinsOverCopybookPaths()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("M"))).Add("src/M.cpy", "       01 X PIC X.\n").Add("inc/M.cpy", "       01 X PIC X.\n");
        Assert.Equal("file::src/M.cpy", Assert.Single(Deps(Run(env, """{"copybookPaths":["inc"]}"""))).To);
    }

    [Fact]
    public void ExtensionOrderDecides()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("M"))).Add("src/M.a", "       01 X PIC X.\n").Add("src/M.b", "       01 X PIC X.\n");
        Assert.Equal("file::src/M.b", Assert.Single(Deps(Run(env, """{"copybookExtensions":[".b",".a"]}"""))).To);
    }

    [Fact]
    public void AMissingMemberGivesOneDiagnosticAndNoEdge()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("NOPE")));
        var f = Run(env);
        Assert.Empty(Deps(f));
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("cobol.copy-missing", d.Code);
        Assert.Equal(new SourceSpan("src/A.cbl", 5, 12, 5, 42), d.Span);
        Assert.Contains("NOPE", d.Message);
    }

    [Theory]
    [InlineData("SQLCA")]
    [InlineData("SQLDA")]
    [InlineData("sqlca")]
    public void AMissingSystemIncludeGivesNoDiagnosticAndNoEdge(string name)
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc(name)));
        var f = Run(env);
        Assert.Empty(Deps(f));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void AFoundSystemIncludeStillGivesTheEdge()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLCA"))).Add("src/SQLCA.cpy", "       01 SQLCA-X PIC X.\n");
        var f = Run(env);
        Assert.Equal("file::src/SQLCA.cpy", Assert.Single(Deps(f)).To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void AMissingNonSystemNameStillGivesTheDiagnostic()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLCA2")));
        var f = Run(env);
        Assert.Equal("cobol.copy-missing", Assert.Single(f.Diagnostics).Code);
    }

    [Fact]
    public void ANameInADifferentCaseIsFound()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("sqlinc"))).Add("src/SqlInc.CPY", "       01 X PIC X.\n");
        var f = Run(env);
        var e = Assert.Single(Deps(f));
        Assert.Equal("file::src/SqlInc.CPY", e.To);
        Assert.Equal("SQLINC", e.Facets["cobol.copy"]);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void TheMemberIsNotExpanded()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLINC"))).Add("src/SQLINC.cpy", "       01 FROM-MEMBER PIC X.\n");
        Assert.DoesNotContain(Run(env).Nodes, n => n.Name.Contains("FROM-MEMBER"));
    }

    [Fact]
    public void AnIncludeBesideOtherSqlStatements()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(
                "           EXEC SQL DECLARE T TABLE (C CHAR(1)) END-EXEC.", Inc("SQLINC"), "           EXEC SQL INCLUDE SQLCA END-EXEC.").Replace("STOP RUN.",
                "EXEC SQL SELECT C INTO :X FROM CUSTOMER END-EXEC.\n           STOP RUN."))
            .Add("src/SQLINC.cpy", "       01 X PIC X.\n").Add("src/SQLCA.cpy", "       01 Y PIC X.\n");
        var f = Run(env);
        Assert.Equal(["file::src/SQLCA.cpy", "file::src/SQLINC.cpy"], Deps(f).Select(e => e.To).Order(StringComparer.Ordinal));
        Assert.Contains(f.Edges, e => e.To == "ext::sql:table:CUSTOMER" || e.To.Contains("CUSTOMER"));
    }

    [Fact]
    public void TwoIncludesOfTheSameMemberGiveTwoEdgesWhenTheSpansDiffer()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc("SQLINC"), Inc("SQLINC"))).Add("src/SQLINC.cpy", "       01 X PIC X.\n");
        var edges = Deps(Run(env));
        Assert.Equal(2, edges.Length);
        Assert.NotEqual(edges[0].Span, edges[1].Span);
    }

    [Fact]
    public void AnIncludeInsideACopybookIsReportedOnceWhetherOrNotTheCopybookIsAlsoARootFile()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY CB.")).Add("src/CB.cpy", Inc("NOPE") + "\n").Add("src/OK.cpy", "       01 X PIC X.\n");
        var f = Run(env);
        Assert.Single(f.Diagnostics, d => d.Code == "cobol.copy-missing" && d.Message.Contains("NOPE"));
        Assert.DoesNotContain(Deps(f), e => e.To.Contains("NOPE"));
    }

    [Fact]
    public void AFoundIncludeInsideACopybookGivesOneEdgeFromTheCopybook()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program("           COPY CB.")).Add("src/CB.cpy", Inc("OK") + "\n").Add("src/OK.cpy", "       01 X PIC X.\n");
        var f = Run(env);
        Assert.Equal(["file::src/A.cbl>file::src/CB.cpy", "file::src/CB.cpy>file::src/OK.cpy"], Deps(f).Select(e => e.From + ">" + e.To).Order(StringComparer.Ordinal));
        Assert.Empty(f.Diagnostics);
    }

    [Theory]
    [InlineData("AB\u0001\u0002CD")]
    [InlineData("A‮B\u0000C")]
    public void AHostileNameStaysCleanAndDoesNotThrow(string name)
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc(name)));
        Assert.All(Run(env).Diagnostics, d => Assert.DoesNotContain(d.Message, c => c < ' '));
    }

    [Fact]
    public void AVeryLongNameIsCutInTheDiagnostic()
    {
        using var env = new SourceEnv().Add("src/A.cbl", Program(Inc(new string('X', 5000))));
        var f = Run(env, """{"sourceFormat":"free"}""");
        var d = Assert.Single(f.Diagnostics);
        Assert.True(d.Message.Length <= 2048);
        Assert.Empty(Deps(f));
        Assert.Empty(SchemaValidator.Validate(f));
    }
}
