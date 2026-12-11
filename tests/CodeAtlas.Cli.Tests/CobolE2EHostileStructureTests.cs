using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "structure": very long names, duplicates, PERFORM cycles and a PERFORM THRU over more than 10,000 paragraphs, the same file under two formats.</summary>
public class CobolE2EHostileStructureTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private const string FreeConfig = """{"analyzers":{"cobol":{"overrides":[{"paths":["free/**"],"sourceFormat":"free"}]}}}""";

    [Fact]
    public async Task Very_long_names_duplicates_and_perform_cycles_are_cut_or_renamed_and_keep_the_other_facts()
    {
        string N(char c) => new(c, 5000);
        var thru = F(["IDENTIFICATION DIVISION.", "PROGRAM-ID. THRUP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    PERFORM P00001 THRU P10200.", "    GOBACK.",
            .. Enumerable.Range(1, 10_200).SelectMany(i => new[] { $"P{i:D5}.", "    CONTINUE." })]);
        var files = new (string, string)[]
        {
            ("free/long.cbl", $"IDENTIFICATION DIVISION.\nPROGRAM-ID. {N('P')}.\nDATA DIVISION.\nWORKING-STORAGE SECTION.\n01 {N('D')} PIC X.\nCOPY {N('C')}.\n" +
                $"PROCEDURE DIVISION.\n{N('Q')}.\n    CALL '{N('K')}'.\n    EXEC SQL SELECT A FROM {N('T')} END-EXEC.\n    GOBACK.\n"),
            ("d/dup1.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. DUPP.", "PROCEDURE DIVISION.", "PARA-A.", "    CONTINUE.", "PARA-A.", "    CONTINUE.")),
            ("d/dup2.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. DUPP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    GOBACK.")),
            ("d/dup-same-file.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. TWICE.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    CALL 'DUPP'.", "    GOBACK.",
                "IDENTIFICATION DIVISION.", "PROGRAM-ID. TWICE.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    GOBACK.")),
            ("p/cycle.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. CYCLEP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    PERFORM A-PARA.", "    GOBACK.",
                "A-PARA.", "    PERFORM B-PARA.", "    PERFORM A-PARA.", "B-PARA.", "    PERFORM A-PARA.", "    GO TO A-PARA.")),
            ("p/thru.cbl", thru),
        };
        var repo = Repo(FreeConfig, files);
        var (g, _) = await Check(cli, repo, "structure", false, "cobol.duplicate-program", "cobol.duplicate-paragraph", "cobol.perform-range-too-large");
        var soft = new Soft();
        var longIds = g.Nodes.Where(n => n.Extractor == "cobol" && n.Id.StartsWith("cobol::free/long.cbl#P", StringComparison.Ordinal)).ToList();
        soft.True(longIds.Count(n => n.Kind == "callable") >= 2, $"[long names] program and paragraph nodes missing; saw: {Describe(g, "free/long.cbl")}");
        soft.True(longIds.Any(n => n.Kind == "field"), "[long names] no data item node");
        soft.True(g.Nodes.All(n => n.Id.Length <= 2048), "[long names] a node id is longer than 2048 chars");
        soft.True(g.Nodes.Any(n => n.Id.StartsWith("ext::sql:table:T", StringComparison.Ordinal)), "[long names] no external SQL table node");
        soft.True(g.Nodes.Any(n => n.Id.StartsWith("ext::cobol:program:K", StringComparison.Ordinal)), "[long names] no external call target node");
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.copy-missing" && d.Span?.FilePath == "free/long.cbl"), "[long copy name] no cobol.copy-missing");
        soft.True(g.Diagnostics.Where(d => d.Code.StartsWith("cobol.", StringComparison.Ordinal)).All(d => d.Message.Length <= 2048), "[long names] a message is over 2048 chars");
        soft.True(HasNode(g, "cobol::d/dup1.cbl#DUPP/P:PARA-A") && HasNode(g, "cobol::d/dup1.cbl#DUPP/P:PARA-A#2"), "[dup paragraph] the second PARA-A is not renamed");
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.duplicate-program" && d.Span?.FilePath is "d/dup2.cbl" or "d/dup1.cbl" or "d/dup-same-file.cbl"), "[dup program] no diagnostic on a file of the case");
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.call-ambiguous"), "[dup program] CALL 'DUPP' with two candidates gives no cobol.call-ambiguous");
        soft.True(HasNode(g, "cobol::p/cycle.cbl#CYCLEP/P:A-PARA") && HasNode(g, "cobol::p/cycle.cbl#CYCLEP/P:B-PARA"), "[perform cycle] paragraph nodes missing");
        soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From.EndsWith("/P:A-PARA", StringComparison.Ordinal) && e.To.EndsWith("/P:B-PARA", StringComparison.Ordinal)), "[perform cycle] A to B edge missing");
        soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From.EndsWith("/P:B-PARA", StringComparison.Ordinal) && e.To.EndsWith("/P:A-PARA", StringComparison.Ordinal)), "[perform cycle] B to A edge missing");
        soft.True(HasNode(g, "cobol::p/thru.cbl#THRUP/P:P10200"), "[perform thru] the 10,200th paragraph is missing");
        soft.True(g.Edges.Count(e => e.Kind == "calls" && e.From == "cobol::p/thru.cbl#THRUP/P:MAIN-PARA") <= 1_000, "[perform thru] more than 1,000 edges from one PERFORM THRU");
        soft.Done();
    }

    private const string FreeSource = "IDENTIFICATION DIVISION.\nPROGRAM-ID. SAMEP.\nPROCEDURE DIVISION.\nMAIN-PARA.\n    PERFORM OTHER-PARA.\n    GOBACK.\nOTHER-PARA.\n    CALL 'SAMESUB'.\n";

    [Fact]
    public async Task The_same_file_under_a_fixed_and_a_free_override_scans_both_ways_with_different_ids()
    {
        var fixedRepo = Repo("""{"analyzers":{"cobol":{"sourceFormat":"fixed"}}}""", ("s/same.cbl", FreeSource));
        var freeRepo = Repo("""{"analyzers":{"cobol":{"sourceFormat":"free"}}}""", ("s/same.cbl", FreeSource));
        var (gFixed, runFixed) = await Check(cli, fixedRepo, "same-file as fixed", false);
        var (gFree, runFree) = await Check(cli, freeRepo, "same-file as free", false);
        Assert.NotEqual(runFixed.Id, runFree.Id);
        Assert.True(HasNode(gFree, "cobol::s/same.cbl#SAMEP/P:OTHER-PARA"), "[free] OTHER-PARA missing");
        Assert.True(gFree.Edges.Any(e => e.To == "ext::cobol:program:SAMESUB"), "[free] the CALL edge is missing");
        Assert.True(gFixed.Nodes.Count(n => n.Id.StartsWith("cobol::s/same.cbl#", StringComparison.Ordinal)) < gFree.Nodes.Count(n => n.Id.StartsWith("cobol::s/same.cbl#", StringComparison.Ordinal)),
            "[fixed] the free-format file as fixed format is not degraded");
    }
}
