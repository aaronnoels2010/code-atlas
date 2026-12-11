using System.Text;
using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "source shape": broken and odd bytes and lines in COBOL files, through the real CLI (isolated).</summary>
public class CobolE2EHostileSourceTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private static string Prog(string id, params string[] body) =>
        F(["IDENTIFICATION DIVISION.", "PROGRAM-ID. " + id + ".", "PROCEDURE DIVISION.", "MAIN-PARA.", .. body, "    GOBACK."]);

    private static byte[] U(string s) => Encoding.UTF8.GetBytes(s);

    private static byte[] BadUtf8() =>
    [
        .. U(F("IDENTIFICATION DIVISION.")), .. U("       PROGRAM-ID. BAD"), 0xC3, 0x28, 0xED, 0xA0, 0x80, 0xFF, .. U(".\n"),
        .. U(F("PROCEDURE DIVISION.", "MAIN-PARA.")), .. U("           DISPLAY '"), 0xF0, 0x28, 0x8C, 0x28, .. U("'.\n"), .. U(F("    GOBACK.")),
    ];

    private static (string Path, byte[] Bytes)[] Files()
    {
        var bin = new byte[4096];
        for (var i = 0; i < bin.Length; i++) bin[i] = (byte)(i % 7 == 0 ? 0 : i);
        var longLine = "           MOVE 'AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA' TO X. PERFORM HIDDEN-PARA.";
        return
        [
            ("h/truncated.cbl", U(F("IDENTIFICATION DIVISION.", "PROGRAM-ID. TRUNC.", "PROCEDURE DIVISION.", "A-PARA.").TrimEnd('\n') + "\n           PERFORM B-PA")),
            ("h/binary.cbl", bin),
            ("h/nul-in-text.cbl", [.. U(Prog("NULP")), 0, 0, 0, .. U("junk")]),
            ("h/col72.cbl", U(Prog("COL72P", longLine, "    PERFORM VISIBLE-PARA." + new string(' ', 60) + "PERFORM HIDDEN-PARA.") + F("VISIBLE-PARA.", "    EXIT.", "HIDDEN-PARA.", "    EXIT."))),
            ("h/literal.cbl", U(Prog("LITP", "    DISPLAY 'NEVER ENDS.", "    DISPLAY \"ALSO NOT ENDED.", "    PERFORM AFTER-LIT."))),
            ("h/comments.cbl", U(
                "      * comment before\n" + F("IDENTIFICATION DIVISION.", "PROGRAM-ID. COMMP. *> trailing", "*> odd", "PROCEDURE DIVISION.") +
                "*> col one\n*\n      *\n" + F("MAIN-PARA.", "    DISPLAY 'x *> not a comment'", "    *> only comment") + "      * between\n" + F("    GOBACK."))),
            ("h/continuation.cbl", U(string.Concat(Enumerable.Range(0, 60).Select(i => "      -    'ABC" + i + "\n")))),
            ("h/continuation-literal.cbl", U(F("IDENTIFICATION DIVISION.", "PROGRAM-ID. CONTP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    DISPLAY 'AAAA") + "      -    'BBBB'\n" + "      -    'CCCC\n" + F("    GOBACK."))),
            ("h/bom.cbl", [0xEF, 0xBB, 0xBF, .. U(Prog("BOMP"))]),
            ("h/cr-only.cbl", U(Prog("CRP").Replace("\n", "\r"))),
            ("h/mixed-eol.cbl", U(Prog("MIXP").Replace("\n", "\r\n").Replace("PROGRAM-ID. MIXP.\r\n", "PROGRAM-ID. MIXP.\n").Replace("MAIN-PARA.\r\n", "MAIN-PARA.\r"))),
            ("h/nel-u2028.cbl", U(Prog("NELP", "    DISPLAY 'A\u0085B\u2028C\u2029D'.", "    * odd\u0085 *> x\u2028"))),
            ("h/tabs.cbl", U("\tIDENTIFICATION DIVISION.\n\tPROGRAM-ID.\tTABP.\n\tPROCEDURE DIVISION.\n\tMAIN-PARA.\n\t\tDISPLAY\t'T'.\n\t\tGOBACK.\n")),
            ("h/control-names.cbl", U(Prog("CTL\u0001NAME", "    PERFORM BAD\u0007PARA.").Replace("MAIN-PARA.", "MAIN\u001bPARA."))),
            ("h/bad-utf8.cbl", BadUtf8()),
            ("h/sep-u2028.cbl", U(Prog("SEP\u2028NAME"))),
            ("h/sep-u2029.cbl", U(Prog("SEP\u2029NAME"))),
            ("h/sep-edge.cbl", U(Prog("EDGE\u2028"))),
            ("h/stray-edge.cbl", U(Prog("EDGE\u0001"))),
            ("h/exec-sql-stray.cbl", U(Prog("EXSQLP", "    EXEC SQL SELECT A FROM TAB\u0001LE END-EXEC."))),
            ("h/exec-cics-stray.cbl", U(Prog("EXCICSP", "    EXEC CICS LINK PROGRAM(PRO\u0001GRAM) END-EXEC."))),
            ("h/exec-sql-soft.cbl", U(Prog("EXSOFTP", "    EXEC SQL SELECT A FROM TAB\u2028LE END-EXEC."))),
            ("h/exec-cics-start.cbl", U(Prog("EXSTARTP", "    EXEC CICS LINK PROGRAM(\u0001PROG) END-EXEC."))),
            ("h/exec-soft-edge.cbl", U(Prog("EXEDGEP", "    EXEC SQL SELECT A FROM EDGE\u000C. END-EXEC\u000C.", "    PERFORM NEXT-PARA.", "NEXT-PARA.", "    EXIT."))),
            ("h/long-name.cbl", U(">>SOURCE FORMAT FREE\nIDENTIFICATION DIVISION.\nPROGRAM-ID. LONGP.\nPROCEDURE DIVISION.\n" + new string('Z', 3000) + ".\n    GOBACK.\n")),
        ];
    }

    [Fact]
    public async Task Broken_and_odd_source_files_keep_every_other_fact_and_give_the_expected_diagnostics()
    {
        var repo = Repo(null, Files());
        var (g, _) = await Check(cli, repo, "source-shape", false,
            "cobol.file-binary", "cobol.literal-unterminated");

        var soft = new Soft();
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.file-binary" && (d.Span?.FilePath == "h/nul-in-text.cbl" || d.Message.Contains("h/nul-in-text.cbl"))), "[nul-in-text.cbl] expected a cobol.file-binary that names the file (NUL bytes in text), none found");
        // Per case: facts that must survive the odd input (normal COBOL in an odd envelope).
        foreach (var (file, id) in new[] { ("bom.cbl", "BOMP"), ("cr-only.cbl", "CRP"), ("mixed-eol.cbl", "MIXP"), ("nel-u2028.cbl", "NELP"), ("tabs.cbl", "TABP"), ("col72.cbl", "COL72P"), ("literal.cbl", "LITP"), ("comments.cbl", "COMMP"), ("continuation-literal.cbl", "CONTP"), ("truncated.cbl", "TRUNC") })
            soft.True(HasNode(g, $"cobol::h/{file}#{id}"), $"[{file}] program node missing; saw: {Describe(g, "h/" + file)}");
        soft.True(HasNode(g, "cobol::h/bom.cbl#BOMP/P:MAIN-PARA"), "[bom.cbl] paragraph missing");
        soft.True(HasNode(g, "cobol::h/cr-only.cbl#CRP/P:MAIN-PARA"), "[cr-only.cbl] paragraph missing");
        soft.True(HasNode(g, "cobol::h/tabs.cbl#TABP/P:MAIN-PARA"), "[tabs.cbl] paragraph missing");

        // The binary file gives one binary diagnostic that names it, and no program node.
        var bin = g.Diagnostics.Where(d => d.Code == "cobol.file-binary").ToList();
        soft.True(bin.Any(d => d.Span?.FilePath == "h/binary.cbl" || d.Message.Contains("h/binary.cbl")), "[binary.cbl] diagnostic does not name the file");
        soft.True(!g.Nodes.Any(n => n.Id.StartsWith("cobol::h/binary.cbl#", StringComparison.Ordinal)), "[binary.cbl] has program facts");
        // Text past column 72 is not source text.
        soft.True(HasNode(g, "cobol::h/col72.cbl#COL72P/P:HIDDEN-PARA"), "[col72.cbl] the HIDDEN-PARA paragraph is not declared, so the test cannot see an edge to it");
        soft.True(g.Edges.Any(e => e.Extractor == "cobol" && e.Kind == "calls" && e.To == "cobol::h/col72.cbl#COL72P/P:VISIBLE-PARA"), "[col72.cbl] the PERFORM inside column 72 gave no edge");
        soft.True(!g.Edges.Any(e => e.Extractor == "cobol" && e.Kind == "calls" && e.To.Contains("HIDDEN", StringComparison.Ordinal)), "[col72.cbl] text past column 72 produced a calls edge to HIDDEN-PARA: " + string.Join(" | ", g.Edges.Where(e => e.Kind == "calls" && e.To.Contains("HIDDEN", StringComparison.Ordinal)).Select(e => e.From + " -> " + e.To + " @" + e.Span?.StartLine + ":" + e.Span?.StartColumn)));
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.literal-unterminated" && d.Span?.FilePath == "h/literal.cbl" && d.Span.StartLine == 5), "[literal.cbl] no cobol.literal-unterminated on line 5");
        // Names that held control characters or invalid bytes are cleaned (AssertSane checked the whole answer); the programs still exist.
        soft.True(g.Nodes.Any(n => n.Id.StartsWith("cobol::h/control-names.cbl#", StringComparison.Ordinal)), "[control-names.cbl] no program node");
        soft.True(g.Nodes.Any(n => n.Id.StartsWith("cobol::h/bad-utf8.cbl#", StringComparison.Ordinal)), "[bad-utf8.cbl] no program node");
        // F1/F2: the WHOLE name reaches the sanitizer. The cleaned name exists, the cut name does not, and a cut (over the caps) gives a diagnostic.
        const string R = "\uFFFD";
        var cobol = g.Nodes.Where(n => n.Extractor == "cobol").ToList();
        soft.True(cobol.Any(n => n.Name == "CTL" + R + "NAME" && n.Id.StartsWith("cobol::h/control-names.cbl#CTL" + R + "NAME~", StringComparison.Ordinal)), "[control-names.cbl] program name is not the whole cleaned name; saw: " + Describe(g, "h/control-names.cbl"));
        soft.True(cobol.Any(n => n.Name == "MAIN" + R + "PARA" && n.Id.StartsWith("cobol::h/control-names.cbl#CTL" + R + "NAME~", StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "/P:MAIN\uFFFDPARA~[0-9a-f]{8}$")), "[control-names.cbl] paragraph MAIN<U+001B>PARA is not kept with its cleaned name and id; saw: " + Describe(g, "h/control-names.cbl"));
        foreach (var cut in new[] { "CTL", "NAME", "MAIN", "PARA", "BAD", "SEP" })
            soft.True(!cobol.Any(n => n.Name == cut), $"[names] a node with the cut name {cut} exists: " + string.Join(" | ", cobol.Where(n => n.Name == cut).Select(n => n.Kind + " " + n.Id)));
        foreach (var sep in new[] { "u2028", "u2029" })
            soft.True(cobol.Any(n => n.Name == "SEP" + R + "NAME" && n.Id.StartsWith($"cobol::h/sep-{sep}.cbl#SEP" + R + "NAME~", StringComparison.Ordinal)), $"[sep-{sep}.cbl] program name is not the whole cleaned name; saw: {Describe(g, "h/sep-" + sep + ".cbl")}");
        // A lone surrogate cannot be written into a UTF-8 file (it decodes to U+FFFD): the unit test NameCleaningTests covers a real one.
        // Clarification C1: a SOFT character (U+2028) at the end of a name is white space; a stray (U+0001) at the end stays in the name.
        soft.True(HasNode(g, "cobol::h/sep-edge.cbl#EDGE"), "[sep-edge.cbl] a U+2028 at the end of the name must be white space (program EDGE); saw: " + Describe(g, "h/sep-edge.cbl"));
        soft.True(cobol.Any(n => n.Name == "EDGE" + R && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "^cobol::h/stray-edge\\.cbl#EDGE\uFFFD~[0-9a-f]{8}$")), "[stray-edge.cbl] a U+0001 at the end of the name did not stay in the cleaned name; saw: " + Describe(g, "h/stray-edge.cbl"));
        soft.True(cobol.Any(n => n.Id.StartsWith("cobol::h/long-name.cbl#LONGP/P:Z", StringComparison.Ordinal) && n.Name.Length == 512 && n.Id.Length == 2048 && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "~[0-9a-f]{8}$")), "[long-name.cbl] the 3,000-character paragraph is not kept with a 512-character name");
        var dropped = g.Diagnostics.Where(d => d.Code == "cobol.element-dropped" && d.Span?.FilePath == "h/long-name.cbl").ToList();
        soft.True(dropped.Count == 1, $"[long-name.cbl] expected ONE cobol.element-dropped, saw {dropped.Count}");
        soft.True(dropped.All(d => !d.Message.Contains("ZZZZ", StringComparison.Ordinal) && d.Message.Contains("512", StringComparison.Ordinal)), "[long-name.cbl] diagnostic message holds the name or does not name the cap");
        soft.True(!g.Diagnostics.Any(d => d.Code == "cobol.element-dropped" && d.Span is { FilePath: "h/control-names.cbl" or "h/sep-u2028.cbl" or "h/sep-u2029.cbl" or "h/sep-edge.cbl" or "h/stray-edge.cbl" }), "[names] a cleaned-only name gave a diagnostic (assumption A2: it must not)");
        // B1: EXEC SQL / EXEC CICS names keep the whole name at a stray, cleaned, with the hash suffix; no cut name.
        soft.True(cobol.Any(n => n.Name == "TAB" + R + "LE" && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "^ext::sql:table:TAB\uFFFDLE~[0-9a-f]{8}$")), "[exec-sql-stray.cbl] table name is not the whole cleaned name; saw: " + Describe(g, "exec-sql-stray"));
        soft.True(cobol.Any(n => n.Name == "PRO" + R + "GRAM" && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "~[0-9a-f]{8}$")), "[exec-cics-stray.cbl] program name is not the whole cleaned name; saw: " + Describe(g, "exec-cics-stray"));
        soft.True(g.Edges.Any(e => e.Extractor == "cobol" && e.Kind == "calls" && e.From == "cobol::h/exec-cics-stray.cbl#EXCICSP/P:MAIN-PARA" && e.To.Contains("PRO" + R + "GRAM~", StringComparison.Ordinal)), "[exec-cics-stray.cbl] no calls edge to the cleaned program");
        soft.True(cobol.Any(n => n.Name == R + "PROG" && System.Text.RegularExpressions.Regex.IsMatch(n.Id, "~[0-9a-f]{8}$")), "[exec-cics-start.cbl] program name with a stray at the start is not the whole cleaned name; saw: " + Describe(g, "exec-cics-start"));
        soft.True(HasNode(g, "ext::sql:table:EDGE"), "[exec-soft-edge.cbl] a SOFT at the edge of an EXEC word must be white space (plain table EDGE); saw: " + Describe(g, "exec-soft-edge"));
        soft.True(g.Edges.Any(e => e.Extractor == "cobol" && e.Kind == "calls" && e.From == "cobol::h/exec-soft-edge.cbl#EXEDGEP/P:MAIN-PARA" && e.To == "cobol::h/exec-soft-edge.cbl#EXEDGEP/P:NEXT-PARA"), "[exec-soft-edge.cbl] END-EXEC<FF>. did not close the block or the following facts are lost");
        soft.True(!g.Diagnostics.Any(d => d.Code == "cobol.exec-unterminated" && d.Span is { FilePath: "h/exec-soft-edge.cbl" }), "[exec-soft-edge.cbl] an exec-unterminated diagnostic exists");
        foreach (var cut in new[] { "TAB", "PRO", "GRAM", "PROG" })
            soft.True(!cobol.Any(n => n.Name == cut), $"[exec] a node with the cut name {cut} exists: " + string.Join(" | ", cobol.Where(n => n.Name == cut).Select(n => n.Kind + " " + n.Id)));
        soft.True(!g.Diagnostics.Any(d => d.Code == "cobol.element-dropped" && d.Span is { FilePath: "h/exec-sql-stray.cbl" or "h/exec-cics-stray.cbl" or "h/exec-sql-soft.cbl" or "h/exec-cics-start.cbl" or "h/exec-soft-edge.cbl" }), "[exec] a cleaned-only EXEC name gave a diagnostic (assumption A2: it must not)");
        soft.Done();
    }
}
