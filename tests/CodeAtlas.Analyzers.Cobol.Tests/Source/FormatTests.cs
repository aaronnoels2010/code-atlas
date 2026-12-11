using System.Diagnostics;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

public sealed class FormatTests
{
    private const string FixedSettings = """{"sourceFormat":"fixed"}""";
    private const string FreeSettings = """{"sourceFormat":"free"}""";

    /// <summary>One fixed-format line: sequence area (6), indicator (col 7), text from col 8.</summary>
    private static string F(string text, char ind = ' ', string seq = "      ") => seq + ind + text;

    private static string Join(params string[] lines) => string.Join("\n", lines);

    private static FormattedSource Run(string source, string? settings, out SourceEnv env, string path = "a.cbl")
    {
        env = new SourceEnv().Add(path, source).Build(settings);
        return env.Format(path);
    }

    private static IReadOnlyList<string> Texts(string source, string? settings = FixedSettings)
    {
        Run(source, settings, out var env);
        using var _ = env;
        return SourceEnv.Texts(env.Format("a.cbl"));
    }

    // ---- fixed columns

    [Fact]
    public void FixedTextStartsAfterTheIndicatorAndKeepsOriginalPositions()
    {
        var f = Run(F("MOVE A TO B.", seq: "000100"), FixedSettings, out var env);
        using var _ = env;
        var line = Assert.Single(f.Lines);
        Assert.Equal("MOVE A TO B.", line.Text);
        Assert.Equal(new SourcePosition("a.cbl", 1, 8), line.Locate(0));
        Assert.Equal(new SourcePosition("a.cbl", 1, 13), line.Locate(5));
    }

    [Fact]
    public void FixedTextPastColumn72IsIgnored()
    {
        var text = F("MOVE A TO B.").PadRight(72) + "ORDERS28";
        Assert.Equal(["MOVE A TO B."], Texts(text));
        var longText = F("MOVE " + new string('X', 80)).Substring(0, 80);
        Assert.Equal(72 - 7, Texts(longText)[0].Length);
    }

    [Fact]
    public void FixedSequenceAreaIsNotText() =>
        Assert.Equal(["PERFORM A."], Texts(F("PERFORM A.", seq: "123456")));

    [Theory]
    [InlineData('*')]
    [InlineData('/')]
    public void FixedCommentLinesAreDropped(char indicator) =>
        Assert.Equal(["MOVE A TO B."], Texts(Join(F("THIS IS A COMMENT CALL 'X'.", indicator), F("MOVE A TO B."))));

    [Fact]
    public void BlankAndShortLinesAreDropped() =>
        Assert.Equal(["MOVE A."], Texts(Join("", "   ", "      ", F("MOVE A."), "")));

    [Fact]
    public void InlineCommentIsCutInFixedFormatToo() =>
        Assert.Equal(["PERFORM INIT-PARA"], Texts(F("PERFORM INIT-PARA *> PERFORM NOWHERE-PARA")));

    [Fact]
    public void InlineCommentMarkerInsideALiteralIsText() =>
        Assert.Equal(["DISPLAY 'A *> B'"], Texts(F("DISPLAY 'A *> B'")));

    [Fact]
    public void DebugLinesAreCommentsByDefault() =>
        Assert.Equal(["OPEN X."], Texts(Join(F("CALL 'DEBUGPGM'", 'D'), F("CALL 'LOWER'", 'd'), F("OPEN X."))));

    [Fact]
    public void DebugLinesAreCodeWhenTheProfileSaysSo() =>
        Assert.Equal(["CALL 'DEBUGPGM'", "OPEN X."],
            Texts(Join(F("CALL 'DEBUGPGM'", 'D'), F("OPEN X.")), """{"sourceFormat":"fixed","debugLines":"code"}"""));

    [Fact]
    public void CustomColumnsComeFromTheProfile()
    {
        // indicator in column 1, text to column 20, nothing in the sequence area
        var settings = """{"sourceFormat":"fixed","fixed":{"sequenceArea":0,"indicatorColumn":1,"areaAEnd":4,"textEnd":20}}""";
        Assert.Equal(["MOVE A TO B ABCDEFG"], Texts(Join(" MOVE A TO B ABCDEFGHIJ", "*COMMENT"), settings));
    }

    [Fact]
    public void TabsExpandBeforeColumnLogicButSpansKeepOriginalColumns()
    {
        var f = Run("\tMOVE A.", FixedSettings, out var env);
        using var _ = env;
        var line = Assert.Single(f.Lines);
        Assert.Equal("MOVE A.", line.Text.TrimStart());
        var at = line.Text.IndexOf('M');
        Assert.Equal(new SourcePosition("a.cbl", 1, 2), line.Locate(at));
    }

    [Fact]
    public void ACommentInTheIndicatorColumnAfterTabsIsStillAComment() =>
        Assert.Equal([" OK."], Texts("      *\tSKIP ME\n\tOK."));

    // ---- continuation

    [Fact]
    public void ContinuedWordJoinsDirectly()
    {
        var f = Run(Join(F("MOVE ABC"), F("   DEF TO X.", '-')), FixedSettings, out var env);
        using var _ = env;
        var line = Assert.Single(f.Lines);
        Assert.Equal("MOVE ABCDEF TO X.", line.Text);
        Assert.Equal(new SourcePosition("a.cbl", 1, 8), line.Locate(0));
        Assert.Equal(new SourcePosition("a.cbl", 1, 15), line.Locate(7));    // the C of ABC
        Assert.Equal(new SourcePosition("a.cbl", 2, 11), line.Locate(8));    // the D of DEF (line 2, col 11)
    }

    [Fact]
    public void ContinuedLiteralKeepsTheTextToColumn72AndContinuesAfterTheQuote()
    {
        var first = F("VALUE 'ABCDEF").PadRight(72);                 // the literal runs to column 72
        var f = Run(Join(first, F("   'GHI'.", '-')), FixedSettings, out var env);
        using var _ = env;
        var line = Assert.Single(f.Lines);
        Assert.Equal("VALUE 'ABCDEF" + new string(' ', 72 - 20) + "GHI'.", line.Text);
        var g = line.Text.IndexOf('G');
        Assert.Equal(new SourcePosition("a.cbl", 2, 12), line.Locate(g));
        Assert.Empty(env.Codes("cobol.literal-unterminated"));
    }

    [Fact]
    public void ContinuedLiteralWithDoubledQuoteInside()
    {
        var first = F("X 'A''B").PadRight(72);
        var line = Assert.Single(Run(Join(first, F("   'C'.", '-')), FixedSettings, out var env).Lines);
        using var _ = env;
        Assert.EndsWith("C'.", line.Text);
        Assert.StartsWith("X 'A''B", line.Text);
    }

    [Fact]
    public void CommentAndBlankLinesBetweenContinuedLinesAreSkipped() =>
        Assert.Equal(["MOVE ABCDEF."], Texts(Join(F("MOVE ABC"), F("COMMENT", '*'), "", F("DEF.", '-'))));

    [Fact]
    public void ContinuationWithNothingBeforeItIsAnOrdinaryLine() =>
        Assert.Equal(["MOVE A."], Texts(F("MOVE A.", '-')));

    [Fact]
    public void ContinuationLineStartsANewLogicalLineAfterANormalLine() =>
        Assert.Equal(["A.", "B."], Texts(Join(F("A."), F("B."))));

    [Fact]
    public void ContinuationInEveryLineOfALongFileStaysLinear()
    {
        var lines = new List<string> { F("MOVE X") };
        for (var i = 0; i < 10_000; i++) lines.Add(F("   AB" + (i % 10), '-'));
        var sw = Stopwatch.StartNew();
        var f = Run(string.Join("\n", lines), FixedSettings, out var env);
        using var _ = env;
        sw.Stop();
        var line = Assert.Single(f.Lines);
        Assert.Equal(6 + 10_000 * 3, line.Text.Length);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(new SourcePosition("a.cbl", 10_001, 13), line.Locate(line.Text.Length - 1));
    }

    [Fact]
    public void LiteralContinuationInEveryLineStaysLinear()
    {
        var lines = new List<string> { F("X '").PadRight(72) };
        for (var i = 0; i < 10_000; i++) lines.Add(F("   'ABC", '-').PadRight(72));
        var sw = Stopwatch.StartNew();
        var f = Run(string.Join("\n", lines), FixedSettings, out var env);
        using var _ = env;
        sw.Stop();
        Assert.Single(f.Lines);
        Assert.True(sw.ElapsedMilliseconds < 3000, $"took {sw.ElapsedMilliseconds} ms");
    }

    // ---- unterminated literal

    [Fact]
    public void UnterminatedLiteralEndsTheLineWithADiagnosticAtTheQuote()
    {
        var f = Run(Join(F("DISPLAY 'OOPS"), F("MOVE A TO B.")), FixedSettings, out var env);
        using var _ = env;
        Assert.Equal(["DISPLAY 'OOPS", "MOVE A TO B."], SourceEnv.Texts(f));
        var d = Assert.Single(env.Codes("cobol.literal-unterminated"));
        Assert.Equal(1, d.Span!.StartLine);
        Assert.Equal(16, d.Span.StartColumn);
        Assert.Equal("a.cbl", d.Span.FilePath);
    }

    [Fact]
    public void UnterminatedLiteralInFreeFormat()
    {
        var f = Run("DISPLAY \"OOPS\nGOBACK.", FreeSettings, out var env);
        using var _ = env;
        Assert.Equal(["DISPLAY \"OOPS", "GOBACK."], SourceEnv.Texts(f));
        Assert.Equal(1, Assert.Single(env.Codes("cobol.literal-unterminated")).Span!.StartLine);
    }

    // ---- free format

    [Fact]
    public void FreeFormatHasNoColumnRules()
    {
        var long80 = "MOVE A TO B " + new string('X', 100) + ".";
        Assert.Equal(["IDENTIFICATION DIVISION.", "    PERFORM X.", long80], Texts(Join("IDENTIFICATION DIVISION.", "    PERFORM X.", long80), FreeSettings));
    }

    [Fact]
    public void FreeFormatCommentsAndInlineComments() =>
        Assert.Equal(["MOVE A TO B.", "GOBACK."],
            Texts(Join("*> a comment line", "MOVE A TO B. *> inline CALL 'X'", "   *> indented comment", "GOBACK."), FreeSettings));

    [Fact]
    public void FreeFormatKeepsPositions()
    {
        var f = Run("*> c\n   PERFORM X.", FreeSettings, out var env);
        using var _ = env;
        var line = Assert.Single(f.Lines);
        Assert.Equal(new SourcePosition("a.cbl", 2, 4), line.Locate(line.Text.IndexOf('P')));
    }

    [Fact]
    public void FreeFormatDirectiveLinesAreNotText() =>
        Assert.Equal(["GOBACK."], Texts(">>SOURCE FORMAT FREE\n  >>SET X\nGOBACK.", FreeSettings));

    [Fact]
    public void SetLinesAreIgnoredWhenTheProfileSaysSo()
    {
        Assert.Equal(["GOBACK."], Texts("$SET SOURCEFORMAT\"FREE\"\ngobback.".Replace("gobback", "GOBACK"), """{"dialect":"microfocus","sourceFormat":"free"}"""));
        Assert.Equal(2, Texts("$SET X\nGOBACK.", FreeSettings).Count);
    }

    [Fact]
    public void FreeFormatDebugLines()
    {
        Assert.Equal(["GOBACK."], Texts(">>D DISPLAY 'DBG'\nGOBACK.", FreeSettings));
        Assert.Equal(["DISPLAY 'DBG'", "GOBACK."], Texts(">>D DISPLAY 'DBG'\nGOBACK.", """{"sourceFormat":"free","debugLines":"code"}"""));
    }

    [Fact]
    public void FixedFormatDirectiveLineIsNotText() =>
        Assert.Equal(["MOVE A."], Texts(Join(F(">>SOURCE FORMAT FIXED"), F("MOVE A.")), FixedSettings));

    // ---- detection

    [Fact]
    public void AutoUsesTheDirectiveAndNotesWhenItDiffersFromTheDefault()
    {
        // the lines look fixed, but the directive says free
        var f = Run(Join(">>SOURCE FORMAT FREE", "       MOVE A TO B. *> c", "IDENTIFICATION DIVISION."), null, out var env);
        using var _ = env;
        Assert.Equal(["       MOVE A TO B.", "IDENTIFICATION DIVISION."], SourceEnv.Texts(f));
        var d = Assert.Single(env.Codes("cobol.format-detected"));
        Assert.Contains("a.cbl", d.Message);
        Assert.Contains("free", d.Message);
        Assert.Equal(1, d.Span!.StartLine);
    }

    [Fact]
    public void AutoDirectiveIsAcceptedInIsForm()
    {
        var f = Run(Join(F(">>SOURCE FORMAT IS FREE"), "GOBACK."), null, out var env);
        using var _ = env;
        Assert.Contains("GOBACK.", SourceEnv.Texts(f));
        Assert.Single(env.Codes("cobol.format-detected"));
    }

    [Fact]
    public void AutoDirectiveFixedGivesNoNoteUnderIbm()
    {
        var f = Run(Join(">>SOURCE FORMAT FIXED", F("MOVE A.")), null, out var env);
        using var _ = env;
        Assert.Equal(["MOVE A."], SourceEnv.Texts(f));
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void ExplicitSourceFormatBeatsTheDirective()
    {
        var src = Join(">>SOURCE FORMAT FREE", F("MOVE A TO B."));
        var f = Run(src, FixedSettings, out var env);
        using var _ = env;
        Assert.Equal(["MOVE A TO B."], SourceEnv.Texts(f));          // read as fixed, the directive line is dropped as a directive
        Assert.Empty(env.Diagnostics);
        var g = Run(Join(">>SOURCE FORMAT FIXED", "   PERFORM X."), FreeSettings, out var env2);
        using var _2 = env2;
        Assert.Equal(["   PERFORM X."], SourceEnv.Texts(g));
        Assert.Empty(env2.Diagnostics);
    }

    [Fact]
    public void AutoHeuristicFindsFreeFormat()
    {
        var f = Run(Join("IDENTIFICATION DIVISION.", "PROGRAM-ID. X.", "PROCEDURE DIVISION.", "    GOBACK."), null, out var env);
        using var _ = env;
        Assert.Equal(["IDENTIFICATION DIVISION.", "PROGRAM-ID. X.", "PROCEDURE DIVISION.", "    GOBACK."], SourceEnv.Texts(f));
        var d = Assert.Single(env.Codes("cobol.format-detected"));
        Assert.Contains("heuristic", d.Message);
    }

    [Fact]
    public void AutoHeuristicFindsFixedFormatWithNoNote()
    {
        var f = Run(Join(F("IDENTIFICATION DIVISION.", seq: "000100"), F("PROGRAM-ID. X.", seq: "000200"), F("COMMENT", '*', "000300"), F("GOBACK.", seq: "000400")), null, out var env);
        using var _ = env;
        Assert.Equal(["IDENTIFICATION DIVISION.", "PROGRAM-ID. X.", "GOBACK."], SourceEnv.Texts(f));
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void AutoHeuristicAllowsSequenceTextInColumns73To80()
    {
        var line = F("GOBACK.").PadRight(72) + "SEQ00001";
        var f = Run(Join(line, line, line), null, out var env);
        using var _ = env;
        Assert.Equal(3, f.Lines.Count);
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void TieGoesToTheProfileDefault()
    {
        var src = Join(F("MOVE A TO B."), "IDENTIFICATION DIVISION.");
        var ibm = Run(src, null, out var env1);
        using var _1 = env1;
        Assert.Equal(["MOVE A TO B."], SourceEnv.Texts(ibm).Take(1));
        Assert.Equal(2, ibm.Lines.Count);
        Assert.Empty(env1.Diagnostics);

        var gnu = Run(src, """{"dialect":"gnucobol"}""", out var env2);
        using var _2 = env2;
        Assert.Equal(["       MOVE A TO B.", "IDENTIFICATION DIVISION."], SourceEnv.Texts(gnu));
        Assert.Empty(env2.Diagnostics);
    }

    [Fact]
    public void BlankFileHasNoNoteAndNoLines()
    {
        var f = Run("\n\n   \n", null, out var env);
        using var _ = env;
        Assert.Empty(f.Lines);
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void OverridePerPathChangesTheFormat()
    {
        var settings = """{"sourceFormat":"free","overrides":[{"paths":["legacy/**"],"sourceFormat":"fixed"}]}""";
        using var env = new SourceEnv().Add("src/N.cbl", "000100 MOVE A.\n").Add("legacy/O.cbl", F("MOVE A.", seq: "000100")).Build(settings);
        Assert.Equal(["000100 MOVE A."], SourceEnv.Texts(env.Format("src/N.cbl")));
        Assert.Equal(["MOVE A."], SourceEnv.Texts(env.Format("legacy/O.cbl")));
    }

    [Fact]
    public void FormatDetectedIsNotRepeatedForTheSameFile()
    {
        using var env = new SourceEnv().Add("a.cbl", "IDENTIFICATION DIVISION.\nGOBACK.").Build();
        env.Format("a.cbl");
        env.Format("a.cbl");
        Assert.Single(env.Codes("cobol.format-detected"));
    }

    [Fact]
    public void SameInputGivesTheSameLogicalLines()
    {
        var src = Join(F("MOVE ABC"), F("DEF.", '-'), F("X", '*'), F("DISPLAY 'A"), F("GOBACK."));
        var a = Texts(src);
        var b = Texts(src);
        Assert.Equal(a, b);
    }

    [Fact]
    public void ControlCharactersInTextDoNotBreakTheFormat() =>
        Assert.Equal(["MOVE '\u0001' TO B."], Texts(F("MOVE '\u0001' TO B.")));
}
