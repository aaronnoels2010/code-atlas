using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "comments and cuts": comments that are not closed by a newline, a literal that holds a comment marker, and files cut in the middle of the PROCEDURE DIVISION.
/// Through the real CLI: exit 0, the clean COBOL and C# facts survive, and the facts before the cut stay.</summary>
public class CobolE2EHostileCommentTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private const string FreeConfig = """{"analyzers":{"cobol":{"overrides":[{"paths":["free/**"],"sourceFormat":"free"}]}}}""";

    private const string FreeHead = "IDENTIFICATION DIVISION.\nPROGRAM-ID. {0}.\nPROCEDURE DIVISION.\nMAIN-PARA.\n    CALL 'BEFORE'.\n";

    private static string FreeProg(string name, string tail) => string.Format(FreeHead, name) + tail;

    private static string FixedProg(string name, string tail) =>
        F("IDENTIFICATION DIVISION.", $"PROGRAM-ID. {name}.", "PROCEDURE DIVISION.", "PARA-A.", "    CALL 'BEFORE'.", "PARA-B.", "    CONTINUE.") + tail;

    [Fact]
    public async Task Unterminated_comments_and_files_cut_in_the_procedure_division_keep_the_clean_facts_and_the_facts_before_the_cut()
    {
        var repo = Repo(FreeConfig,
            // free format ending in a comment marker, no final newline
            ("free/eofmark.cbl", FreeProg("FEOF", "    GOBACK.\n*>")),
            // free format: an inline comment after a statement that has no period at the end of the file
            ("free/inline.cbl", FreeProg("FINL", "    GOBACK *> done")),
            // fixed format: the last line is a comment line without a newline
            ("fixed/lastcomment.cbl", FixedProg("LCOM", "       GOBACK.\n      * the last line is a comment")),
            // fixed format: a comment marker inside a literal that continues on the next line
            ("fixed/litcont.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. LITC.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    DISPLAY 'ABC *> DEF")
                .TrimEnd('\n') + "\n      -    'GHI'.\n" + F("    CALL 'AFTERLIT'.", "    GOBACK.")),
            // cut right after PERFORM
            ("fixed/cutperform.cbl", FixedProg("CUTP", "       MAIN-PARA.\n           PERFORM")),
            // cut in the middle of an EXEC SQL block
            ("fixed/cutsql.cbl", FixedProg("CUTS", "       MAIN-PARA.\n           EXEC SQL SELECT A INTO :X FROM CUSTOM")));
        var (g, _) = await Check(cli, repo, "comments and cuts", false, "cobol.exec-unterminated");
        var soft = new Soft();
        soft.True(HasNode(g, "cobol::free/eofmark.cbl#FEOF/P:MAIN-PARA"), $"[free eof marker] paragraph missing; saw: {Describe(g, "free/eofmark.cbl")}");
        soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From == "cobol::free/eofmark.cbl#FEOF/P:MAIN-PARA" && e.To == "ext::cobol:program:BEFORE"), "[free eof marker] the CALL before the marker is lost");
        soft.True(HasNode(g, "cobol::free/inline.cbl#FINL/P:MAIN-PARA"), $"[inline comment, no period] paragraph missing; saw: {Describe(g, "free/inline.cbl")}");
        soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From == "cobol::free/inline.cbl#FINL/P:MAIN-PARA" && e.To == "ext::cobol:program:BEFORE"), "[inline comment, no period] the CALL is lost");
        soft.True(HasNode(g, "cobol::fixed/lastcomment.cbl#LCOM/P:PARA-A") && HasNode(g, "cobol::fixed/lastcomment.cbl#LCOM/P:PARA-B"), $"[last comment line] paragraphs missing; saw: {Describe(g, "fixed/lastcomment.cbl")}");
        soft.True(HasNode(g, "cobol::fixed/litcont.cbl#LITC/P:MAIN-PARA"), $"[marker in literal] paragraph missing; saw: {Describe(g, "fixed/litcont.cbl")}");
        soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From == "cobol::fixed/litcont.cbl#LITC/P:MAIN-PARA" && e.To == "ext::cobol:program:AFTERLIT"), "[marker in literal] the CALL after the literal is lost (the marker must not start a comment)");
        foreach (var (file, name) in new[] { ("fixed/cutperform.cbl", "CUTP"), ("fixed/cutsql.cbl", "CUTS") })
        {
            var p = $"cobol::{file}#{name}";
            soft.True(HasNode(g, p), $"[cut {name}] the program node is missing");
            soft.True(HasNode(g, p + "/P:PARA-A") && HasNode(g, p + "/P:PARA-B") && HasNode(g, p + "/P:MAIN-PARA"), $"[cut {name}] a paragraph before the cut is missing; saw: {Describe(g, file)}");
            soft.True(g.Edges.Any(e => e.Kind == "calls" && e.From == p + "/P:PARA-A" && e.To == "ext::cobol:program:BEFORE"), $"[cut {name}] the CALL before the cut is lost");
        }
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.exec-unterminated" && d.Span?.FilePath == "fixed/cutsql.cbl"), "[cut in EXEC SQL] no cobol.exec-unterminated on the cut file");
        soft.Done();
    }
}
