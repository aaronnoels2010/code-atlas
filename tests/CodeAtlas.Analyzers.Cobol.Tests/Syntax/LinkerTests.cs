using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class LinkerTests
{
    private static LinkedModel Link(out DiagnosticBag diagnostics, params (string Path, string[] Lines)[] files)
    {
        var ctx = SyntaxKit.Context(out diagnostics);
        var parsed = files.Select(f => SyntaxPhases.Parse(ctx, SyntaxPhases.Scan(ctx, SyntaxKit.Source(f.Path, f.Lines), SyntaxKit.Profile), SyntaxKit.Profile)).ToList();
        return SyntaxPhases.Link(ctx, parsed);
    }

    private static LinkedModel Link(params (string Path, string[] Lines)[] files) => Link(out _, files);

    private static (string, string[]) F(string path, string program, params string[] procedure) => (path, SyntaxKit.Program(program, procedure));

    private static Resolution Single<T>(LinkedModel m) where T : Statement => Assert.Single(m.Resolutions, r => r.Statement is T);

    [Fact]
    public void ProgramTableIsSortedByNameThenPath()
    {
        var m = Link(F("b/Z.cbl", "ZED"), F("a/Y.cbl", "ALPHA"), F("c/Y.cbl", "ALPHA"));
        Assert.Equal([("ALPHA", "a/Y.cbl"), ("ALPHA", "c/Y.cbl"), ("ZED", "b/Z.cbl")], m.ProgramTable.Select(e => (e.Name, e.Path)));
    }

    [Fact]
    public void StaticCallToOneProgramInTheRepoIsExact()
    {
        var m = Link(F("src/A.cbl", "A", "P1.", "  CALL 'B'."), F("src/B.cbl", "B", "Q1.", "  EXIT."));
        var r = Single<CallStatement>(m);
        Assert.Equal(Confidence.Exact, r.Confidence);
        Assert.Equal(["cobol::src/B.cbl#B"], r.TargetIds);
        Assert.Equal(("src/A.cbl", "A", null, "P1"), (r.OwnerPath, r.OwnerProgram, r.OwnerSection, r.OwnerParagraph));
    }

    [Fact]
    public void StaticCallIsCaseInsensitive()
    {
        var m = Link(F("src/A.cbl", "A", "P1.", "  CALL 'b'."), F("src/B.cbl", "b"));
        Assert.Equal(["cobol::src/B.cbl#B"], Single<CallStatement>(m).TargetIds);
    }

    [Fact]
    public void StaticCallToNoProgramIsUnresolvedToTheExternalNode()
    {
        var r = Single<CallStatement>(Link(F("src/A.cbl", "A", "P1.", "  CALL 'MISSING1'.")));
        Assert.Equal(Confidence.Unresolved, r.Confidence);
        Assert.Equal(["ext::cobol:program:MISSING1"], r.TargetIds);
    }

    [Fact]
    public void DynamicCallIsAlwaysUnresolvedEvenWhenAProgramHasThatName()
    {
        var m = Link(F("src/A.cbl", "A", "P1.", "  CALL WS-PROG."), F("src/B.cbl", "WS-PROG"));
        var r = Single<CallStatement>(m);
        Assert.Equal(Confidence.Unresolved, r.Confidence);
        Assert.Equal(["ext::cobol:program:WS-PROG"], r.TargetIds);
    }

    [Fact]
    public void CallToSeveralProgramsWithTheSameIdIsHeuristicWithOneEdgeTargetEachAndOneDiagnosticPerCall()
    {
        var m = Link(out var d, F("src/A.cbl", "A", "P1.", "  CALL 'DUP'.", "  CALL 'DUP'."), F("z/B.cbl", "DUP"), F("m/B.cbl", "DUP"), F("a/B.cbl", "DUP"));
        Assert.All(m.Resolutions, r =>
        {
            Assert.Equal(Confidence.Heuristic, r.Confidence);
            Assert.Equal(["cobol::a/B.cbl#DUP", "cobol::m/B.cbl#DUP", "cobol::z/B.cbl#DUP"], r.TargetIds);
        });
        Assert.Equal(2, m.Resolutions.Count);
        var diagnostics = d.ToList().Where(x => x.Code == "cobol.call-ambiguous").ToList();
        Assert.Equal(2, diagnostics.Count);
        Assert.NotNull(diagnostics[0].Span);
    }

    [Fact]
    public void PerformResolvesToParagraphsAndSections()
    {
        var m = Link(F("a.cbl", "A", "MAIN SECTION.", "M1.", "  PERFORM M2.", "  PERFORM DB.", "M2.", "  EXIT.", "DB SECTION.", "D1.", "  EXIT."));
        var rs = m.Resolutions.Where(r => r.Statement is PerformStatement).ToList();
        Assert.Equal(["cobol::a.cbl#A/S:MAIN/P:M2"], rs[0].TargetIds);
        Assert.Equal(["cobol::a.cbl#A/S:DB"], rs[1].TargetIds);
        Assert.All(rs, r => Assert.Equal(Confidence.Exact, r.Confidence));
        Assert.Equal(("MAIN", "M1"), (rs[0].OwnerSection, rs[0].OwnerParagraph));
    }

    [Fact]
    public void PerformOfAParagraphOutsideSectionsAndOfAnUnknownName()
    {
        var m = Link(F("a.cbl", "A", "M1.", "  PERFORM M2.", "  PERFORM NOWHERE.", "M2.", "  EXIT."));
        var r = Assert.Single(m.Resolutions);
        Assert.Equal(["cobol::a.cbl#A/P:M2"], r.TargetIds);
    }

    [Fact]
    public void PerformThruGivesOneTargetPerParagraphInSourceOrder()
    {
        var m = Link(F("a.cbl", "A", "M1.", "  PERFORM S1 THRU S3.", "S1.", "  EXIT.", "S2.", "  EXIT.", "S3.", "  EXIT.", "S4.", "  EXIT."));
        Assert.Equal(["cobol::a.cbl#A/P:S1", "cobol::a.cbl#A/P:S2", "cobol::a.cbl#A/P:S3"], Single<PerformStatement>(m).TargetIds);
    }

    [Fact]
    public void PerformThruOverSectionsGivesTheSections()
    {
        var m = Link(F("a.cbl", "A", "M1.", "  PERFORM X1 THRU X2.", "X1 SECTION.", "P1.", "  EXIT.", "X2 SECTION.", "P2.", "  EXIT."));
        Assert.Equal(["cobol::a.cbl#A/S:X1", "cobol::a.cbl#A/S:X2"], Single<PerformStatement>(m).TargetIds);
    }

    [Fact]
    public void PerformThruWithAMissingOrBackwardsEndGivesTheStartOnly()
    {
        var m = Link(F("a.cbl", "A", "M1.", "  PERFORM S2 THRU S1.", "  PERFORM S1 THRU NOWHERE.", "S1.", "  EXIT.", "S2.", "  EXIT."));
        Assert.All(m.Resolutions, r => Assert.Single(r.TargetIds));
        Assert.Equal(["cobol::a.cbl#A/P:S2"], m.Resolutions[0].TargetIds);
        Assert.Equal(["cobol::a.cbl#A/P:S1"], m.Resolutions[1].TargetIds);
    }

    [Fact]
    public void PerformThruOverMoreThanAThousandParagraphsIsCutWithOneDiagnostic()
    {
        var lines = new List<string> { "M1.", "  PERFORM P1 THRU P1200." };
        for (var i = 1; i <= 1200; i++) { lines.Add($"P{i}."); lines.Add("  EXIT."); }
        var m = Link(out var d, ("a.cbl", SyntaxKit.Program("A", lines.ToArray())));
        var r = Single<PerformStatement>(m);
        Assert.Equal(1000, r.TargetIds.Count);
        Assert.Equal("cobol::a.cbl#A/P:P1", r.TargetIds[0]);
        Assert.Equal("cobol::a.cbl#A/P:P1000", r.TargetIds[^1]);
        Assert.Equal("cobol.perform-range-too-large", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void PerformCyclesDoNotLoopTheLinker()
    {
        var m = Link(F("a.cbl", "A", "A1.", "  PERFORM B1.", "B1.", "  PERFORM A1.", "C1.", "  PERFORM C1.", "  PERFORM A1 THRU C1."));
        Assert.Equal(4, m.Resolutions.Count);
    }

    [Fact]
    public void GoToResolvesEveryKnownTarget()
    {
        var m = Link(F("a.cbl", "A", "A1.", "  GO TO B1 NOWHERE C1 DEPENDING ON X.", "B1.", "  EXIT.", "C1.", "  EXIT."));
        Assert.Equal(["cobol::a.cbl#A/P:B1", "cobol::a.cbl#A/P:C1"], Single<GoToStatement>(m).TargetIds);
    }

    [Fact]
    public void SqlAndCicsResolutions()
    {
        var m = Link(F("src/A.cbl", "A", "A1.", "  EXEC SQL SELECT 1 INTO :X FROM T1 END-EXEC", "  EXEC CICS LINK PROGRAM('B') END-EXEC", "  EXEC CICS LINK PROGRAM('EXTP') END-EXEC",
            "  EXEC CICS LINK PROGRAM(V) END-EXEC", "  EXEC CICS READ FILE('F1') END-EXEC", "  EXEC CICS START TRANSID('T1') END-EXEC", "  EXEC CICS WRITEQ TD QUEUE('Q1') END-EXEC."),
            F("src/B.cbl", "B"));
        var sql = Single<SqlStatement>(m);
        Assert.Equal(["ext::sql:table:T1"], sql.TargetIds);
        Assert.Equal(Confidence.Exact, sql.Confidence);
        var cics = m.Resolutions.Where(r => r.Statement is CicsStatement).ToList();
        Assert.Equal(["cobol::src/B.cbl#B"], cics[0].TargetIds);
        Assert.Equal(["ext::cics:program:EXTP"], cics[1].TargetIds);
        Assert.Equal(Confidence.Exact, cics[1].Confidence);
        Assert.Equal(["ext::cobol:program:V"], cics[2].TargetIds);
        Assert.Equal(Confidence.Unresolved, cics[2].Confidence);
        Assert.Equal(["ext::cics:file:F1"], cics[3].TargetIds);
        Assert.Equal(["ext::cics:transid:T1"], cics[4].TargetIds);
        Assert.Equal(["ext::cics:queue:Q1"], cics[5].TargetIds);
    }

    [Fact]
    public void OwnerIsTheProgramForStatementsOutsideParagraphs()
    {
        var m = Link(F("a.cbl", "A", "  CALL 'X'."));
        var r = Assert.Single(m.Resolutions);
        Assert.Null(r.OwnerParagraph);
        Assert.Null(r.OwnerSection);
    }

    [Fact]
    public void LinkDoesNotDependOnTheOrderOfTheFiles()
    {
        var files = new[]
        {
            F("src/A.cbl", "A", "P1.", "  CALL 'B'.", "  CALL 'DUP'.", "  PERFORM P2.", "P2.", "  EXIT."),
            F("src/B.cbl", "B", "Q1.", "  CALL 'A'."),
            F("x/D.cbl", "DUP"), F("y/D.cbl", "DUP"),
        };
        var forward = Link(out var d1, files);
        var backward = Link(out var d2, files.Reverse().ToArray());
        Assert.Equal(Dump.Of(Describe(forward)), Dump.Of(Describe(backward)));
        Assert.Equal(d1.ToList().Select(x => x.Code), d2.ToList().Select(x => x.Code));
    }

    private static object Describe(LinkedModel m) => new
    {
        Files = m.Files.Select(f => f.Path),
        Table = m.ProgramTable,
        R = m.Resolutions.Select(r => new { r.OwnerPath, r.OwnerProgram, r.OwnerSection, r.OwnerParagraph, r.TargetIds, r.Confidence, r.Statement.Span }),
    };
}
