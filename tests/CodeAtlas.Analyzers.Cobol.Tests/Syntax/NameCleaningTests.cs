using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>
/// F1: a rejected character stays in the word, so the whole name is cleaned (never cut); a cut name or id gives one cobol.element-dropped.
/// Characters are written as code points on purpose (an escape in the source can turn into a raw U+2028).
/// </summary>
public sealed class NameCleaningTests
{
    private static readonly string Fffd = ((char)0xFFFD).ToString();
    private const string Drop = "cobol.element-dropped";
    private const string Hash = "~[0-9a-f]{8}$";

    private static string C(int cp) => ((char)cp).ToString();

    private static (GraphFragment F, DiagnosticBag D) Run(string programId, params string[] procedure) =>
        SyntaxKit.Pipeline(null, ("a.cbl", SyntaxKit.Program(programId, procedure)));

    private static Node Program(GraphFragment f) => Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "program");

    private static void AssertProgram(string raw, string cleanedName)
    {
        var (f, d) = Run(raw, "MAIN-PARA.", "    GOBACK.");
        var program = Program(f);
        Assert.Equal(cleanedName, program.Name);
        Assert.Matches("^cobol::a\\.cbl#" + System.Text.RegularExpressions.Regex.Escape(cleanedName) + Hash, program.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name is "PRO" or "GRAM");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);   // cleaned only: no diagnostic (assumption A2)
    }

    [Theory]
    [InlineData(0x0001)]
    [InlineData(0x0007)]
    [InlineData(0x001B)]
    [InlineData(0x007F)]
    [InlineData(0x0085)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x000B)]
    [InlineData(0x000C)]
    [InlineData(0x001F)]
    [InlineData(0x202E)]
    public void ABadCharacterInTheMiddleOfAProgramNameKeepsTheWholeNameCleaned(int cp) =>
        AssertProgram("PRO" + C(cp) + "GRAM", "PRO" + Fffd + "GRAM");

    // Strays (not white space in .NET) are part of the name at the start, in the middle and at the end.
    [Theory]
    [InlineData(0x0001)]
    [InlineData(0x001B)]
    [InlineData(0x001C)]
    [InlineData(0x001D)]
    [InlineData(0x001E)]
    [InlineData(0x001F)]
    [InlineData(0x007F)]
    [InlineData(0x0090)]
    [InlineData(0x202E)]
    public void AStrayAtTheEndOfAProgramNameIsKeptCleaned(int cp) => AssertProgram("PRO" + C(cp), "PRO" + Fffd);

    [Theory]
    [InlineData(0x0001)]
    [InlineData(0x001C)]
    [InlineData(0x001F)]
    [InlineData(0x007F)]
    [InlineData(0x202E)]
    public void AStrayAtTheStartOfAProgramNameIsKeptCleaned(int cp) => AssertProgram(C(cp) + "PRO", Fffd + "PRO");

    [Theory]
    [InlineData(0x001C)]
    [InlineData(0x001D)]
    [InlineData(0x001E)]
    [InlineData(0x001F)]
    public void U001CToU001FAreStraysNotWhiteSpace(int cp) => Assert.False(char.IsWhiteSpace((char)cp));

    // Clarification C1 of the brief: a SOFT character (U+0085, U+2028, U+2029, U+000B, U+000C) at the EDGE of a word is white space, as before this run.
    // Gluing it to the edge turned END-EXEC<FF>. into one word and broke PERFORM NEXT-PARA<NEL>.
    [Theory]
    [InlineData(0x0085)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x000B)]
    [InlineData(0x000C)]
    public void ASoftCharacterAtTheEdgeOfAProgramNameIsWhiteSpace(int cp)
    {
        foreach (var raw in new[] { "PRO" + C(cp), C(cp) + "PRO" })
        {
            var (f, d) = Run(raw, "MAIN-PARA.", "    GOBACK.");
            var program = Program(f);
            Assert.Equal("PRO", program.Name);
            Assert.Equal("cobol::a.cbl#PRO", program.Id);
            Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
        }
    }

    [Fact]
    public void ALoneSurrogateAtTheStartOrTheEndOfAProgramNameIsKeptCleaned()
    {
        AssertProgram(C(0xD800) + "PRO", Fffd + "PRO");
        AssertProgram("PRO" + C(0xDC00), "PRO" + Fffd);
    }

    [Theory]
    [InlineData(0x0085)]
    [InlineData(0x2028)]
    [InlineData(0x2029)]
    [InlineData(0x000B)]
    [InlineData(0x000C)]
    public void ASoftRunBetweenTwoNameCharactersIsPartOfTheName(int cp) => AssertProgram("PRO" + C(cp) + "GRAM", "PRO" + Fffd + "GRAM");

    [Fact]
    public void ARunOfSoftCharactersInsideAWordIsKeptOneReplacementEach() =>
        AssertProgram("PRO" + C(0x2028) + C(0x0085) + C(0x000B) + "GRAM", "PRO" + Fffd + Fffd + Fffd + "GRAM");

    [Fact]
    public void ALoneSurrogateInAProgramNameKeepsTheWholeNameCleaned() =>
        AssertProgram("PRO" + C(0xD800) + "GRAM", "PRO" + Fffd + "GRAM");

    [Fact]
    public void AReplacementCharacterInAProgramNameStaysInTheWord()
    {
        var (f, d) = Run("PRO" + Fffd + "GRAM", "MAIN-PARA.", "    GOBACK.");
        var program = Program(f);
        Assert.Equal("PRO" + Fffd + "GRAM", program.Name);
        Assert.Equal("cobol::a.cbl#PRO" + Fffd + "GRAM", program.Id);   // nothing was changed by cleaning: no hash
        Assert.DoesNotContain(f.Nodes, n => n.Name == "PRO");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AParagraphNameWithABadCharacterIsKeptCleaned()
    {
        var (f, _) = Run("P1", "BAD" + C(7) + "PARA.", "    GOBACK.");
        var para = Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "paragraph");
        Assert.Equal("BAD" + Fffd + "PARA", para.Name);
        Assert.Matches("^cobol::a\\.cbl#P1/P:BAD" + Fffd + "PARA" + Hash, para.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "BAD");
    }

    [Fact]
    public void ALoneSurrogateInAParagraphNameIsKeptCleaned()
    {
        var (f, _) = Run("P1", "AB" + C(0xDC00) + "CD.", "    GOBACK.");
        var para = Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "paragraph");
        Assert.Equal("AB" + Fffd + "CD", para.Name);
        Assert.Matches("^cobol::a\\.cbl#P1/P:AB" + Fffd + "CD" + Hash, para.Id);
    }

    [Fact]
    public void APerformTargetWithABadCharacterResolvesToTheCleanedParagraph()
    {
        var (f, _) = Run("P1", "MAIN-PARA.", "    PERFORM BAD" + C(7) + "PARA.", "    GOBACK.", "BAD" + C(7) + "PARA.", "    EXIT.");
        var target = Assert.Single(f.Nodes, n => n.Name == "BAD" + Fffd + "PARA");
        Assert.Matches("^cobol::a\\.cbl#P1/P:BAD" + Fffd + "PARA" + Hash, target.Id);
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == target.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "BAD");
    }

    [Fact]
    public void AnOverlongParagraphNameGivesOneDiagnosticAndIsCutAtTheCap()
    {
        var (f, d) = Run("P1", new string('X', 3000) + ".", "    GOBACK.");
        var para = Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "paragraph");
        Assert.Equal(512, para.Name.Length);
        Assert.Equal(2048, para.Id.Length);
        Assert.Matches(Hash, para.Id);
        var diag = Assert.Single(d.ToList(), x => x.Code == Drop);
        Assert.DoesNotContain("XXXX", diag.Message);
        Assert.Contains("512", diag.Message);
    }

    [Fact]
    public void AnOverlongProgramNameGivesOneDiagnosticForTheProgramAndOneForItsParagraph()
    {
        var (f, d) = Run(new string('Y', 3000), "MAIN-PARA.", "    GOBACK.");
        Assert.Equal(512, Program(f).Name.Length);
        Assert.Equal(2, d.ToList().Count(x => x.Code == Drop));   // program + paragraph (its id holds the program id)
    }

    [Fact]
    public void ANormalNameGivesNoDiagnostic()
    {
        var (_, d) = Run("P1", "MAIN-PARA.", "    GOBACK.");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    // ---------- linear time

    private static void MustFinishWithin(TimeSpan limit, Action work)
    {
        var task = Task.Run(work);   // a runaway body stays on a background thread; the test fails instead of hanging
        Assert.True(task.Wait(limit), $"did not finish within {limit.TotalSeconds} s (quadratic scan?)");
        task.GetAwaiter().GetResult();   // rethrows an assert of the body
    }

    [Fact]
    public void ALongRunOfSoftCharactersBetweenTwoWordCharactersIsLinear()
    {
        const int n = 300_000;
        var name = "A" + new string((char)0x2028, n) + "B";
        MustFinishWithin(TimeSpan.FromSeconds(5), () =>
        {
            var (f, d) = Run("P1", name + ".", "    GOBACK.");
            var para = Assert.Single(f.Nodes, x => x.Facets.GetValueOrDefault("cobol.kind") == "paragraph");
            Assert.Equal(512, para.Name.Length);
            Assert.StartsWith("A" + Fffd, para.Name);
            Assert.Single(d.ToList(), x => x.Code == Drop);
        });
    }

    [Fact]
    public void ALongRunOfSoftCharactersWithNoWordCharacterAroundItIsWhitespace()
    {
        const int n = 300_000;
        MustFinishWithin(TimeSpan.FromSeconds(5), () =>
        {
            var run = new string((char)0x2029, n);
            var (f, d) = Run("P1", "MAIN-PARA.", "    PERFORM X-PARA . " + run + " .", "    GOBACK.", "X-PARA. " + run + " ", "    EXIT.");
            Assert.Contains(f.Nodes, x => x.Id == "cobol::a.cbl#P1/P:X-PARA");
            Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == "cobol::a.cbl#P1/P:X-PARA");
            Assert.DoesNotContain(f.Nodes, x => x.Name.Contains(Fffd));
            Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
        });
    }

    [Fact]
    public void ALongRunOfSoftCharactersWithAWordOnOneSideOnlyIsLinearAndWhitespace()
    {
        const int n = 300_000;
        MustFinishWithin(TimeSpan.FromSeconds(5), () =>
        {
            var run = new string((char)0x2028, n);
            var (f, d) = Run("P1", "MAIN-PARA.", "    PERFORM X-PARA" + run + " .", "    GOBACK.", "X-PARA. " + run + "EXIT.");
            Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.To == "cobol::a.cbl#P1/P:X-PARA");
            Assert.DoesNotContain(f.Nodes, x => x.Name.Contains(Fffd));
            Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
        });
    }

    // ---------- a SOFT character next to a keyword or a number must not glue (clarification C1)

    private static string[] Free(params string[] procedure) =>
        ["IDENTIFICATION DIVISION.", "PROGRAM-ID. P1.", "PROCEDURE DIVISION.", "MAIN-PARA.", .. procedure];

    [Theory]
    [InlineData(0x000C)]
    [InlineData(0x2028)]
    [InlineData(0x0085)]
    public void ASoftCharacterAfterEndExecKeepsTheExecBlockClosedAndTheFollowingFacts(int cp)
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT 1 FROM TAB END-EXEC" + C(cp) + ".", "    PERFORM NEXT-PARA.", "    GOBACK.", "NEXT-PARA.", "    EXIT.")));
        Assert.DoesNotContain(d.ToList(), x => x.Code == "cobol.exec-unterminated");
        Assert.Contains(f.Nodes, x => x.Id == "cobol::a.cbl#P1/P:NEXT-PARA");
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == "cobol::a.cbl#P1/P:NEXT-PARA");
    }

    [Fact]
    public void ASoftCharacterAfterALevelNumberStillGivesANumber()
    {
        var s = SyntaxKit.Scan("a.cbl", "01" + C(0x000C) + " X PIC X.");
        Assert.Equal(TokenKind.Number, s.Tokens[0].Kind);
        Assert.Equal("01", s.Tokens[0].Text);
    }

    [Fact]
    public void ASoftCharacterBeforeAPeriodDoesNotGlueToTheKeyword() =>
        Assert.Equal("GOBACK .", SyntaxKit.Words(SyntaxKit.Scan("a.cbl", "    GOBACK" + C(0x2028) + ".")));

    [Fact]
    public void ANelAtTheEndOfALineKeepsThePerformEdge()
    {
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    PERFORM NEXT-PARA" + C(0x0085), "    GOBACK.", "NEXT-PARA.", "    EXIT.")));
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.To == "cobol::a.cbl#P1/P:NEXT-PARA");
    }

    [Fact]
    public void ASoftRunBeforeALiteralPrefixIsWhiteSpaceAndTheLiteralStaysOne()
    {
        var s = SyntaxKit.Scan("a.cbl", "    DISPLAY " + C(0x000C) + "X'C1'.");
        Assert.Contains(s.Tokens, t => t.Kind == TokenKind.Literal && t.Text == "X'C1'");
        Assert.DoesNotContain(s.Tokens, t => t.Text.Contains(C(0x000C)));
    }

    [Fact]
    public void ASoftRunInsideAPictureClauseIsWhiteSpace()
    {
        var s = SyntaxKit.Scan("a.cbl", "    01 X PIC X(4)" + C(0x2028) + "VALUE 'A'.");
        Assert.Contains(s.Tokens, t => t.Text == "X(4)");
        Assert.Contains(s.Tokens, t => t.Text == "VALUE");
    }

    // ---------- the id cut flag for every id builder

    private static readonly string Long = new('Q', 3000);

    [Fact]
    public void EveryIdBuilderReportsTheCutExactly()
    {
        CobolIds.File(Long, out var c1); Assert.True(c1);
        CobolIds.File("x.cbl", out c1); Assert.False(c1);
        CobolIds.Program("a.cbl", Long, out c1); Assert.True(c1);
        CobolIds.Section("a.cbl", "P1", Long, out c1); Assert.True(c1);
        CobolIds.Section("a.cbl", "P1", "S1", out c1); Assert.False(c1);
        CobolIds.Paragraph("a.cbl", "P1", "S1", Long, out c1); Assert.True(c1);
        CobolIds.Paragraph("a.cbl", "P1", null, "PARA", out c1); Assert.False(c1);
        CobolIds.DataItem("cobol::a.cbl#P1", Long, out c1); Assert.True(c1);
        CobolIds.ExternalFile(Long, out c1); Assert.True(c1);
        CobolIds.ExternalFile("F1", out c1); Assert.False(c1);
    }

    [Fact]
    public void ExternalIdCutIsExactForCallSqlAndCicsIds()
    {
        foreach (var make in new Func<string, string>[]
                 { CobolIds.ExternalProgram, CobolIds.ExternalTable, n => CobolIds.ExternalCics("program", n), n => CobolIds.ExternalCics("transid", n), n => CobolIds.ExternalCics("queue", n), n => CobolIds.ExternalCics("file", n) })
        {
            Assert.True(CobolIds.ExternalIdCut(make(Long), Long));
            Assert.False(CobolIds.ExternalIdCut(make("SHORT"), "SHORT"));
        }
        // 19 prefix characters + 2,029 = 2,048: whole, not cut. One more character is cut.
        var edge = new string('E', 2029);
        Assert.False(CobolIds.ExternalIdCut(CobolIds.ExternalProgram(edge), edge));
        Assert.True(CobolIds.ExternalIdCut(CobolIds.ExternalProgram(edge + "E"), edge + "E"));
    }

    private static (GraphFragment F, DiagnosticBag D) EmitProgram(ProgramModel program)
    {
        var ctx = SyntaxKit.Context(out var diagnostics);
        return (SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, [new ParsedFile("a.cbl", [program], [])])), diagnostics);
    }

    [Fact]
    public void AnOverlongSectionNameUnderAShortProgramGivesOneDiagnostic()
    {
        var (f, d) = EmitProgram(new ProgramModel("P1", Span, [], [], [new SectionModel(Long, Span, [], [])], [], []));
        var section = Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "section");
        Assert.Matches(Hash, section.Id);
        Assert.Single(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void ASectionWithAShortNameUnderACutProgramIdGivesOneDiagnosticForTheSection()
    {
        // The program id has 2,043 characters (whole); the section id 2,043 + "/S:" + 20 is cut. The program name (2,030) is over 512: its own diagnostic.
        var program = new string('P', 2030);
        var (f, d) = EmitProgram(new ProgramModel(program, Span, [], [], [new SectionModel(new string('S', 20), Span, [], [])], [], []));
        var section = Assert.Single(f.Nodes, n => n.Facets.GetValueOrDefault("cobol.kind") == "section");
        Assert.Equal(20, section.Name.Length);
        Assert.Matches(Hash, section.Id);
        Assert.Equal(2, d.ToList().Count(x => x.Code == Drop));
    }

    [Fact]
    public void AnOverlongSelectCallSqlTableAndCicsNameEachGiveOneDiagnostic()
    {
        var statements = new Statement[]
        {
            new CallStatement(Span, Long + "A", false),
            new SqlStatement(Span, "select", Long + "B"),
            new CicsStatement(Span, "link", "program", Long + "C", false),
        };
        var program = new ProgramModel("P1", Span, [], [new FileControl("F1", Long + "D", null, null, Span, null)], [], [new ParagraphModel("MAIN-PARA", Span, statements)], []);
        var (f, d) = EmitProgram(program);
        var externals = f.Nodes.Where(n => n.Kind == NodeKinds.External).ToList();
        Assert.Equal(4, externals.Count);
        Assert.All(externals, n => { Assert.Equal(512, n.Name.Length); Assert.Matches(Hash, n.Id); });
        Assert.Equal(4, d.ToList().Count(x => x.Code == Drop));
    }

    // ---------- the id cut flag (exact)

    private static readonly SourceSpan Span = new("a.cbl", 1, 1, 1, 2);

    private static DataItemModel Chain(string[] names, int i = 0) =>
        new(i + 1, names[i], Span, null, null, null, null, DataArea.WorkingStorage, null, i + 1 < names.Length ? [Chain(names, i + 1)] : []);

    private static (GraphFragment F, DiagnosticBag D) Emit(params DataItemModel[] items)
    {
        var program = new ProgramModel("P1", Span, items, [], [], [], []);
        var ctx = SyntaxKit.Context(out var diagnostics);
        return (SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, [new ParsedFile("a.cbl", [program], [])])), diagnostics);
    }

    [Fact]
    public void ACleanIdOfExactlyTheCapIsNotCutAndGivesNoDiagnostic()
    {
        // "cobol::a.cbl#P1" is 15 characters; each item adds "/D:" and its name: 15 + 5*3 + (4*500 + 18) = 2,048.
        var names = new[] { new string('A', 500), new string('B', 500), new string('C', 500), new string('D', 500), new string('E', 18) };
        var (f, d) = Emit(Chain(names));
        var last = Assert.Single(f.Nodes, n => n.Name == names[4]);
        Assert.Equal(2048, last.Id.Length);
        Assert.DoesNotMatch(Hash, last.Id);
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnIdCutBeforeASurrogatePairGivesOneDiagnosticEvenWhenTheNameIsShort()
    {
        // The id has 2,058 characters; the cut at 2,039 falls inside a pair, so CobolText backs up one character and the id has 2,047.
        var last = "ABCDEFGH" + char.ConvertFromUtf32(0x1F600) + "IJKLMNOPQRSTUVWXYZ";
        var names = new[] { new string('A', 500), new string('B', 500), new string('C', 500), new string('D', 500), last };
        var (f, d) = Emit(Chain(names));
        var node = Assert.Single(f.Nodes, n => n.Name == last);
        Assert.Equal(2047, node.Id.Length);
        Assert.Matches(Hash, node.Id);
        Assert.Single(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AShortNameUnderACutIdGivesOneDiagnostic()
    {
        var names = new[] { new string('A', 500), new string('B', 500), new string('C', 500), new string('D', 500), new string('E', 40) };
        var (f, d) = Emit(Chain(names));
        var node = Assert.Single(f.Nodes, n => n.Name == names[4]);
        Assert.Equal(2048, node.Id.Length);
        Assert.Matches(Hash, node.Id);
        var diag = Assert.Single(d.ToList(), x => x.Code == Drop);
        Assert.DoesNotContain("EEEE", diag.Message);
    }

    // ---------- EXEC SQL / EXEC CICS names (B1, run 20261211-cobol-exec-names-fix)

    private static Node External(GraphFragment f, string name) =>
        Assert.Single(f.Nodes, n => n.Kind == NodeKinds.External && n.Name == name);

    [Fact]
    public void AnExecSqlTableWithAHardStrayInTheMiddleKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM TAB" + C(0x0001) + "LE END-EXEC.", "    GOBACK.")));
        var table = External(f, "TAB" + Fffd + "LE");
        Assert.Matches(Hash, table.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "TAB");
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.References && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == table.Id);
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnExecCicsProgramWithAHardStrayInTheMiddleKeepsTheWholeCleanedNameAndTheCallEdge()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC CICS LINK PROGRAM(PRO" + C(0x0001) + "GRAM) END-EXEC.", "    GOBACK.")));
        var program = External(f, "PRO" + Fffd + "GRAM");
        Assert.Matches(Hash, program.Id);
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == program.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name is "PRO" or "GRAM");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnExecSqlTableWithASoftBetweenNameCharactersKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM TAB" + C(0x2028) + "LE END-EXEC.", "    GOBACK.")));
        var table = External(f, "TAB" + Fffd + "LE");
        Assert.Matches(Hash, table.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "TAB");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void ASoftAtTheEdgeOfAnExecWordIsWhiteSpaceAndTheBlockStillCloses()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM TAB" + C(0x000C) + ". END-EXEC.", "    GOBACK.")));
        var table = External(f, "TAB");
        Assert.Equal("ext::sql:table:TAB", table.Id);
        Assert.DoesNotContain(d.ToList(), x => x.Code is Drop or "cobol.exec-unterminated");

        var (f2, d2) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM TAB END-EXEC" + C(0x000C) + ".", "    PERFORM NEXT-PARA.", "    GOBACK.", "NEXT-PARA.", "    EXIT.")));
        Assert.Equal("ext::sql:table:TAB", External(f2, "TAB").Id);
        Assert.DoesNotContain(d2.ToList(), x => x.Code == "cobol.exec-unterminated");
        Assert.Contains(f2.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == "cobol::a.cbl#P1/P:NEXT-PARA");
    }

    [Fact]
    public void AnExecCicsProgramWithAHardStrayAtTheStartKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC CICS LINK PROGRAM(" + C(0x0001) + "PROG) END-EXEC.", "    GOBACK.")));
        var program = External(f, Fffd + "PROG");
        Assert.Matches(Hash, program.Id);
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == program.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "PROG");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnExecSqlTableWithAHardStrayAtTheStartKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM " + C(0x0001) + "TAB END-EXEC.", "    GOBACK.")));
        var table = External(f, Fffd + "TAB");
        Assert.Matches(Hash, table.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "TAB");
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.References && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == table.Id);
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnExecSqlTableWithAHardStrayAtTheEndKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM TAB" + C(0x0001) + " END-EXEC.", "    GOBACK.")));
        var table = External(f, "TAB" + Fffd);
        Assert.Matches(Hash, table.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "TAB");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void AnExecCicsProgramWithAHardStrayAtTheEndKeepsTheWholeCleanedName()
    {
        var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC CICS LINK PROGRAM(PROG" + C(0x0001) + ") END-EXEC.", "    GOBACK.")));
        var program = External(f, "PROG" + Fffd);
        Assert.Matches(Hash, program.Id);
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cobol::a.cbl#P1/P:MAIN-PARA" && e.To == program.Id);
        Assert.DoesNotContain(f.Nodes, n => n.Name == "PROG");
        Assert.DoesNotContain(d.ToList(), x => x.Code == Drop);
    }

    [Fact]
    public void ALongSoftRunInsideAnExecTableNameIsLinearAndCutAtTheNameCapWithOneDiagnostic()
    {
        var run = new string((char)0x2028, 200_000);
        MustFinishWithin(TimeSpan.FromSeconds(5), () =>
        {
            var (f, d) = SyntaxKit.Pipeline(null, ("a.cbl", Free("    EXEC SQL SELECT A FROM A" + run + "B END-EXEC.", "    GOBACK.")));
            var table = Assert.Single(f.Nodes, n => n.Kind == NodeKinds.External);
            Assert.Equal(512, table.Name.Length);
            Assert.Equal("A", table.Name[..1]);
            Assert.Matches(Hash, table.Id);
            Assert.Single(d.ToList(), x => x.Code == Drop);
        });
    }
}
