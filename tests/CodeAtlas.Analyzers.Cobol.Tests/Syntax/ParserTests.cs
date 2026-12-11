using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class ParserTests
{
    private static ProgramModel One(params string[] lines) => SyntaxKit.OnlyProgram(SyntaxKit.Parse("a.cbl", lines));

    private static IEnumerable<Statement> All(ProgramModel p) =>
        p.Statements.Concat(p.Paragraphs.SelectMany(x => x.Statements))
            .Concat(p.Sections.SelectMany(s => s.Statements.Concat(s.Paragraphs.SelectMany(x => x.Statements))));

    private static T Only<T>(ProgramModel p) where T : Statement => Assert.Single(All(p).OfType<T>());

    private static ProgramModel Proc(params string[] procedure) => One(SyntaxKit.Program("P", procedure));

    private static ProgramModel Data(params string[] data) =>
        One(new[] { "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION." }.Concat(data).ToArray());

    // ---- program structure

    [Fact]
    public void ProgramIdGivesTheProgramWithTheSpanOfTheNameToken()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. orders.", "PROCEDURE DIVISION.");
        Assert.Equal("ORDERS", p.Name);
        Assert.Equal(new SourceSpan("a.cbl", 2, 13, 2, 19), p.Span);
    }

    [Fact]
    public void ProgramIdWithALiteralNameAndClauses()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. 'My-Prog' IS INITIAL PROGRAM.");
        Assert.Equal("MY-PROG", p.Name);
    }

    [Fact]
    public void AFileWithoutProgramIdGivesNothing()
    {
        var f = SyntaxKit.Parse("copy/X.cpy", "01 A.", "   05 B PIC X.");
        Assert.Empty(f.Programs);
    }

    [Fact]
    public void SectionsAndParagraphsKeepSourceOrderAndNameSpans()
    {
        var p = Proc("MAIN-SECTION SECTION.", "MAIN-PARA.", "  MOVE 1 TO X.", "NEXT-PARA.", "  GOBACK.", "OTHER SECTION.", "OTHER-PARA.", "  EXIT.");
        Assert.Equal(["MAIN-SECTION", "OTHER"], p.Sections.Select(s => s.Name));
        Assert.Equal(["MAIN-PARA", "NEXT-PARA"], p.Sections[0].Paragraphs.Select(x => x.Name));
        Assert.Equal(["OTHER-PARA"], p.Sections[1].Paragraphs.Select(x => x.Name));
        Assert.Equal(new SourceSpan("a.cbl", 4, 1, 4, 13), p.Sections[0].Span);
        Assert.Equal(new SourceSpan("a.cbl", 5, 1, 5, 10), p.Sections[0].Paragraphs[0].Span);
        Assert.Empty(p.Paragraphs);
    }

    [Fact]
    public void ParagraphsOutsideAnySectionBelongToTheProgram()
    {
        var p = Proc("A-PARA.", "  EXIT.", "B-PARA.", "  EXIT.");
        Assert.Equal(["A-PARA", "B-PARA"], p.Paragraphs.Select(x => x.Name));
        Assert.Empty(p.Sections);
    }

    [Fact]
    public void ReservedWordsAndVerbsDoNotStartAParagraph()
    {
        var p = Proc("A-PARA.", "  GOBACK.", "  EXIT.", "  CONTINUE.", "  STOP RUN.");
        Assert.Equal(["A-PARA"], p.Paragraphs.Select(x => x.Name));
    }

    [Fact]
    public void NumericParagraphNames()
    {
        var p = Proc("0100-INIT.", "  EXIT.", "200-NEXT.", "  EXIT.");
        Assert.Equal(["0100-INIT", "200-NEXT"], p.Paragraphs.Select(x => x.Name));
    }

    [Fact]
    public void StatementsBeforeTheFirstParagraphBelongToTheProgramOrTheSection()
    {
        var p = Proc("  PERFORM X.", "S SECTION.", "  PERFORM Y.", "P.", "  PERFORM Z.");
        Assert.Equal("X", Assert.IsType<PerformStatement>(Assert.Single(p.Statements)).Target);
        Assert.Equal("Y", Assert.IsType<PerformStatement>(Assert.Single(p.Sections[0].Statements)).Target);
        Assert.Equal("Z", Assert.IsType<PerformStatement>(Assert.Single(p.Sections[0].Paragraphs[0].Statements)).Target);
    }

    // ---- PERFORM

    [Theory]
    [InlineData("PERFORM A.", "Simple", "A", null)]
    [InlineData("PERFORM A THRU C.", "Thru", "A", "C")]
    [InlineData("PERFORM A THROUGH C.", "Thru", "A", "C")]
    [InlineData("PERFORM A 3 TIMES.", "Times", "A", null)]
    [InlineData("PERFORM A WS-N TIMES.", "Times", "A", null)]
    [InlineData("PERFORM A UNTIL X > 9.", "Until", "A", null)]
    [InlineData("PERFORM A WITH TEST AFTER UNTIL X > 9.", "Until", "A", null)]
    [InlineData("PERFORM A VARYING I FROM 1 BY 1 UNTIL I > 5.", "Varying", "A", null)]
    [InlineData("perform a-b.", "Simple", "A-B", null)]
    public void PerformForms(string statement, string form, string target, string? thru)
    {
        var p = Proc("S1.", "  " + statement);
        var s = Only<PerformStatement>(p);
        Assert.Equal(Enum.Parse<PerformForm>(form), s.Form);
        Assert.Equal(target, s.Target);
        Assert.Equal(thru, s.ThruTarget);
    }

    [Fact]
    public void PerformSpanRunsFromPerformToTheLastTargetName()
    {
        var p = Proc("S1.", "    PERFORM STEP-A THRU STEP-C 3 TIMES");
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 31), Only<PerformStatement>(p).Span);
    }

    [Theory]
    [InlineData("PERFORM 3 TIMES MOVE 1 TO X END-PERFORM.")]
    [InlineData("PERFORM WS-N TIMES MOVE 1 TO X END-PERFORM.")]
    [InlineData("PERFORM UNTIL X > 1 MOVE 1 TO X END-PERFORM.")]
    [InlineData("PERFORM VARYING I FROM 1 BY 1 UNTIL I > 5 MOVE 1 TO X END-PERFORM.")]
    [InlineData("PERFORM WITH TEST BEFORE UNTIL X > 1 MOVE 1 TO X END-PERFORM.")]
    [InlineData("PERFORM FOREVER EXIT PERFORM END-PERFORM.")]
    public void InlinePerformGivesNoStatement(string statement) => Assert.Empty(All(Proc("S1.", "  " + statement)));

    [Fact]
    public void StatementsInsideAnInlinePerformAreFound()
    {
        var p = Proc("S1.", "  PERFORM 3 TIMES", "     CALL 'X'", "     PERFORM Y", "  END-PERFORM.");
        Assert.Equal(2, All(p).Count());
    }

    // ---- clause-less inline PERFORM: the first statement is a normal statement of the enclosing paragraph

    private static ParagraphModel Para(ProgramModel p) => Assert.Single(p.Paragraphs);

    [Fact]
    public void AClauselessInlinePerformKeepsAFirstCall()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM", "        CALL \"SUB1\"", "    END-PERFORM.");
        var c = Assert.IsType<CallStatement>(Assert.Single(Para(p).Statements));
        Assert.Equal("SUB1", c.Target);
    }

    [Fact]
    public void AClauselessInlinePerformKeepsAFirstGoTo()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM", "        GO TO EXIT-PARA", "    END-PERFORM.");
        Assert.Equal(["EXIT-PARA"], Assert.IsType<GoToStatement>(Assert.Single(Para(p).Statements)).Targets);
    }

    [Fact]
    public void AClauselessInlinePerformKeepsANestedPerformOfAParagraph()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM", "        PERFORM WORK-PARA", "    END-PERFORM.");
        Assert.Equal("WORK-PARA", Assert.IsType<PerformStatement>(Assert.Single(Para(p).Statements)).Target);
    }

    [Fact]
    public void AClauselessInlinePerformKeepsAnExecSqlAsFirstStatement()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM", "        EXEC SQL SELECT A FROM T1 END-EXEC", "    END-PERFORM.");
        Assert.Equal("T1", Assert.IsType<SqlStatement>(Assert.Single(Para(p).Statements)).Table);
    }

    [Fact]
    public void AClauselessInlinePerformConsumesEndPerformAndKeepsTheStatementsAfterIt()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM", "        CALL \"SUB1\"", "    END-PERFORM", "    CALL \"SUB2\".");
        Assert.Equal(["SUB1", "SUB2"], Para(p).Statements.OfType<CallStatement>().Select(c => c.Target));
    }

    [Fact]
    public void AnInlinePerformWithATimesCountAndACallKeepsTheCall()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM 3 TIMES", "        CALL \"SUB1\"", "    END-PERFORM.");
        Assert.Equal("SUB1", Assert.IsType<CallStatement>(Assert.Single(Para(p).Statements)).Target);
    }

    [Fact]
    public void APerformVaryingKeepsTheCallInsideAndAPerformOfAParagraphStaysAPerform()
    {
        var p = Proc("MAIN-PARA.", "    PERFORM VARYING I FROM 1 BY 1 UNTIL I > 5", "        CALL \"SUB1\"", "    END-PERFORM", "    PERFORM WORK-PARA.");
        Assert.Equal(["SUB1"], Para(p).Statements.OfType<CallStatement>().Select(c => c.Target));
        Assert.Equal(["WORK-PARA"], Para(p).Statements.OfType<PerformStatement>().Select(c => c.Target));
    }

    // ---- CALL, GO TO

    [Fact]
    public void CallWithALiteralIsStaticAndTheNameIsUpperCase()
    {
        var p = Proc("S1.", "    CALL 'pricing' USING WS-TOTAL");
        var c = Only<CallStatement>(p);
        Assert.False(c.Dynamic);
        Assert.Equal("PRICING", c.Target);
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 19), c.Span);
    }

    [Fact]
    public void CallWithAnIdentifierIsDynamic()
    {
        var c = Only<CallStatement>(Proc("S1.", "  CALL ws-prog-name USING A."));
        Assert.True(c.Dynamic);
        Assert.Equal("WS-PROG-NAME", c.Target);
    }

    [Fact]
    public void CallWithADoubledQuoteLiteralKeepsTheQuote()
    {
        var c = Only<CallStatement>(Proc("S1.", "  CALL 'A''B'."));
        Assert.Equal("A'B", c.Target);
    }

    [Fact]
    public void CallWithoutATargetIsSkippedWithoutFailing() => Assert.Empty(All(Proc("S1.", "  CALL.", "  CALL (1).")));

    [Fact]
    public void GoToGivesTheTargetsAndASpanToTheFirstTarget()
    {
        var p = Proc("S1.", "    GO TO DONE-PARA.", "    GO TO A B C DEPENDING ON X.");
        var g = All(p).OfType<GoToStatement>().ToArray();
        Assert.Equal(["DONE-PARA"], g[0].Targets);
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 20), g[0].Span);
        Assert.Equal(["A", "B", "C"], g[1].Targets);
    }

    [Fact]
    public void GobackIsNotGoTo() => Assert.Empty(All(Proc("S1.", "  GOBACK.")));

    // ---- unknown statements and resilience

    [Fact]
    public void UnknownStatementsAreSkippedWithoutFactsOrDiagnostics()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, SyntaxKit.Program("P", "S1.", "  MOVE ZERO TO WS-COUNT", "  ADD 1 TO X", "  DISPLAY 'HELLO'", "  OPEN INPUT F.", "  XYZ-VERB A B C."));
        Assert.Empty(All(SyntaxKit.OnlyProgram(f)));
        Assert.Empty(d.ToList());
    }

    [Fact]
    public void AnUnparseableDataRegionGivesOneSyntaxDiagnosticAndParsingResumes()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
            "01 A PIC X.", "THIS IS ) GARBAGE ( 99 'X'.", "01 B PIC 9.", "PROCEDURE DIVISION.", "P1.", "  PERFORM P1.");
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Equal(["A", "B"], p.DataItems.Select(i => i.Name));
        Assert.Equal("cobol.syntax", Assert.Single(d.ToList()).Code);
        Assert.Single(All(p).OfType<PerformStatement>());
    }

    [Fact]
    public void ADataItemWithABadLevelIsSkipped()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
            "99 BAD PIC X.", "01 OK PIC X.");
        Assert.Equal(["OK"], SyntaxKit.OnlyProgram(f).DataItems.Select(i => i.Name));
        Assert.Equal("cobol.syntax", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void ADivisionHeaderEndsAnOpenSentence()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 A PIC X",
            "PROCEDURE DIVISION.", "P1.", "  PERFORM P1.");
        Assert.Equal(["A"], p.DataItems.Select(i => i.Name));
        Assert.Single(All(p).OfType<PerformStatement>());
    }

    [Fact]
    public void ParseIsDeterministic()
    {
        var lines = SyntaxKit.Program("P", "S1.", "  PERFORM A THRU B.", "  CALL 'X'.", "A.", "  GO TO B.", "B.", "  EXEC SQL SELECT 1 FROM T END-EXEC.");
        Assert.Equal(Dump.Of(SyntaxKit.Parse("a.cbl", lines)), Dump.Of(SyntaxKit.Parse("a.cbl", lines)));
    }

    // ---- reserved words are data

    [Fact]
    public void AReservedWordIsNotAParagraphHeaderButARemovedOneIs()
    {
        var lines = SyntaxKit.Program("P", "MAIN-PARA.", "  PERFORM TIMEOUT.", "TIMEOUT.", "  CALL 'AUDITX'.", "DONE-PARA.", "  EXIT.");
        var withDefault = SyntaxKit.Parse("a.cbl", lines);
        Assert.Equal(["MAIN-PARA", "DONE-PARA"], SyntaxKit.OnlyProgram(withDefault).Paragraphs.Select(x => x.Name));
        Assert.Single(SyntaxKit.OnlyProgram(withDefault).Paragraphs[0].Statements.OfType<CallStatement>());

        var removed = SyntaxKit.Profile with { ReservedWords = new ReservedWordChanges([], ["TIMEOUT"]) };
        var p = SyntaxKit.OnlyProgram(SyntaxKit.Parse("a.cbl", removed, null, out _, lines));
        Assert.Equal(["MAIN-PARA", "TIMEOUT", "DONE-PARA"], p.Paragraphs.Select(x => x.Name));
        Assert.Single(p.Paragraphs[1].Statements.OfType<CallStatement>());
        Assert.Empty(p.Paragraphs[0].Statements.OfType<CallStatement>());
    }

    [Fact]
    public void AnAddedWordIsNotAParagraphHeader()
    {
        var lines = SyntaxKit.Program("P", "A-PARA.", "  EXIT.", "XYZ-VERB.", "  EXIT.");
        Assert.Equal(["A-PARA", "XYZ-VERB"], SyntaxKit.OnlyProgram(SyntaxKit.Parse("a.cbl", lines)).Paragraphs.Select(x => x.Name));
        var added = SyntaxKit.Profile with { ReservedWords = new ReservedWordChanges(["XYZ-VERB"], []) };
        Assert.Equal(["A-PARA"], SyntaxKit.OnlyProgram(SyntaxKit.Parse("a.cbl", added, null, out _, lines)).Paragraphs.Select(x => x.Name));
    }

    [Fact]
    public void TheVerbTableComesFromTheProfileData()
    {
        var noCall = SyntaxKit.Profile with { ReservedWords = new ReservedWordChanges([], ["CALL"]) };
        var p = SyntaxKit.OnlyProgram(SyntaxKit.Parse("a.cbl", noCall, null, out _, SyntaxKit.Program("P", "S1.", "  CALL 'X'.", "  PERFORM Y.")));
        Assert.Empty(All(p).OfType<CallStatement>());
        Assert.Single(All(p).OfType<PerformStatement>());
    }

    // ---- paragraph and program duplicates, nesting

    [Fact]
    public void DuplicateParagraphGivesADiagnosticAndAUniqueName()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, SyntaxKit.Program("P", "A.", "  PERFORM B.", "B.", "  EXIT.", "A.", "  CALL 'X'."));
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Equal(["A", "B", "A#2"], p.Paragraphs.Select(x => x.Name));
        Assert.Equal("cobol.duplicate-paragraph", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void SameParagraphNameInTwoSectionsIsNotADuplicate()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, SyntaxKit.Program("P", "S1 SECTION.", "A.", "  EXIT.", "S2 SECTION.", "A.", "  EXIT."));
        Assert.Empty(d.ToList());
        Assert.Equal(2, SyntaxKit.OnlyProgram(f).Sections.Count);
    }

    [Fact]
    public void DuplicateProgramInOneFileGivesADiagnosticAndAUniqueName()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "END PROGRAM P.", "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "END PROGRAM P.");
        Assert.Equal(["P", "P#2"], f.Programs.Select(x => x.Name));
        Assert.Equal("cobol.duplicate-program", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void SeveralProgramsInOneFileEachGetTheirOwnFacts()
    {
        var f = SyntaxKit.Parse("a.cbl",
            "IDENTIFICATION DIVISION.", "PROGRAM-ID. ONE.", "PROCEDURE DIVISION.", "A.", "  PERFORM A.", "END PROGRAM ONE.",
            "IDENTIFICATION DIVISION.", "PROGRAM-ID. TWO.", "PROCEDURE DIVISION.", "B.", "  CALL 'X'.", "END PROGRAM TWO.");
        Assert.Equal(["ONE", "TWO"], f.Programs.Select(x => x.Name));
        Assert.Single(All(f.Programs[0]).OfType<PerformStatement>());
        Assert.Single(All(f.Programs[1]).OfType<CallStatement>());
        Assert.Empty(All(f.Programs[0]).OfType<CallStatement>());
    }

    [Fact]
    public void NestedProgramsAreRecordedOneLevelDeepAndDeeperOnesWithoutBody()
    {
        var f = SyntaxKit.Parse("a.cbl",
            "IDENTIFICATION DIVISION.", "PROGRAM-ID. OUTER.", "PROCEDURE DIVISION.", "A.", "  PERFORM A.",
            "  IDENTIFICATION DIVISION.", "  PROGRAM-ID. INNER.", "  PROCEDURE DIVISION.", "B.", "  CALL 'X'.",
            "    IDENTIFICATION DIVISION.", "    PROGRAM-ID. DEEP.", "    PROCEDURE DIVISION.", "C.", "  CALL 'Y'.", "    END PROGRAM DEEP.",
            "  END PROGRAM INNER.", "END PROGRAM OUTER.");
        Assert.Equal(["OUTER", "INNER", "DEEP"], f.Programs.Select(x => x.Name));
        Assert.Single(All(f.Programs[0]).OfType<PerformStatement>());
        Assert.Single(All(f.Programs[1]).OfType<CallStatement>());
        Assert.Empty(All(f.Programs[2]).ToList());
        Assert.Empty(f.Programs[2].Paragraphs);
    }

    // ---- ENVIRONMENT and FD

    [Fact]
    public void SelectAssignGivesTheFileControlWithOrganizationAndAccess()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "ENVIRONMENT DIVISION.", "INPUT-OUTPUT SECTION.", "FILE-CONTROL.",
            "    SELECT ORDER-FILE ASSIGN TO ORDDD", "        ORGANIZATION IS INDEXED", "        ACCESS MODE IS DYNAMIC", "        RECORD KEY IS K.",
            "    SELECT OPTIONAL REPORT-FILE ASSIGN TO 'rptdd'", "        ORGANIZATION IS LINE SEQUENTIAL.",
            "DATA DIVISION.", "FILE SECTION.", "FD ORDER-FILE.", "01 R PIC X.");
        Assert.Equal(2, p.Files.Count);
        var a = p.Files[0];
        Assert.Equal(("ORDER-FILE", "ORDDD", "INDEXED", "DYNAMIC"), (a.LogicalName, a.AssignName, a.Organization, a.Access));
        Assert.Equal(new SourceSpan("a.cbl", 6, 5, 9, 24), a.Span);
        Assert.NotNull(a.FdSpan);
        var b = p.Files[1];
        Assert.Equal(("REPORT-FILE", "RPTDD", "LINE SEQUENTIAL", null), (b.LogicalName, b.AssignName, b.Organization, b.Access));
        Assert.Null(b.FdSpan);
    }

    [Fact]
    public void SelectWithoutANameIsASyntaxProblem()
    {
        var f = SyntaxKit.Parse("a.cbl", out var d, "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "ENVIRONMENT DIVISION.", "FILE-CONTROL.", "SELECT.");
        Assert.Empty(SyntaxKit.OnlyProgram(f).Files);
        Assert.Equal("cobol.syntax", Assert.Single(d.ToList()).Code);
    }

    // ---- EXEC

    private static (SqlStatement[] Sql, CicsStatement[] Cics) Exec(params string[] lines)
    {
        var p = Proc(new[] { "S1." }.Concat(lines).ToArray());
        return (All(p).OfType<SqlStatement>().ToArray(), All(p).OfType<CicsStatement>().ToArray());
    }

    [Fact]
    public void SqlSelectWithJoinGivesTwoTables()
    {
        var (sql, _) = Exec("EXEC SQL", "  SELECT COUNT(*) INTO :WS-COUNT", "    FROM ORDERS_T O JOIN CUSTOMERS_T C", "      ON O.CUST_ID = C.CUST_ID", "END-EXEC.");
        Assert.Equal([("select", "ORDERS_T"), ("select", "CUSTOMERS_T")], sql.Select(s => (s.Verb, s.Table)));
        Assert.Equal(new SourceSpan("a.cbl", 5, 1, 9, 9), sql[0].Span);
        Assert.Equal(sql[0].Span, sql[1].Span);
    }

    [Theory]
    [InlineData("EXEC SQL INSERT INTO ORDERS_T (ORD_ID) VALUES (:X) END-EXEC.", "insert", "ORDERS_T")]
    [InlineData("EXEC SQL UPDATE CUSTOMERS_T SET N = :X WHERE ID = :Y END-EXEC.", "update", "CUSTOMERS_T")]
    [InlineData("EXEC SQL DELETE FROM ORDERS_T WHERE ID = :Y END-EXEC.", "delete", "ORDERS_T")]
    [InlineData("EXEC SQL MERGE INTO T1 USING T2 ON T1.A = T2.A WHEN MATCHED THEN UPDATE SET B = 1 END-EXEC.", "merge", "T1")]
    [InlineData("EXEC SQL DECLARE C1 CURSOR FOR SELECT A FROM T3 END-EXEC.", "declare", "T3")]
    [InlineData("EXEC SQL SELECT A INTO :X FROM SCH.T4 WHERE B = 1 END-EXEC.", "select", "SCH.T4")]
    [InlineData("exec sql select a into :x from t5 end-exec.", "select", "T5")]
    public void SqlStatementForms(string statement, string verb, string table)
    {
        var (sql, _) = Exec(statement);
        Assert.Contains((verb, table), sql.Select(s => (s.Verb, s.Table)));
    }

    [Fact]
    public void ADeclareCursorInWorkingStorageIsAProgramLevelSqlStatement()
    {
        var p = Data("    EXEC SQL DECLARE C1 CURSOR FOR SELECT A FROM T3 END-EXEC.", "01 W PIC X.");
        var s = Assert.Single(p.Statements.OfType<SqlStatement>());
        Assert.Equal(("declare", "T3"), (s.Verb, s.Table));
    }

    [Fact]
    public void ASqlBlockInTheEnvironmentDivisionIsAProgramLevelStatement()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "ENVIRONMENT DIVISION.", "    EXEC SQL DECLARE C1 CURSOR FOR SELECT A FROM T3 END-EXEC.", "PROCEDURE DIVISION.");
        Assert.Single(p.Statements.OfType<SqlStatement>());
    }

    [Fact]
    public void SqlFromListWithCommasGivesEveryTable()
    {
        var (sql, _) = Exec("EXEC SQL SELECT 1 INTO :X FROM A1 X, B1 Y, C1 WHERE 1 = 1 END-EXEC.");
        Assert.Equal(["A1", "B1", "C1"], sql.Select(s => s.Table));
    }

    [Theory]
    [InlineData("EXEC SQL SELECT TRIM(BOTH ' ' FROM NAME) INTO :X FROM CUST END-EXEC.", "CUST")]
    [InlineData("EXEC SQL SELECT SUBSTRING(NAME FROM POS FOR 3) INTO :X FROM CUST END-EXEC.", "CUST")]
    [InlineData("EXEC SQL SELECT TRIM(LEADING FROM NAME) INTO :X FROM CUST END-EXEC.", "CUST")]
    [InlineData("EXEC SQL SELECT EXTRACT(YEAR FROM D) INTO :X FROM CUST END-EXEC.", "CUST")]
    [InlineData("EXEC SQL SELECT TRIM(BOTH ' ' FROM NAME) INTO :X FROM A1, B1 END-EXEC.", "A1,B1")]
    [InlineData("EXEC SQL SELECT A FROM A1 X, B1 Y WHERE X.K = Y.K END-EXEC.", "A1,B1")]
    [InlineData("EXEC SQL SELECT A FROM A1 INNER JOIN B1 ON A1.K = B1.K LEFT JOIN C1 ON C1.K = A1.K END-EXEC.", "A1,B1,C1")]
    [InlineData("EXEC SQL SELECT A FROM A1 WHERE K IN (SELECT K FROM B1 WHERE Z IN (SELECT Z FROM C1)) END-EXEC.", "A1,B1,C1")]
    [InlineData("EXEC SQL SELECT A FROM (SELECT K FROM B1) X END-EXEC.", "B1")]
    [InlineData("EXEC SQL SELECT TRIM(BOTH ' ' FROM (SELECT N FROM B1)) FROM A1 END-EXEC.", "B1,A1")]
    public void SqlFromInsideAFunctionIsNotATableButFromOfASubselectIs(string statement, string tables)
    {
        var (sql, _) = Exec(statement);
        Assert.Equal(tables.Split(','), sql.Select(s => s.Table));
    }

    [Fact]
    public void SqlDeleteWithASubselectGivesDeleteAndSelect()
    {
        var (sql, _) = Exec("EXEC SQL DELETE FROM D1 WHERE ID IN (SELECT ID FROM D2) END-EXEC.");
        Assert.Equal([("delete", "D1"), ("select", "D2")], sql.Select(s => (s.Verb, s.Table)));
    }

    [Fact]
    public void SqlHostVariableAfterFromAndNonTableSqlGiveNoFact()
    {
        var (sql, _) = Exec("EXEC SQL SELECT 1 INTO :X FROM :HV END-EXEC.", "EXEC SQL COMMIT END-EXEC.", "EXEC SQL WHENEVER SQLERROR GO TO ERR END-EXEC.");
        Assert.Empty(sql);
    }

    [Fact]
    public void SqlIncludeIsACopyReferenceOnly()
    {
        var f = SyntaxKit.Parse("a.cbl", out _, "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
            "    EXEC SQL INCLUDE sqlinc END-EXEC.", "PROCEDURE DIVISION.");
        var c = Assert.Single(f.Copies);
        Assert.True(c.IsSqlInclude);
        Assert.Equal("SQLINC", c.Name);
        Assert.Equal("a.cbl", c.FromPath);
        Assert.Null(c.ResolvedPath);
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 37), c.Span);
        Assert.Empty(SyntaxKit.OnlyProgram(f).DataItems);
    }

    [Fact]
    public void SqlIncludeAlreadyKnownBySourceIsNotDuplicated()
    {
        var span = new SourceSpan("a.cbl", 5, 5, 5, 37);
        var known = new CopyReference("SQLINC", "a.cbl", span, "copy/SQLINC.cpy", true, []);
        var ctx = SyntaxKit.Context(out _);
        var lines = new[] { "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "    EXEC SQL INCLUDE SQLINC END-EXEC." };
        var tokens = SyntaxPhases.Scan(ctx, new ExpandedSource("a.cbl", SyntaxKit.Lines("a.cbl", lines), [known]), SyntaxKit.Profile);
        var f = SyntaxPhases.Parse(ctx, tokens, SyntaxKit.Profile);
        Assert.Same(known, Assert.Single(f.Copies));
    }

    [Theory]
    [InlineData("EXEC CICS LINK PROGRAM('AUDITLOG') COMMAREA(WS-MESSAGE) END-EXEC.", "link", "AUDITLOG", false)]
    [InlineData("EXEC CICS XCTL PROGRAM('ORDERS2') END-EXEC.", "xctl", "ORDERS2", false)]
    [InlineData("EXEC CICS LOAD PROGRAM('LOADED') END-EXEC.", "load", "LOADED", false)]
    [InlineData("EXEC CICS LINK PROGRAM(WS-PGM) END-EXEC.", "link", "WS-PGM", true)]
    public void CicsProgramVerbs(string statement, string verb, string name, bool dynamic)
    {
        var (_, cics) = Exec(statement);
        var c = Assert.Single(cics);
        Assert.Equal((verb, "program", name, dynamic), (c.Verb, c.Kind, c.Name, c.Dynamic));
    }

    [Theory]
    [InlineData("EXEC CICS START TRANSID('ORD2') END-EXEC.", "start", "transid", "ORD2")]
    [InlineData("EXEC CICS READ FILE('ORDFILE') INTO(R) RIDFLD(K) END-EXEC.", "read", "file", "ORDFILE")]
    [InlineData("EXEC CICS WRITE FILE('ORDFILE') FROM(R) END-EXEC.", "write", "file", "ORDFILE")]
    [InlineData("EXEC CICS REWRITE FILE('ORDFILE') FROM(R) END-EXEC.", "rewrite", "file", "ORDFILE")]
    [InlineData("EXEC CICS DELETE FILE('ORDFILE') END-EXEC.", "delete", "file", "ORDFILE")]
    [InlineData("EXEC CICS READQ TS QUEUE('Q1') INTO(R) END-EXEC.", "readq", "queue", "Q1")]
    [InlineData("EXEC CICS WRITEQ TD QUEUE('AUDQ') FROM(WS-AUDIT-LINE) END-EXEC.", "writeq", "queue", "AUDQ")]
    [InlineData("EXEC CICS WRITEQ TS QUEUE('Q2') FROM(A) END-EXEC.", "writeq", "queue", "Q2")]
    public void CicsReferenceVerbs(string statement, string verb, string kind, string name)
    {
        var (_, cics) = Exec(statement);
        var c = Assert.Single(cics);
        Assert.Equal((verb, kind, name, false), (c.Verb, c.Kind, c.Name, c.Dynamic));
    }

    [Fact]
    public void CicsVariableOperandsOfFilesQueuesAndTransactionsGiveDynamicFactsAndOtherCicsVerbsNone()
    {
        var (_, cics) = Exec("EXEC CICS READ FILE(WS-FILE) INTO(R) END-EXEC.", "EXEC CICS WRITEQ QUEUE(WS-Q) END-EXEC.", "EXEC CICS START TRANSID(WS-T) END-EXEC.", "EXEC CICS SEND MAP('M') END-EXEC.", "EXEC CICS RETURN END-EXEC.");
        Assert.Equal(
            [("read", "file", "WS-FILE", true), ("writeq", "queue", "WS-Q", true), ("start", "transid", "WS-T", true)],
            cics.Select(c => (c.Verb, c.Kind, c.Name, c.Dynamic)).ToArray());
    }

    [Fact]
    public void CicsStatementKeepsTheSpanOfTheWholeBlock()
    {
        var (_, cics) = Exec("    EXEC CICS LINK PROGRAM('AUDITLOG')", "         COMMAREA(WS-MESSAGE) END-EXEC");
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 6, 39), cics[0].Span);
    }

    [Fact]
    public void ExecBlocksOutsideTheProfileAreSkippedWithOneDiagnosticPerNamePerFile()
    {
        var lines = SyntaxKit.Program("P", "S1.", "  EXEC CICS LINK PROGRAM('A') END-EXEC", "  EXEC CICS XCTL PROGRAM('B') END-EXEC", "  EXEC DLI GU END-EXEC",
            "  EXEC SQL SELECT 1 FROM T END-EXEC.");
        var sqlOnly = SyntaxKit.Profile with { ExecBlocks = ["SQL"] };
        var f = SyntaxKit.Parse("a.cbl", sqlOnly, null, out var d, lines);
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Empty(All(p).OfType<CicsStatement>());
        Assert.Single(All(p).OfType<SqlStatement>());
        var skipped = d.ToList().Where(x => x.Code == "cobol.exec-skipped").ToList();
        Assert.Equal(2, skipped.Count);
        Assert.Contains(skipped, x => x.Message.Contains("CICS"));
        Assert.Contains(skipped, x => x.Message.Contains("DLI"));

        var all = SyntaxKit.Profile with { ExecBlocks = ["SQL", "CICS", "DLI"] };
        var g = SyntaxKit.Parse("a.cbl", all, null, out var d2, lines);
        Assert.Equal(2, All(SyntaxKit.OnlyProgram(g)).OfType<CicsStatement>().Count());
        Assert.Empty(d2.ToList());
    }

    // ---- DATA

    [Fact]
    public void DataItemsFormAHierarchyByLevelNumber()
    {
        var p = Data("01 REC.", "   05 A PIC X.", "   05 GRP.", "      10 B PIC 9.", "      10 C PIC 9.", "         15 D PIC 9.", "   05 E PIC X.", "01 NEXT-REC PIC X.");
        Assert.Equal(["REC", "NEXT-REC"], p.DataItems.Select(i => i.Name));
        var rec = p.DataItems[0];
        Assert.Equal(["A", "GRP", "E"], rec.Children.Select(i => i.Name));
        Assert.Equal(["B", "C"], rec.Children[1].Children.Select(i => i.Name));
        Assert.Equal(["D"], rec.Children[1].Children[1].Children.Select(i => i.Name));
        Assert.Equal([1, 5, 5, 5], new[] { rec.Level }.Concat(rec.Children.Select(c => c.Level)));
    }

    [Fact]
    public void Levels66And77AreTopLevelAnd88HangsUnderThePreviousItem()
    {
        var p = Data("77 SOLO PIC 9.", "01 REC.", "   05 ST PIC X.", "      88 OPEN-ST VALUE 'O'.", "      88 CLOSED-ST VALUE 'C' 'D'.", "   05 OTHER PIC X.",
            "   66 ALIAS RENAMES ST THRU OTHER.", "77 SOLO2 PIC 9.");
        Assert.Equal(["SOLO", "REC", "ALIAS", "SOLO2"], p.DataItems.Select(i => i.Name));
        var st = p.DataItems[1].Children[0];
        Assert.Equal(["OPEN-ST", "CLOSED-ST"], st.Children.Select(i => i.Name));
        Assert.All(st.Children, c => Assert.Equal(88, c.Level));
        Assert.Equal([77, 1, 66, 77], p.DataItems.Select(i => i.Level));
    }

    [Fact]
    public void An88AfterA77BelongsToThe77Item()
    {
        var p = Data("77 W-A PIC X.", "   88 W-A-YES VALUE 'Y'.", "   88 W-A-NO VALUE 'N'.", "01 REC.", "   05 ST PIC X.", "      88 ST-OK VALUE 'O'.");
        Assert.Equal(["W-A", "REC"], p.DataItems.Select(i => i.Name));
        Assert.Equal(["W-A-YES", "W-A-NO"], p.DataItems[0].Children.Select(i => i.Name));
        Assert.Equal(["ST-OK"], p.DataItems[1].Children[0].Children.Select(i => i.Name));
    }

    [Fact]
    public void AnItemAfterA77ClosesTheGroupAndAnOrphanLevelBecomesTopLevel()
    {
        var p = Data("01 G.", "   05 A PIC X.", "77 S PIC X.", "   05 ORPHAN PIC X.");
        Assert.Equal(["G", "S", "ORPHAN"], p.DataItems.Select(i => i.Name));
    }

    [Fact]
    public void FillerAndUnnamedItemsAreNamedFiller()
    {
        var p = Data("01 REC.", "   05 FILLER PIC X.", "   05 A PIC X.", "   05 FILLER PIC X(3).", "   05 PIC X.");
        Assert.Equal(["FILLER", "A", "FILLER", "FILLER"], p.DataItems[0].Children.Select(i => i.Name));
        Assert.Equal("X(3)", p.DataItems[0].Children[2].Pic);
    }

    [Fact]
    public void ClausesGiveFacets()
    {
        var p = Data("01 REC.", "   05 A PIC S9(7)V99 COMP-3.", "   05 B REDEFINES A PIC X(5).", "   05 T PIC 9(3) OCCURS 5 TIMES.", "   05 U PIC 9 USAGE IS COMP.",
            "   05 V PIC 9V99 OCCURS 1 TO 10 TIMES DEPENDING ON N.", "   05 W PIC IS 9(5).99.", "   05 X VALUE 'A. B'.", "   05 Y PIC X VALUE 'LONG' 'AND LONGER'.");
        var c = p.DataItems[0].Children;
        Assert.Equal(("S9(7)V99", "COMP-3", null, null), (c[0].Pic, c[0].Usage, c[0].Occurs, c[0].Redefines));
        Assert.Equal(("X(5)", "A"), (c[1].Pic, c[1].Redefines));
        Assert.Equal(("9(3)", "5"), (c[2].Pic, c[2].Occurs));
        Assert.Equal("COMP", c[3].Usage);
        Assert.Equal(("9V99", "10"), (c[4].Pic, c[4].Occurs));
        Assert.Equal("9(5).99", c[5].Pic);
        Assert.Null(c[6].Pic);
        Assert.Equal(["REC"], p.DataItems.Select(i => i.Name));
        Assert.Equal(8, c.Count);
    }

    [Fact]
    public void AreasFollowTheSectionHeaders()
    {
        var p = One("IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "FILE SECTION.", "FD F.", "01 F1 PIC X.", "WORKING-STORAGE SECTION.", "01 W1 PIC X.",
            "LOCAL-STORAGE SECTION.", "01 L1 PIC X.", "LINKAGE SECTION.", "01 K1 PIC X.", "SCREEN SECTION.", "01 S1 PIC X.");
        Assert.Equal([DataArea.File, DataArea.WorkingStorage, DataArea.LocalStorage, DataArea.Linkage], p.DataItems.Select(i => i.Area));
        Assert.Equal(["F1", "W1", "L1", "K1"], p.DataItems.Select(i => i.Name));
    }

    [Fact]
    public void ItemSpansAreTheNameTokenAndCopybookItemsKeepTheCopybookPathAndPosition()
    {
        var src = SyntaxKit.Mixed("src/A.cbl",
            ("src/A.cbl", 1, "IDENTIFICATION DIVISION."), ("src/A.cbl", 2, "PROGRAM-ID. P."), ("src/A.cbl", 3, "DATA DIVISION."), ("src/A.cbl", 4, "WORKING-STORAGE SECTION."),
            ("src/A.cbl", 5, "01  OWN PIC X."),
            ("copy/R.cpy", 2, "01  ORD-REC."), ("copy/R.cpy", 3, "    05  ORD-ID  PIC 9(8)."), ("copy/D.cpy", 1, "        05 ORD-DATE."), ("copy/D.cpy", 2, "            10 YYYY PIC 9(4)."),
            ("src/A.cbl", 6, "01  AFTER PIC X."));
        var ctx = SyntaxKit.Context(out _);
        var f = SyntaxPhases.Parse(ctx, SyntaxPhases.Scan(ctx, src, SyntaxKit.Profile), SyntaxKit.Profile);
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Equal(["OWN", "ORD-REC", "AFTER"], p.DataItems.Select(i => i.Name));
        Assert.Null(p.DataItems[0].Copybook);
        Assert.Equal(new SourceSpan("src/A.cbl", 5, 5, 5, 8), p.DataItems[0].Span);
        var rec = p.DataItems[1];
        Assert.Equal("copy/R.cpy", rec.Copybook);
        Assert.Equal(new SourceSpan("copy/R.cpy", 2, 5, 2, 12), rec.Span);
        Assert.Equal("copy/R.cpy", rec.Children[0].Copybook);
        var date = rec.Children[1];
        Assert.Equal(("ORD-DATE", "copy/D.cpy"), (date.Name, date.Copybook));
        Assert.Equal("copy/D.cpy", date.Children[0].Copybook);
        Assert.Null(p.DataItems[2].Copybook);
    }

    [Fact]
    public void ADeepGroupChainAndManyItemsDoNotRecurse()
    {
        var lines = new List<string> { "01 G0." };
        for (var level = 2; level <= 49; level++) lines.Add($"{level:00} G{level}.");
        lines.Add("49 LEAF PIC X.");
        var p = Data(lines.ToArray());
        var depth = 0;
        var cur = p.DataItems[0];
        while (cur.Children.Count > 0) { cur = cur.Children[^1]; depth++; }
        Assert.Equal(48, depth);
    }

    // ---- budgets

    [Fact]
    public void DataItemBudgetStopsAddingAndGivesOneDiagnostic()
    {
        var limits = BudgetLimits.Default with { DataItemsPerProgram = 3 };
        var lines = new[] { "IDENTIFICATION DIVISION.", "PROGRAM-ID. P.", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 A PIC X.", "01 B PIC X.", "01 C.", "   05 D PIC X.", "01 E PIC X." };
        var f = SyntaxKit.Parse("a.cbl", SyntaxKit.Profile, limits, out var d, lines);
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Equal(["A", "B", "C"], p.DataItems.Select(i => i.Name));
        Assert.Empty(p.DataItems[2].Children);
        Assert.Equal("cobol.too-many-items", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void ParagraphBudgetStopsAddingAndGivesOneDiagnosticAndTheStatementsOfDroppedParagraphsAreNotOwnedByOthers()
    {
        var limits = BudgetLimits.Default with { ParagraphsPerProgram = 2 };
        var f = SyntaxKit.Parse("a.cbl", SyntaxKit.Profile, limits, out var d, SyntaxKit.Program("P", "A.", "  PERFORM A.", "B.", "  PERFORM B.", "C.", "  CALL 'X'.", "D.", "  CALL 'Y'."));
        var p = SyntaxKit.OnlyProgram(f);
        Assert.Equal(["A", "B"], p.Paragraphs.Select(x => x.Name));
        Assert.Empty(p.Paragraphs.SelectMany(x => x.Statements).OfType<CallStatement>());
        Assert.Equal("cobol.too-many-items", Assert.Single(d.ToList()).Code);
    }

    // ---- never throws

    [Fact]
    public void ParseNeverThrowsForRandomTokenStreams()
    {
        var rng = new Random(20261209);
        string[] vocabulary =
        [
            "IDENTIFICATION", "ENVIRONMENT", "DATA", "PROCEDURE", "DIVISION", "SECTION", "PROGRAM-ID", "END", "PROGRAM", "WORKING-STORAGE", "FILE", "LINKAGE",
            "FD", "SELECT", "ASSIGN", "TO", "PERFORM", "THRU", "UNTIL", "VARYING", "TIMES", "CALL", "USING", "GO", "EXEC", "END-EXEC", "OCCURS", "REDEFINES", "PIC",
            "PICTURE", "IS", "COMP-3", "VALUE", "FILLER", "01", "05", "49", "66", "77", "88", "99", "0", "A", "B-C", "FOO", "TIMEOUT", "GOBACK", "'LIT'", "X'00'",
            ".", ".", ".", "(", ")", ",", ":", "\u0001", "\ud800", "EXEC SQL SELECT A FROM T END-EXEC", "EXEC CICS LINK PROGRAM('X') END-EXEC", "EXEC CICS", "EXEC SQL INCLUDE",
        ];
        for (var round = 0; round < 200; round++)
        {
            var count = rng.Next(0, 80);
            var line = string.Join(" ", Enumerable.Range(0, count).Select(_ => vocabulary[rng.Next(vocabulary.Length)]));
            var ctx = SyntaxKit.Context(out _);
            var tokens = SyntaxPhases.Scan(ctx, SyntaxKit.Source("a.cbl", line, line), SyntaxKit.Profile);
            var parsed = SyntaxPhases.Parse(ctx, tokens, SyntaxKit.Profile);
            var linked = SyntaxPhases.Link(ctx, [parsed]);
            _ = SyntaxPhases.Emit(ctx, linked);
        }
    }

    [Fact]
    public void ParseNeverThrowsForRandomRawTokenLists()
    {
        var rng = new Random(7);
        var kinds = Enum.GetValues<TokenKind>();
        string[] texts = ["PERFORM", "CALL", "GO", "TO", "SECTION", "DIVISION", "PROCEDURE", "DATA", "PROGRAM-ID", "END", "PROGRAM", "01", "A", ".", "'X'", "EXEC SQL", "FD", "SELECT", "", "88", "PIC"];
        for (var round = 0; round < 200; round++)
        {
            var tokens = Enumerable.Range(0, rng.Next(0, 60)).Select(i =>
                new Token(kinds[rng.Next(kinds.Length)], texts[rng.Next(texts.Length)], new SourceSpan("a.cbl", 1, 1 + i, 1, 2 + i))).ToList();
            var ctx = SyntaxKit.Context(out _);
            _ = SyntaxPhases.Parse(ctx, new TokenStream("a.cbl", tokens, []), SyntaxKit.Profile);
        }
    }
}

internal static class Dump
{
    public static string Of(object o) => System.Text.Json.JsonSerializer.Serialize(o, o.GetType());
}
