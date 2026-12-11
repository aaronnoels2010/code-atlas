using System.Diagnostics;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

public sealed class PreprocessTests
{
    private const string Free = """{"sourceFormat":"free"}""";

    private static string Join(params string[] lines) => string.Join("\n", lines);

    private static SourceEnv Repo(string? settings, params (string Path, string Text)[] files)
    {
        var env = new SourceEnv();
        foreach (var (path, text) in files) env.Add(path, text);
        return env.Build(settings);
    }

    private static string[] Lines(ExpandedSource s) => s.Lines.Select(l => l.Text.TrimEnd()).ToArray();

    // ---- plain

    [Fact]
    public void LinesWithoutCopyPassThrough()
    {
        using var env = Repo(Free, ("src/M.cbl", "A.\nB.\n"));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(["A.", "B."], Lines(e));
        Assert.Empty(e.Copies);
        Assert.Equal("src/M.cbl", e.Path);
    }

    [Fact]
    public void CopyIsExpandedFromTheFolderOfTheIncludingFile()
    {
        using var env = Repo(Free, ("src/M.cbl", "A.\nCOPY CB.\nB."), ("src/CB.cpy", "X.\nY."));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(["A.", "X.", "Y.", "B."], Lines(e));
        var c = Assert.Single(e.Copies);
        Assert.Equal("CB", c.Name);
        Assert.Equal("src/M.cbl", c.FromPath);
        Assert.Equal("src/CB.cpy", c.ResolvedPath);
        Assert.False(c.IsSqlInclude);
        Assert.Equal(new SourceSpan("src/M.cbl", 2, 1, 2, 8), c.Span);
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void ExpandedLinesKeepTheirOriginAndSkipTheCopyStatement()
    {
        using var env = Repo(Free, ("src/M.cbl", "A.\nCOPY CB.\nB."), ("src/CB.cpy", "X.\n  Y."));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(new SourcePosition("src/M.cbl", 1, 1), e.Lines[0].Locate(0));
        Assert.Equal(new SourcePosition("src/CB.cpy", 1, 1), e.Lines[1].Locate(0));
        Assert.Equal(new SourcePosition("src/CB.cpy", 2, 3), e.Lines[2].Locate(e.Lines[2].Text.IndexOf('Y')));
        Assert.Equal(new SourcePosition("src/M.cbl", 3, 1), e.Lines[3].Locate(0));
    }

    [Fact]
    public void CopyAcceptsLowerCaseAndOfLibrary()
    {
        using var env = Repo(Free, ("M.cbl", "copy cb of lib.\nZ."), ("CB.cpy", "X."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["X.", "Z."], Lines(e));
        Assert.Equal("CB", Assert.Single(e.Copies).Name);
    }

    [Fact]
    public void CopyNameAsLiteral()
    {
        using var env = Repo(Free, ("M.cbl", "COPY 'CB'.\nZ."), ("CB.cpy", "X."));
        Assert.Equal(["X.", "Z."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void CopyWordsInsideOtherWordsOrLiteralsAreNotStatements()
    {
        using var env = Repo(Free, ("M.cbl", Join("MOVE COPY-FLAG TO MY-COPY.", "DISPLAY 'COPY CB.'.", "COPYRIGHT.")), ("CB.cpy", "X."));
        var e = env.Expand("M.cbl");
        Assert.Equal(3, e.Lines.Count);
        Assert.Empty(e.Copies);
    }

    [Fact]
    public void CopyInTheMiddleOfALineSplitsTheLine()
    {
        using var env = Repo(Free, ("M.cbl", "01 A. COPY CB. 02 B."), ("CB.cpy", "X."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["01 A.", "X.", "02 B."], Lines(e));
        Assert.Equal(new SourcePosition("M.cbl", 1, 16), e.Lines[2].Locate(e.Lines[2].Text.IndexOf('0')));
        Assert.Equal(new SourceSpan("M.cbl", 1, 7, 1, 14), e.Copies[0].Span);
    }

    [Fact]
    public void CopyStatementOnSeveralLinesHasAMultiLineSpan()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB\n    OF LIB\n    .\nZ."), ("CB.cpy", "X."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["X.", "Z."], Lines(e));
        Assert.Equal(new SourceSpan("M.cbl", 1, 1, 2, 11), e.Copies[0].Span);
    }

    [Fact]
    public void CopyWithoutAFinalPeriodAtTheEndOfTheFile()
    {
        using var env = Repo(Free, ("M.cbl", "A.\nCOPY CB"), ("CB.cpy", "X."));
        Assert.Equal(["A.", "X."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void CopyWithoutANameIsASyntaxNote()
    {
        using var env = Repo(Free, ("M.cbl", "A.\nCOPY.\nB."));
        Assert.Equal(["A.", "B."], Lines(env.Expand("M.cbl")));
        Assert.Single(env.Codes("cobol.syntax"));
    }

    [Fact]
    public void SqlIncludeIsNotExpandedAndNotRecorded()
    {
        using var env = Repo(Free, ("M.cbl", "EXEC SQL INCLUDE SQLINC END-EXEC.\nB."), ("SQLINC.cpy", "X."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["EXEC SQL INCLUDE SQLINC END-EXEC.", "B."], Lines(e));
        Assert.Empty(e.Copies);
    }

    // ---- lookup

    [Fact]
    public void CopyIsFoundThroughCopybookPaths()
    {
        using var env = Repo("""{"sourceFormat":"free","copybookPaths":["lib","copy"]}""", ("src/M.cbl", "COPY CB."), ("copy/CB.cpy", "FROMCOPY."));
        Assert.Equal(["FROMCOPY."], Lines(env.Expand("src/M.cbl")));
    }

    [Fact]
    public void TheIncludingFolderComesBeforeCopybookPathsAndPathsKeepTheirOrder()
    {
        using var env = Repo("""{"sourceFormat":"free","copybookPaths":["lib","copy"]}""",
            ("src/M.cbl", "COPY CB.\nCOPY DD."), ("src/CB.cpy", "OWN."), ("lib/CB.cpy", "LIB."), ("copy/DD.cpy", "COPYDIR."), ("lib/DD.cpy", "LIBDD."));
        Assert.Equal(["OWN.", "LIBDD."], Lines(env.Expand("src/M.cbl")));
    }

    [Fact]
    public void ExtensionsAreTriedInOrder()
    {
        var files = new[] { ("M.cbl", "COPY CB."), ("CB.cbl", "CBL."), ("CB.cpy", "CPY."), ("CB", "BARE.") };
        using (var a = Repo("""{"sourceFormat":"free","copybookExtensions":[".cpy",".cbl"]}""", files))
            Assert.Equal(["CPY."], Lines(a.Expand("M.cbl")));
        using (var b = Repo("""{"sourceFormat":"free","copybookExtensions":[".cbl",".cpy"]}""", files))
            Assert.Equal(["CBL."], Lines(b.Expand("M.cbl")));
        using (var c = Repo("""{"sourceFormat":"free","copybookExtensions":["",".cpy"]}""", files))
            Assert.Equal(["BARE."], Lines(c.Expand("M.cbl")));
    }

    [Fact]
    public void DefaultExtensionsFindCopyCpyCblAndBareNames()
    {
        using var env = Repo(Free, ("M.cbl", "COPY A1.\nCOPY A2.\nCOPY A3.\nCOPY A4."), ("A1.cpy", "1."), ("A2.copy", "2."), ("A3.cbl", "3."), ("A4", "4."));
        Assert.Equal(["1.", "2.", "3.", "4."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void FileNameMatchIgnoresCase()
    {
        using var env = Repo(Free, ("src/M.cbl", "COPY cb.\n"), ("src/Cb.CPY", "X."));
        Assert.Equal(["X."], Lines(env.Expand("src/M.cbl")));
    }

    [Fact]
    public void NamesThatDifferOnlyByCaseTakeTheFirstInOrdinalOrderWithANote()
    {
        using var env = Repo(Free, ("src/M.cbl", "COPY CB."), ("src/Cb.cpy", "LOWER."), ("src/CB.cpy", "UPPER."));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(["UPPER."], Lines(e));
        Assert.Equal("src/CB.cpy", e.Copies[0].ResolvedPath);
        var d = Assert.Single(env.Codes("cobol.copy-ambiguous"));
        Assert.Equal(1, d.Span!.StartLine);
    }

    [Fact]
    public void FilesOutsideTheWorkOrderAreNeverUsed()
    {
        var env = new SourceEnv().Add("src/M.cbl", "COPY SECRET.");
        File.WriteAllText(Path.Combine(env.Root, "src", "SECRET.cpy"), "LEAK.");
        using var _ = env.Build(Free);
        var e = env.Expand("src/M.cbl");
        Assert.Empty(e.Lines);
        Assert.Single(env.Codes("cobol.copy-missing"));
    }

    [Fact]
    public void HostileCopyNamesFindNothing()
    {
        using var env = Repo(Free, ("src/M.cbl", "COPY ../../etc/passwd.\nCOPY /abs/path.\nCOPY a\\b."), ("etc/passwd.cpy", "LEAK."));
        var e = env.Expand("src/M.cbl");
        Assert.Empty(e.Lines);
        Assert.Equal(3, env.Codes("cobol.copy-missing").Count());
        Assert.DoesNotContain(env.Diagnostics, d => d.Message.Contains(env.Root));
    }

    [Fact]
    public void CopybookUsesTheProfileOfItsOwnPath()
    {
        var settings = """{"sourceFormat":"free","copybookPaths":["copy"],"overrides":[{"paths":["copy/**"],"sourceFormat":"fixed"}]}""";
        using var env = Repo(settings, ("src/M.cbl", "COPY CB.\nZ."), ("copy/CB.cpy", "000100 01  REC.   *> inline\n000200* comment\n000300     05  F PIC X."));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(["01  REC.", "    05  F PIC X.", "Z."], Lines(e));
        Assert.Equal(new SourcePosition("copy/CB.cpy", 3, 8), e.Lines[1].Locate(0));
    }

    // ---- missing, cycle, depth, budgets

    [Fact]
    public void MissingCopyIsANoteWithTheStatementPositionAndStaysAsAReference()
    {
        using var env = Repo(Free, ("src/M.cbl", "A.\n   COPY NOCOPY1.\nB."));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(["A.", "B."], Lines(e));
        var c = Assert.Single(e.Copies);
        Assert.Equal("NOCOPY1", c.Name);
        Assert.Null(c.ResolvedPath);
        Assert.Equal(new SourceSpan("src/M.cbl", 2, 4, 2, 16), c.Span);
        var d = Assert.Single(env.Codes("cobol.copy-missing"));
        Assert.Contains("NOCOPY1", d.Message);
        Assert.Equal(2, d.Span!.StartLine);
        Assert.Equal("src/M.cbl", d.Span.FilePath);
    }

    [Fact]
    public void CycleIsStoppedWithOneNote()
    {
        using var env = Repo(Free, ("M.cbl", "A.\nCOPY C1.\nB."), ("C1.cpy", "ONE.\nCOPY C2."), ("C2.cpy", "TWO.\nCOPY C1."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["A.", "ONE.", "TWO.", "B."], Lines(e));
        var d = Assert.Single(env.Codes("cobol.copy-cycle"));
        Assert.Equal("C2.cpy", d.Span!.FilePath);
        Assert.Equal(2, d.Span.StartLine);
    }

    [Fact]
    public void SelfCycleAndCopyOfTheRootFile()
    {
        using var env = Repo(Free, ("M.cbl", "COPY M.\nCOPY S."), ("S.cpy", "S.\nCOPY S."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["S."], Lines(e));
        Assert.Equal(2, env.Codes("cobol.copy-cycle").Count());
    }

    [Fact]
    public void SameCopybookTwiceInARowIsNotACycle()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB.\nCOPY CB."), ("CB.cpy", "X."));
        Assert.Equal(["X.", "X."], Lines(env.Expand("M.cbl")));
        Assert.Empty(env.Diagnostics);
    }

    private static SourceEnv Chain(int length)
    {
        var env = new SourceEnv().Add("M.cbl", "COPY C1.");
        for (var i = 1; i <= length; i++) env.Add($"C{i}.cpy", $"L{i}.\n" + (i < length ? $"COPY C{i + 1}." : "END."));
        return env.Build(Free);
    }

    [Fact]
    public void DepthSixteenIsAllowed()
    {
        using var env = Chain(16);
        var e = env.Expand("M.cbl");
        Assert.Equal(17, e.Lines.Count);
        Assert.Empty(env.Codes("cobol.copy-too-deep"));
    }

    [Fact]
    public void DepthSeventeenIsStoppedWithOneNote()
    {
        using var env = Chain(40);
        var e = env.Expand("M.cbl");
        Assert.Equal(16, e.Lines.Count);                       // L1..L16, nothing from C17
        Assert.Equal("L16.", e.Lines[^1].Text);
        var d = Assert.Single(env.Codes("cobol.copy-too-deep"));
        Assert.Contains("C17.cpy", d.Message);
    }

    [Fact]
    public void CopiesPerFileBudgetGivesAPartialResult()
    {
        var limits = BudgetLimits.Default with { CopiesPerFile = 3 };
        var env = new SourceEnv().Add("M.cbl", string.Join("\n", Enumerable.Repeat("COPY CB.", 6)) + "\nTAIL.").Add("CB.cpy", "X.").Build(Free, limits);
        using var _ = env;
        var e = env.Expand("M.cbl");
        Assert.Equal(["X.", "X.", "X."], Lines(e));
        Assert.Single(env.Codes("cobol.expansion-too-large"));
    }

    [Fact]
    public void LogicalLineBudgetGivesAPartialResult()
    {
        var limits = BudgetLimits.Default with { LogicalLines = 10 };
        var env = new SourceEnv().Add("M.cbl", string.Join("\n", Enumerable.Repeat("COPY CB.", 6))).Add("CB.cpy", "1.\n2.\n3.\n4.").Build(Free, limits);
        using var _ = env;
        var e = env.Expand("M.cbl");
        Assert.Equal(10, e.Lines.Count);
        Assert.Single(env.Codes("cobol.expansion-too-large"));
    }

    [Fact]
    public void ExpansionBombIsBoundedAndFast()
    {
        // every copybook copies the next one twice: 2^15 copies at the bottom
        var env = new SourceEnv().Add("M.cbl", "COPY B1.");
        for (var i = 1; i <= 15; i++) env.Add($"B{i}.cpy", i < 15 ? $"COPY B{i + 1}.\nCOPY B{i + 1}." : "LEAF.");
        env.Build(Free);
        using var _ = env;
        var sw = Stopwatch.StartNew();
        var e = env.Expand("M.cbl");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.True(e.Lines.Count <= 10_000);
        Assert.Single(env.Codes("cobol.expansion-too-large"));
    }

    [Fact]
    public void UnreadableCopybookIsReferencedButNotExpanded()
    {
        var env = new SourceEnv().Add("M.cbl", "COPY CB.\nZ.").AddBytes("CB.cpy", new byte[100]).Build(Free);
        using var _ = env;
        var e = env.Expand("M.cbl");
        Assert.Equal(["Z."], Lines(e));
        Assert.Equal("CB.cpy", e.Copies[0].ResolvedPath);
        Assert.Single(env.Codes("cobol.file-binary"));
        Assert.Empty(env.Codes("cobol.copy-missing"));
    }

    // ---- REPLACING

    private const string Tag = "COPY CB REPLACING ==:TAG:== BY ==ORD==.";

    [Fact]
    public void ReplacingIsAppliedAndTheSpanKeepsTheOriginalWidth()
    {
        using var env = Repo(Free, ("M.cbl", Tag), ("CB.cpy", "01  :TAG:-REC.\n    05  :TAG:-ID PIC 9."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["01  ORD-REC.", "    05  ORD-ID PIC 9."], Lines(e));
        var l = e.Lines[0];
        Assert.Equal(new SourceSpan("CB.cpy", 1, 5, 1, 14), l.LocateSpan(l.Text.IndexOf("ORD-REC", StringComparison.Ordinal), l.Text.IndexOf("ORD-REC", StringComparison.Ordinal) + 7));
        var pair = Assert.Single(e.Copies[0].Replacing);
        Assert.Equal(new ReplacingPair(":TAG:", "ORD"), pair);
    }

    [Fact]
    public void ReplacingIsCaseInsensitiveAndTakesSeveralPairsAcrossLines()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB\n  REPLACING ==aa== BY ==X==\n            ==BB== BY ==Y==\n  ."), ("CB.cpy", "AA BB aa Bb."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["X Y X Y."], Lines(e));
        Assert.Equal(2, e.Copies[0].Replacing.Count);
        Assert.Equal(new SourceSpan("M.cbl", 1, 1, 3, 28), e.Copies[0].Span);
    }

    [Fact]
    public void ReplacingToNothing()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB REPLACING ==:T:== BY ====."), ("CB.cpy", "A:T:B."));
        Assert.Equal(["AB."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void ReplacingOffOnlyRecordsThePairs()
    {
        using var env = Repo("""{"sourceFormat":"free","copyReplacing":false}""", ("M.cbl", Tag), ("CB.cpy", "01  :TAG:-REC."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["01  :TAG:-REC."], Lines(e));
        Assert.Equal(new ReplacingPair(":TAG:", "ORD"), Assert.Single(e.Copies[0].Replacing));
    }

    [Fact]
    public void ReplacingAppliesToNestedCopybooks()
    {
        using var env = Repo(Free, ("M.cbl", "COPY OUTER REPLACING ==:T:== BY ==Z==."), ("OUTER.cpy", "O-:T:.\nCOPY INNER."), ("INNER.cpy", "I-:T:."));
        Assert.Equal(["O-Z.", "I-Z."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void ReplacingDoesNotLeakToTheNextCopy()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB REPLACING ==A== BY ==B==.\nCOPY CB."), ("CB.cpy", "A."));
        Assert.Equal(["B.", "A."], Lines(env.Expand("M.cbl")));
    }

    [Fact]
    public void TooManyPairsAreSkippedWithANote()
    {
        var pairs = string.Concat(Enumerable.Range(0, 60).Select(i => $" ==P{i}== BY ==Q{i}=="));
        using var env = Repo(Free, ("M.cbl", "COPY CB REPLACING" + pairs + "."), ("CB.cpy", "P1 P2."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["P1 P2."], Lines(e));
        Assert.Single(env.Codes("cobol.replacing-skipped"));
        Assert.Empty(e.Copies[0].Replacing);
    }

    [Fact]
    public void ALongOperandIsSkippedWithANote()
    {
        using var env = Repo(Free, ("M.cbl", $"COPY CB REPLACING =={new string('A', 300)}== BY ==B==."), ("CB.cpy", "AAA."));
        Assert.Equal(["AAA."], Lines(env.Expand("M.cbl")));
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void ReplacingThatMakesALineGrowTooMuchLeavesTheLineAndNotes()
    {
        var big = new string('B', 250);
        var line = new string('A', 1000);
        using var env = Repo(Free, ("M.cbl", $"COPY CB REPLACING ==A== BY =={big}==."), ("CB.cpy", line + "\nA."));
        var e = env.Expand("M.cbl");
        Assert.Equal(line, e.Lines[0].Text);
        Assert.Equal(big + ".", e.Lines[1].Text);
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void ReplacingWithoutPseudoTextIsSkipped()
    {
        using var env = Repo(Free, ("M.cbl", "COPY CB REPLACING ==A== BY."), ("CB.cpy", "A."));
        Assert.Equal(["A."], Lines(env.Expand("M.cbl")));
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    // ---- chain and determinism

    [Fact]
    public void CopyChainRecordsEveryCopyWithTheFileThatHoldsIt()
    {
        using var env = Repo(Free, ("M.cbl", "COPY ORDREC."), ("ORDREC.cpy", "A.\n   COPY DATES."), ("DATES.cpy", "D."));
        var e = env.Expand("M.cbl");
        Assert.Equal(["A.", "D."], Lines(e));
        Assert.Equal(["ORDREC", "DATES"], e.Copies.Select(c => c.Name));
        Assert.Equal(["M.cbl", "ORDREC.cpy"], e.Copies.Select(c => c.FromPath));
        Assert.Equal(new SourceSpan("ORDREC.cpy", 2, 4, 2, 14), e.Copies[1].Span);
    }

    [Fact]
    public void ResultIsDeterministic()
    {
        string Run()
        {
            using var env = Repo(Free, ("src/M.cbl", Tag + "\nCOPY NOPE.\nCOPY CB2."), ("CB.cpy", "01 :TAG:-A."), ("src/CB2.cpy", "X.\nCOPY CB2."));
            var e = env.Expand("src/M.cbl");
            return string.Join("|", e.Lines.Select(l => l.Text + "@" + l.Locate(0))) + "#" + string.Join("|", e.Copies.Select(c => c.Name + c.ResolvedPath + c.Span))
                + "#" + string.Join("|", env.Diagnostics.Select(d => d.Code + d.Message + d.Span));
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void NoDiagnosticContainsAnAbsolutePath()
    {
        using var env = Repo(Free, ("src/M.cbl", "COPY NOPE.\nCOPY CB2."), ("src/CB2.cpy", "COPY CB2."));
        env.Expand("src/M.cbl");
        Assert.NotEmpty(env.Diagnostics);
        Assert.All(env.Diagnostics, d => Assert.DoesNotContain(env.Root, d.Message + d.Span?.FilePath));
    }

    // ---- positions through COPY and continuation, big files, deadline

    [Fact]
    public void LocateIsExactThroughACopybookWithContinuationTabsAndReplacing()
    {
        var cb = string.Join("\n",
            "000010 01  :T:-MSG PIC X(40) VALUE 'AB".PadRight(72),
            "000020-    'CD'.",
            "\tMOVE :T:-MSG TO X.");
        var settings = """{"sourceFormat":"free","copybookPaths":["copy"],"overrides":[{"paths":["copy/**"],"sourceFormat":"fixed"}]}""";
        using var env = Repo(settings, ("src/M.cbl", "A.\nCOPY CB REPLACING ==:T:== BY ==Q==.\nZ."), ("copy/CB.cpy", cb));
        var e = env.Expand("src/M.cbl");
        Assert.Equal(4, e.Lines.Count);
        var l = e.Lines[1];                                         // the continued literal line
        Assert.StartsWith("01  Q-MSG PIC X(40) VALUE 'AB", l.Text);
        Assert.EndsWith("CD'.", l.Text);
        var d = l.Text.IndexOf("CD'.", StringComparison.Ordinal);
        Assert.Equal(new SourcePosition("copy/CB.cpy", 2, 13), l.Locate(d));
        var q = l.Text.IndexOf("Q-MSG", StringComparison.Ordinal);
        Assert.Equal(new SourcePosition("copy/CB.cpy", 1, 12), l.Locate(q));
        Assert.Equal(new SourcePosition("copy/CB.cpy", 1, 15), l.Locate(q + 1));   // the '-' after the replaced :T:
        var tab = e.Lines[2];                                       // starts after the tab: "MOVE" is column 2
        Assert.Equal(new SourcePosition("copy/CB.cpy", 3, 2), tab.Locate(tab.Text.IndexOf('M')));
        Assert.Contains("Q-MSG", tab.Text);
        Assert.Equal(new SourcePosition("src/M.cbl", 3, 1), e.Lines[3].Locate(0));
    }

    [Fact]
    public void TwoHundredThousandLinesGoThroughAllThreePhasesFast()
    {
        var env = new SourceEnv().Add("big.cbl", string.Concat(Enumerable.Repeat("A.\n", 200_000))).Build(Free);
        using var _ = env;
        var sw = Stopwatch.StartNew();
        var e = env.Expand("big.cbl");
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < 10_000, $"took {sw.ElapsedMilliseconds} ms");
        Assert.Equal(200_000, e.Lines.Count);
        Assert.Empty(env.Codes("cobol.too-many-lines"));
    }

    [Fact]
    public void WallClockStopsTheExpansionWithAPartialResult()
    {
        long now = 0;
        var env = new SourceEnv().Add("M.cbl", string.Join("\n", Enumerable.Repeat("A.", 5000))).Build(Free, clock: () => now += 1_000_000);
        using var _ = env;
        var e = env.Expand("M.cbl");
        Assert.InRange(e.Lines.Count, 1, 4999);
        Assert.Single(env.Codes("cobol.deadline-exceeded"));
    }

    [Fact]
    public void HostileCopybookTextDoesNotBreakTheExpansion()
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes("A\u0001B '\u0085' \u2028 X.\r\rY.\r\n");
        var env = new SourceEnv().Add("M.cbl", "COPY CB.\nZ.").AddBytes("CB.cpy", [.. bytes, 0xED, 0xA0, 0x80, 0xFF]).Build(Free);
        using var _ = env;
        var e = env.Expand("M.cbl");
        Assert.All(e.Lines, l => Assert.DoesNotContain(l.Text, c => char.IsSurrogate(c)));
        Assert.Contains(e.Lines, l => l.Text.Contains('\uFFFD'));
        Assert.Equal("Z.", e.Lines[^1].Text);
        Assert.Empty(env.Codes("cobol.copy-missing"));
    }
}
