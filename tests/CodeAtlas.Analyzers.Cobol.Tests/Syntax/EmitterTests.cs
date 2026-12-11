using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class EmitterTests
{
    private static GraphFragment Emit(params (string Path, string[] Lines)[] files) => SyntaxKit.Emit(files);

    private static (string, string[]) Prog(string path, string name, params string[] procedure) => (path, SyntaxKit.Program(name, procedure));

    private static Node N(GraphFragment f, string id) => SyntaxKit.Node(f, id);

    private static Edge E(GraphFragment f, string kind, string from, string to) => Assert.Single(f.Edges, e => e.Kind == kind && e.From == from && e.To == to);

    private static string Facets(IReadOnlyDictionary<string, string> f) => string.Join(",", f.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));

    private const string P = "cobol::a.cbl#ORDERS";

    // ---- nodes

    [Fact]
    public void An88AfterA77HasTheIdUnderThe77ItemAndAContainsEdgeFromIt()
    {
        var f = Emit(("a.cbl", ["IDENTIFICATION DIVISION.", "PROGRAM-ID. ORDERS.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
            "77 W-A PIC X.", "   88 W-A-YES VALUE 'Y'.", "PROCEDURE DIVISION.", "  EXIT."]));
        N(f, P + "/D:W-A/D:W-A-YES");
        E(f, "contains", P + "/D:W-A", P + "/D:W-A/D:W-A-YES");
        E(f, "contains", P, P + "/D:W-A");
    }


    [Fact]
    public void FileProgramSectionAndParagraphNodesWithSpansAndFacets()
    {
        var f = Emit(Prog("src/a.cbl", "orders", "MAIN SECTION.", "M1.", "  EXIT.", "LOOSE.", "  EXIT."));
        var file = N(f, "file::src/a.cbl");
        Assert.Equal((NodeKinds.File, "a.cbl", null), (file.Kind, file.Name, file.Span));
        Assert.Equal("cobol", file.Extractor);
        Assert.Equal("0.1.0", file.ExtractorVersion);
        var prog = N(f, "cobol::src/a.cbl#ORDERS");
        Assert.Equal((NodeKinds.Callable, "ORDERS", "cobol.kind=program"), (prog.Kind, prog.Name, Facets(prog.Facets)));
        Assert.Equal(new SourceSpan("src/a.cbl", 2, 13, 2, 19), prog.Span);
        var sec = N(f, "cobol::src/a.cbl#ORDERS/S:MAIN");
        Assert.Equal("cobol.kind=section", Facets(sec.Facets));
        Assert.Equal(new SourceSpan("src/a.cbl", 4, 1, 4, 5), sec.Span);
        var para = N(f, "cobol::src/a.cbl#ORDERS/S:MAIN/P:M1");
        Assert.Equal(("M1", "cobol.kind=paragraph"), (para.Name, Facets(para.Facets)));
        Assert.Equal(new SourceSpan("src/a.cbl", 5, 1, 5, 3), para.Span);
    }

    [Fact]
    public void ContainsEdgesCarryTheSpanOfTheToNode()
    {
        var f = Emit(Prog("a.cbl", "ORDERS", "MAIN SECTION.", "M1.", "  EXIT.", "M2.", "  EXIT."));
        var fileToProg = E(f, "contains", "file::a.cbl", P);
        Assert.Equal(N(f, P).Span, fileToProg.Span);
        Assert.Equal(Confidence.Exact, fileToProg.Confidence);
        Assert.Equal("cobol", fileToProg.Extractor);
        var toSection = E(f, "contains", P, P + "/S:MAIN");
        Assert.Equal(N(f, P + "/S:MAIN").Span, toSection.Span);
        E(f, "contains", P + "/S:MAIN", P + "/S:MAIN/P:M1");
        E(f, "contains", P + "/S:MAIN", P + "/S:MAIN/P:M2");
    }

    [Fact]
    public void ParagraphsOutsideSectionsAreContainedByTheProgram()
    {
        var f = Emit(Prog("a.cbl", "ORDERS", "M1.", "  EXIT."));
        E(f, "contains", P, P + "/P:M1");
    }

    // ---- data items

    private static GraphFragment Data(params string[] data) =>
        Emit(("a.cbl", new[] { "IDENTIFICATION DIVISION.", "PROGRAM-ID. ORDERS.", "DATA DIVISION.", "WORKING-STORAGE SECTION." }.Concat(data).ToArray()));

    [Fact]
    public void DataItemIdsFacetsAndContainsEdges()
    {
        var f = Data("77 WS-COUNT PIC 9(4) VALUE 0.", "01 WS-FLAGS.", "   05 WS-STATUS PIC X.", "      88 ORD-OPEN VALUE 'O'.", "   05 WS-TOTAL PIC S9(7)V99 COMP-3.",
            "   05 WS-TOTAL-X REDEFINES WS-TOTAL PIC X(5).", "   05 WS-TABLE PIC 9(3) OCCURS 5 TIMES.");
        var count = N(f, P + "/D:WS-COUNT");
        Assert.Equal((NodeKinds.Field, "WS-COUNT"), (count.Kind, count.Name));
        Assert.Equal("cobol.area=working-storage,cobol.level=77,cobol.pic=9(4)", Facets(count.Facets));
        Assert.Equal(new SourceSpan("a.cbl", 5, 4, 5, 12), count.Span);
        Assert.Equal("cobol.area=working-storage,cobol.level=1", Facets(N(f, P + "/D:WS-FLAGS").Facets));
        Assert.Equal("cobol.area=working-storage,cobol.level=88", Facets(N(f, P + "/D:WS-FLAGS/D:WS-STATUS/D:ORD-OPEN").Facets));
        Assert.Equal("cobol.area=working-storage,cobol.level=5,cobol.pic=S9(7)V99,cobol.usage=COMP-3", Facets(N(f, P + "/D:WS-FLAGS/D:WS-TOTAL").Facets));
        Assert.Equal("cobol.area=working-storage,cobol.level=5,cobol.pic=X(5),cobol.redefines=WS-TOTAL", Facets(N(f, P + "/D:WS-FLAGS/D:WS-TOTAL-X").Facets));
        Assert.Equal("cobol.area=working-storage,cobol.level=5,cobol.occurs=5,cobol.pic=9(3)", Facets(N(f, P + "/D:WS-FLAGS/D:WS-TABLE").Facets));
        E(f, "contains", P, P + "/D:WS-COUNT");
        E(f, "contains", P, P + "/D:WS-FLAGS");
        var toItem = E(f, "contains", P + "/D:WS-FLAGS", P + "/D:WS-FLAGS/D:WS-STATUS");
        Assert.Equal(N(f, P + "/D:WS-FLAGS/D:WS-STATUS").Span, toItem.Span);
        E(f, "contains", P + "/D:WS-FLAGS/D:WS-STATUS", P + "/D:WS-FLAGS/D:WS-STATUS/D:ORD-OPEN");
    }

    [Fact]
    public void FillerAndDuplicateNamesGetAnOrdinalWithinTheParent()
    {
        var f = Data("01 REC.", "   05 FILLER PIC X.", "   05 A PIC X.", "   05 FILLER PIC X.", "   05 A PIC X.", "   05 A PIC X.", "01 FILLER PIC X.", "01 FILLER PIC X.");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:REC/D:FILLER#1" && n.Name == "FILLER");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:REC/D:FILLER#2");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:REC/D:A");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:REC/D:A#2" && n.Name == "A");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:REC/D:A#3");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:FILLER#1");
        Assert.Contains(f.Nodes, n => n.Id == P + "/D:FILLER#2");
        Assert.Equal(f.Nodes.Count, f.Nodes.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public void AreaFacetNamesFollowTheContract()
    {
        var f = Emit(("a.cbl", ["IDENTIFICATION DIVISION.", "PROGRAM-ID. ORDERS.", "DATA DIVISION.", "FILE SECTION.", "01 F1 PIC X.", "WORKING-STORAGE SECTION.", "01 W1 PIC X.",
            "LOCAL-STORAGE SECTION.", "01 L1 PIC X.", "LINKAGE SECTION.", "01 K1 PIC X."]));
        Assert.Equal(["file", "working-storage", "local-storage", "linkage"], new[] { "F1", "W1", "L1", "K1" }.Select(n => N(f, P + "/D:" + n).Facets["cobol.area"]));
    }

    [Fact]
    public void CopybookItemsUseTheIncludingProgramPathAndSpansPointIntoTheCopybook()
    {
        var src = SyntaxKit.Mixed("src/a.cbl",
            ("src/a.cbl", 1, "IDENTIFICATION DIVISION."), ("src/a.cbl", 2, "PROGRAM-ID. ORDERS."), ("src/a.cbl", 3, "DATA DIVISION."), ("src/a.cbl", 4, "WORKING-STORAGE SECTION."),
            ("copy/R.cpy", 2, "01  ORD-REC."), ("copy/R.cpy", 3, "    05  ORD-ID  PIC 9(8)."));
        var ctx = SyntaxKit.Context(out _);
        var f = SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, [SyntaxPhases.Parse(ctx, SyntaxPhases.Scan(ctx, src, SyntaxKit.Profile), SyntaxKit.Profile)]));
        var item = N(f, "cobol::src/a.cbl#ORDERS/D:ORD-REC/D:ORD-ID");
        Assert.Equal("cobol.area=working-storage,cobol.copybook=copy/R.cpy,cobol.level=5,cobol.pic=9(8)", Facets(item.Facets));
        Assert.Equal(new SourceSpan("copy/R.cpy", 3, 9, 3, 15), item.Span);
        Assert.Equal(item.Span, E(f, "contains", "cobol::src/a.cbl#ORDERS/D:ORD-REC", item.Id).Span);
        Assert.DoesNotContain(f.Nodes, n => n.Id.StartsWith("cobol::copy/", StringComparison.Ordinal));
    }

    // ---- calls

    private static GraphFragment Proc(params string[] procedure) => Emit(Prog("a.cbl", "ORDERS", new[] { "MAIN-PARA." }.Concat(procedure).ToArray()));

    private const string Main = P + "/P:MAIN-PARA";

    [Fact]
    public void PerformEdgesCarryTheFormTheSpanAndThruGivesOneEdgePerParagraph()
    {
        var f = Proc("    PERFORM A1", "    PERFORM B1 THRU D1", "    PERFORM A1 3 TIMES", "    PERFORM A1 UNTIL X > 1", "    PERFORM A1 VARYING I FROM 1 BY 1 UNTIL I > 3", "    PERFORM SEC1.",
            "A1.", "  EXIT.", "B1.", "  EXIT.", "C1.", "  EXIT.", "D1.", "  EXIT.", "SEC1 SECTION.", "S1.", "  EXIT.");
        var calls = f.Edges.Where(e => e.Kind == "calls" && e.From == Main).ToList();
        Assert.Equal(8, calls.Count);
        var simple = calls[0];
        Assert.Equal(P + "/P:A1", simple.To);
        Assert.Equal(("cobol.perform=simple", Confidence.Exact), (Facets(simple.Facets), simple.Confidence));
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 15), simple.Span);
        var thru = calls.Where(e => Facets(e.Facets) == "cobol.perform=thru").ToList();
        Assert.Equal([P + "/P:B1", P + "/P:C1", P + "/P:D1"], thru.Select(e => e.To).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Single(thru.Select(e => e.Span).Distinct());
        Assert.Contains(calls, e => Facets(e.Facets) == "cobol.perform=times");
        Assert.Contains(calls, e => Facets(e.Facets) == "cobol.perform=until");
        Assert.Contains(calls, e => Facets(e.Facets) == "cobol.perform=varying");
        Assert.Single(calls, e => e.To == P + "/S:SEC1");
    }

    [Fact]
    public void CallEdgesExactUnresolvedAndDynamic()
    {
        var f = Emit(Prog("a.cbl", "ORDERS", "MAIN-PARA.", "    CALL 'PRICING' USING X", "    CALL 'MISSING1'", "    CALL WS-PROG-NAME"), Prog("b.cbl", "PRICING"));
        var exact = E(f, "calls", Main, "cobol::b.cbl#PRICING");
        Assert.Equal(("cobol.call=static", Confidence.Exact), (Facets(exact.Facets), exact.Confidence));
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 19), exact.Span);
        var missing = E(f, "calls", Main, "ext::cobol:program:MISSING1");
        Assert.Equal(("cobol.call=static", Confidence.Unresolved), (Facets(missing.Facets), missing.Confidence));
        var dynamic = E(f, "calls", Main, "ext::cobol:program:WS-PROG-NAME");
        Assert.Equal(("cobol.call=dynamic", Confidence.Unresolved), (Facets(dynamic.Facets), dynamic.Confidence));
        var ext = N(f, "ext::cobol:program:MISSING1");
        Assert.Equal((NodeKinds.External, "MISSING1", null), (ext.Kind, ext.Name, ext.Span));
        Assert.Empty(ext.Facets);
        N(f, "ext::cobol:program:WS-PROG-NAME");
        Assert.DoesNotContain(f.Nodes, n => n.Id == "ext::cobol:program:PRICING");
    }

    [Fact]
    public void AmbiguousCallGivesAHeuristicEdgeToEachCandidate()
    {
        var (f, d) = SyntaxKit.Pipeline(null, Prog("a.cbl", "ORDERS", "MAIN-PARA.", "    CALL 'DUP'"), Prog("y/b.cbl", "DUP"), Prog("x/b.cbl", "DUP"));
        var edges = f.Edges.Where(e => e.Kind == "calls").ToList();
        Assert.Equal(["cobol::x/b.cbl#DUP", "cobol::y/b.cbl#DUP"], edges.Select(e => e.To));
        Assert.All(edges, e => Assert.Equal(Confidence.Heuristic, e.Confidence));
        Assert.Equal("cobol.call-ambiguous", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void GoToGivesAReferencesEdgeWithTheGotoFacet()
    {
        var f = Proc("    GO TO DONE-PARA.", "DONE-PARA.", "  EXIT.");
        var e = E(f, "references", Main, P + "/P:DONE-PARA");
        Assert.Equal(("cobol.goto=true", Confidence.Exact), (Facets(e.Facets), e.Confidence));
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 5, 20), e.Span);
        Assert.DoesNotContain(f.Edges, x => x.Kind == "calls" && x.To == P + "/P:DONE-PARA");
    }

    [Fact]
    public void StatementsOutsideParagraphsStartAtTheProgramNode()
    {
        var f = Emit(("a.cbl", SyntaxKit.Program("ORDERS", "  CALL 'X'.")));
        E(f, "calls", P, "ext::cobol:program:X");
    }

    [Fact]
    public void SqlReferencesWithTheSqlFacetAndTheExternalTableNodes()
    {
        var f = Proc("    EXEC SQL", "        SELECT COUNT(*) INTO :C", "          FROM ORDERS_T O JOIN CUSTOMERS_T C", "    END-EXEC.", "    EXEC SQL INSERT INTO ORDERS_T (A) VALUES (:X) END-EXEC.",
            "    EXEC SQL UPDATE CUSTOMERS_T SET A = 1 END-EXEC.", "    EXEC SQL DELETE FROM ORDERS_T END-EXEC.", "    EXEC SQL MERGE INTO T9 USING T8 ON 1 = 1 END-EXEC.", "    EXEC SQL DECLARE C1 CURSOR FOR SELECT A FROM T7 END-EXEC.");
        var refs = f.Edges.Where(e => e.Kind == "references" && e.From == Main).ToList();
        var select = Assert.Single(refs, e => e.To == "ext::sql:table:ORDERS_T" && Facets(e.Facets) == "cobol.sql=select");
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 8, 13), select.Span);
        Assert.Equal(Confidence.Exact, select.Confidence);
        Assert.Contains(refs, e => e.To == "ext::sql:table:CUSTOMERS_T" && Facets(e.Facets) == "cobol.sql=select");
        Assert.Contains(refs, e => e.To == "ext::sql:table:ORDERS_T" && Facets(e.Facets) == "cobol.sql=insert");
        Assert.Contains(refs, e => e.To == "ext::sql:table:CUSTOMERS_T" && Facets(e.Facets) == "cobol.sql=update");
        Assert.Contains(refs, e => e.To == "ext::sql:table:ORDERS_T" && Facets(e.Facets) == "cobol.sql=delete");
        Assert.Contains(refs, e => e.To == "ext::sql:table:T9" && Facets(e.Facets) == "cobol.sql=merge");
        Assert.Contains(refs, e => e.To == "ext::sql:table:T7" && Facets(e.Facets) == "cobol.sql=declare");
        Assert.Equal((NodeKinds.External, "ORDERS_T"), (N(f, "ext::sql:table:ORDERS_T").Kind, N(f, "ext::sql:table:ORDERS_T").Name));
    }

    [Fact]
    public void ADeclareCursorInWorkingStorageIsReferencedByTheProgramNode()
    {
        var f = Emit(("a.cbl", ["IDENTIFICATION DIVISION.", "PROGRAM-ID. ORDERS.", "DATA DIVISION.", "WORKING-STORAGE SECTION.",
            "    EXEC SQL DECLARE C1 CURSOR FOR SELECT A FROM T3 END-EXEC.", "01 W PIC X.", "PROCEDURE DIVISION.", "MAIN-PARA.", "  EXIT."]));
        var r = Assert.Single(f.Edges, e => e.Kind == "references" && e.To == "ext::sql:table:T3");
        Assert.Equal(P, r.From);
        Assert.Equal("cobol.sql=declare", Facets(r.Facets));
    }

    [Fact]
    public void CicsCallsAndReferences()
    {
        var f = Emit(Prog("a.cbl", "ORDERS", "MAIN-PARA.", "    EXEC CICS LINK PROGRAM('AUDITLOG')", "         COMMAREA(WS-MESSAGE) END-EXEC", "    EXEC CICS XCTL PROGRAM('ORDERS2') END-EXEC",
            "    EXEC CICS READ FILE('ORDFILE') INTO(R) END-EXEC", "    EXEC CICS START TRANSID('ORD2') END-EXEC", "    EXEC CICS WRITEQ TD QUEUE('AUDQ') FROM(A) END-EXEC",
            "    EXEC CICS LINK PROGRAM(WS-V) END-EXEC"), Prog("b.cbl", "AUDITLOG"));
        var link = E(f, "calls", Main, "cobol::b.cbl#AUDITLOG");
        Assert.Equal(("cobol.call=static", Confidence.Exact), (Facets(link.Facets), link.Confidence));
        Assert.Equal(new SourceSpan("a.cbl", 5, 5, 6, 39), link.Span);
        var xctl = E(f, "calls", Main, "ext::cics:program:ORDERS2");
        Assert.Equal(("cobol.call=static", Confidence.Exact), (Facets(xctl.Facets), xctl.Confidence));
        Assert.Equal("cobol.cics=read", Facets(E(f, "references", Main, "ext::cics:file:ORDFILE").Facets));
        Assert.Equal("cobol.cics=start", Facets(E(f, "references", Main, "ext::cics:transid:ORD2").Facets));
        Assert.Equal("cobol.cics=writeq", Facets(E(f, "references", Main, "ext::cics:queue:AUDQ").Facets));
        var dyn = E(f, "calls", Main, "ext::cobol:program:WS-V");
        Assert.Equal(("cobol.call=dynamic", Confidence.Unresolved), (Facets(dyn.Facets), dyn.Confidence));
        Assert.DoesNotContain(f.Nodes, n => n.Id == "ext::cics:program:AUDITLOG");
        Assert.DoesNotContain(f.Edges, e => e.Kind == "calls" && e.To.StartsWith("ext::cics:file", StringComparison.Ordinal));
    }

    [Fact]
    public void SelectGivesAReferencesEdgeFromTheProgramToTheAssignName()
    {
        var f = Emit(("a.cbl", ["IDENTIFICATION DIVISION.", "PROGRAM-ID. ORDERS.", "ENVIRONMENT DIVISION.", "FILE-CONTROL.", "    SELECT ORDER-FILE ASSIGN TO ORDDD",
            "        ORGANIZATION IS INDEXED", "        ACCESS MODE IS DYNAMIC.", "    SELECT REPORT-FILE ASSIGN TO RPTDD", "        ORGANIZATION IS SEQUENTIAL."]));
        var a = E(f, "references", P, "ext::cobol:file:ORDDD");
        Assert.Equal("cobol.access=DYNAMIC,cobol.organization=INDEXED,cobol.select=ORDER-FILE", Facets(a.Facets));
        Assert.Equal(("a.cbl", 5, 5, 7, 31), (a.Span!.FilePath, a.Span.StartLine, a.Span.StartColumn, a.Span.EndLine, a.Span.EndColumn));
        Assert.Equal("cobol.organization=SEQUENTIAL,cobol.select=REPORT-FILE", Facets(E(f, "references", P, "ext::cobol:file:RPTDD").Facets));
        Assert.DoesNotContain(f.Nodes, n => n.Id == "ext::cobol:file:ORDER-FILE");
        Assert.Equal(NodeKinds.External, N(f, "ext::cobol:file:ORDDD").Kind);
    }

    [Fact]
    public void CopyReferencesGiveDependsOnEdgesBetweenFileNodes()
    {
        var span = new SourceSpan("src/a.cbl", 5, 1, 5, 14);
        var resolved = new CopyReference("ORDREC", "src/a.cbl", span, "copy/ORDREC.cpy", false, []);
        var missing = new CopyReference("NOPE", "src/a.cbl", span with { StartLine = 6, EndLine = 6 }, null, false, []);
        var chain = new CopyReference("DATES", "copy/ORDREC.cpy", new SourceSpan("copy/ORDREC.cpy", 5, 12, 5, 22), "copy/DATES.cpy", false, []);
        var ctx = SyntaxKit.Context(out _);
        var a = new ParsedFile("src/a.cbl", [], [resolved, missing, resolved]);
        var b = new ParsedFile("copy/ORDREC.cpy", [], [chain]);
        var f = SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, [a, b]));
        var e = E(f, "depends_on", "file::src/a.cbl", "file::copy/ORDREC.cpy");
        Assert.Equal(("cobol.copy=ORDREC", Confidence.Exact, span), (Facets(e.Facets), e.Confidence, e.Span));
        E(f, "depends_on", "file::copy/ORDREC.cpy", "file::copy/DATES.cpy");
        Assert.Equal(2, f.Edges.Count(x => x.Kind == "depends_on"));
        Assert.Contains(f.Nodes, n => n.Id == "file::copy/DATES.cpy");
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("NOPE", StringComparison.Ordinal));
    }

    // ---- whole answer

    private static GraphFragment Mixture() => Emit(
        Prog("src/a.cbl", "A", "S SECTION.", "P1.", "  PERFORM P2 THRU P3.", "  CALL 'B'.", "  CALL WS-X.", "  GO TO P3.", "  EXEC SQL SELECT 1 INTO :X FROM T1 END-EXEC.", "P2.", "  EXIT.", "P3.", "  EXIT."),
        Prog("src/b.cbl", "B", "Q1.", "  EXEC CICS LINK PROGRAM('A') END-EXEC."));

    [Fact]
    public void TheFragmentValidatesHasUniqueIdsAndNoDanglingEdges()
    {
        var f = Mixture();
        Assert.Empty(SchemaValidator.Validate(f));
        var ids = f.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        var set = ids.ToHashSet();
        Assert.All(f.Edges, e => { Assert.Contains(e.From, set); Assert.Contains(e.To, set); });
        Assert.All(f.Nodes, n => Assert.Equal("cobol", n.Extractor));
        Assert.All(f.Edges, e => Assert.Equal("cobol", e.Extractor));
    }

    [Fact]
    public void NodesAndEdgesAreSortedOrdinal()
    {
        var f = Mixture();
        Assert.Equal(f.Nodes.Select(n => n.Id).OrderBy(x => x, StringComparer.Ordinal), f.Nodes.Select(n => n.Id));
        var keys = f.Edges.Select(e => (e.From, e.To, e.Kind)).ToList();
        Assert.Equal(keys.OrderBy(k => k.From, StringComparer.Ordinal).ThenBy(k => k.To, StringComparer.Ordinal).ThenBy(k => k.Kind, StringComparer.Ordinal), keys);
    }

    [Fact]
    public void SameInputTwiceGivesEqualFragments() => Assert.Equal(Dump.Of(Mixture()), Dump.Of(Mixture()));

    [Fact]
    public void TheOrderOfTheInputFilesDoesNotChangeTheFragment()
    {
        var files = new[]
        {
            Prog("src/a.cbl", "A", "P1.", "  CALL 'B'.", "  CALL 'D'."), Prog("src/b.cbl", "B", "Q1.", "  CALL 'A'."),
            Prog("x/d.cbl", "D", "R1.", "  EXIT."), Prog("y/d.cbl", "D", "R2.", "  EXIT."),
        };
        Assert.Equal(Dump.Of(Emit(files)), Dump.Of(Emit(files.Reverse().ToArray())));
        Assert.Equal(Dump.Of(Emit(files)), Dump.Of(Emit(files[2], files[0], files[3], files[1])));
    }

    [Fact]
    public void EmptyInputGivesAnEmptyFragment()
    {
        var ctx = SyntaxKit.Context(out _);
        var f = SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, []));
        Assert.Empty(f.Nodes);
        Assert.Empty(f.Edges);
    }

    // ---- budgets

    [Fact]
    public void NodeBudgetStopsAddingWithOneDiagnosticAndNoDanglingEdges()
    {
        var (f, d) = SyntaxKit.Pipeline(BudgetLimits.Default with { Nodes = 6 },
            Prog("a.cbl", "A", "P1.", "  PERFORM P2.", "  CALL 'X'.", "P2.", "  EXIT.", "P3.", "  EXIT.", "P4.", "  EXIT."));
        Assert.Equal(6, f.Nodes.Count);
        Assert.Equal("cobol.answer-too-large", Assert.Single(d.ToList()).Code);
        var ids = f.Nodes.Select(n => n.Id).ToHashSet();
        Assert.All(f.Edges, e => { Assert.Contains(e.From, ids); Assert.Contains(e.To, ids); });
    }

    [Fact]
    public void EdgeBudgetStopsAddingWithOneDiagnosticAndKeepsTheNodesAdded()
    {
        var (f, d) = SyntaxKit.Pipeline(BudgetLimits.Default with { Edges = 3 },
            Prog("a.cbl", "A", "P1.", "  PERFORM P2.", "  CALL 'X'.", "P2.", "  EXIT.", "P3.", "  EXIT."));
        Assert.True(f.Edges.Count <= 3);
        Assert.Equal("cobol.answer-too-large", Assert.Single(d.ToList()).Code);
        var ids = f.Nodes.Select(n => n.Id).ToHashSet();
        Assert.All(f.Edges, e => { Assert.Contains(e.From, ids); Assert.Contains(e.To, ids); });
    }

    [Fact]
    public void AnswerSizeBudgetStopsAddingWithOneDiagnostic()
    {
        var (f, d) = SyntaxKit.Pipeline(BudgetLimits.Default with { AnswerBytes = 600 },
            Prog("a.cbl", "A", "P1.", "  PERFORM P2.", "P2.", "  EXIT.", "P3.", "  EXIT."));
        Assert.Equal("cobol.answer-too-large", Assert.Single(d.ToList()).Code);
        Assert.True(f.Nodes.Count < 6);
    }

    [Fact]
    public void BudgetPartialAnswerIsDeterministic()
    {
        var limits = BudgetLimits.Default with { Nodes = 5 };
        var file = Prog("a.cbl", "A", "P1.", "  PERFORM P2.", "P2.", "  EXIT.", "P3.", "  EXIT.");
        Assert.Equal(Dump.Of(SyntaxKit.Pipeline(limits, file).Fragment), Dump.Of(SyntaxKit.Pipeline(limits, file).Fragment));
    }

    [Fact]
    public void NoMessageContainsAnAbsolutePath()
    {
        var (_, d) = SyntaxKit.Pipeline(BudgetLimits.Default with { Nodes = 2 }, Prog("a.cbl", "A", "P1.", "  CALL 'DUP'.", "  EXIT."), Prog("b.cbl", "DUP"), Prog("c.cbl", "DUP"));
        Assert.All(d.ToList(), x => Assert.DoesNotContain("/Users", x.Message, StringComparison.Ordinal));
        Assert.All(d.ToList(), x => Assert.DoesNotContain("/nonexistent-root", x.Message, StringComparison.Ordinal));
    }
}
