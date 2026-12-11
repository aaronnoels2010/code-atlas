using System.Text;
using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "copy and exec": COPY cycles, depth, expansion and REPLACING bombs, EXEC without END-EXEC, a copybook that is also a root file.</summary>
public class CobolE2EHostileCopyTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private static string Host(string id, params string[] before) =>
        F(["IDENTIFICATION DIVISION.", "PROGRAM-ID. " + id + ".", "DATA DIVISION.", "WORKING-STORAGE SECTION.", .. before, "PROCEDURE DIVISION.", "MAIN-PARA.", "    GOBACK."]);

    private static string Item(string name) => F("01 " + name + " PIC X.");

    [Fact]
    public async Task Copy_cycles_missing_members_depth_and_expansion_bombs_give_partial_facts_and_one_diagnostic_each()
    {
        var files = new List<(string, string)>
        {
            // EXEC SQL without END-EXEC, in the middle of a program: the rest of the program is swallowed or skipped, never the scan.
            ("e/exec.cbl", F("IDENTIFICATION DIVISION.", "PROGRAM-ID. EXECP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    EXEC SQL SELECT A FROM ORPHAN-TABLE", "    PERFORM NEVER-SEEN.", "    GOBACK.")),
            // A copies B copies A.
            ("c/cyc.cbl", Host("CYCP", "COPY CPA.")),
            ("copy/CPA.cpy", Item("FROM-A") + F("COPY CPB.")),
            ("copy/CPB.cpy", Item("FROM-B") + F("COPY CPA.")),
            // missing member
            ("c/missing.cbl", Host("MISSP", "COPY NO-SUCH-MEMBER.")),
            // depth bomb: a chain of 30
            ("c/deep.cbl", Host("DEEPP", "COPY D00.")),
            // expansion bomb: every level copies the next level 20 times; seven levels
            ("c/bomb.cbl", Host("BOMBP", "COPY B0.")),
            // REPLACING: 3000 pairs (fixed format, one pair per line) and one huge operand (free format, by override)
            ("c/repl-many.cbl", Host("REPMANY", ["COPY RPL REPLACING", .. Enumerable.Range(0, 3000).Select(i => $"    ==TOK{i}== BY ==NEW{i}==") , "    ."])),
            ("free/repl-huge.cbl", "IDENTIFICATION DIVISION.\nPROGRAM-ID. REPHUGE.\nDATA DIVISION.\nWORKING-STORAGE SECTION.\nCOPY RPL REPLACING ==TOK0== BY ==" + new string('X', 300_000) + "==.\nPROCEDURE DIVISION.\nMAIN-PARA.\n    GOBACK.\n"),
            ("copy/RPL.cpy", Item("TOK0") + Item("TOK1")),
            // a .cpy that is a root file of its own (a full program) and is also copied by another program
            ("copy/WHOLE.cpy", Host("WHOLEP")),
            ("c/uses-whole.cbl", Host("USESWHOLE", "COPY WHOLE.")),
        };
        for (var i = 0; i < 30; i++) files.Add(($"copy/D{i:D2}.cpy", Item($"DI{i:D2}") + (i < 29 ? F($"COPY D{i + 1:D2}.") : "")));
        for (var i = 0; i < 7; i++) files.Add(($"copy/B{i}.cpy", Item($"BI{i}") + (i < 6 ? string.Concat(Enumerable.Repeat(F($"COPY B{i + 1}."), 20)) : "")));

        var repo = Repo("""{"analyzers":{"cobol":{"overrides":[{"paths":["free/**"],"sourceFormat":"free"}]}}}""", files.ToArray());
        var (g, _) = await Check(cli, repo, "copy-and-exec", false,
            "cobol.exec-unterminated", "cobol.copy-cycle", "cobol.copy-missing", "cobol.copy-too-deep");
        var soft = new Soft();
        foreach (var (file, id) in new[] { ("e/exec.cbl", "EXECP"), ("c/cyc.cbl", "CYCP"), ("c/missing.cbl", "MISSP"), ("c/deep.cbl", "DEEPP"), ("c/bomb.cbl", "BOMBP"), ("c/repl-many.cbl", "REPMANY"), ("free/repl-huge.cbl", "REPHUGE"), ("copy/WHOLE.cpy", "WHOLEP"), ("c/uses-whole.cbl", "USESWHOLE") })
            soft.True(HasNode(g, $"cobol::{file}#{id}"), $"[{file}] program node missing; saw: {Describe(g, file)}");
        foreach (var (code, file) in new[] { ("cobol.exec-unterminated", "e/exec.cbl"), ("cobol.copy-cycle", "c/cyc.cbl"), ("cobol.copy-missing", "c/missing.cbl"), ("cobol.copy-too-deep", "c/deep.cbl") })
            soft.True(g.Diagnostics.Any(d => d.Code == code && (d.Span?.FilePath == file || (d.Span?.FilePath ?? d.Message).Contains("copy/", StringComparison.Ordinal))), $"[{file}] {code} names no file of the case");
        soft.True(g.Diagnostics.Any(d => (d.Code == "cobol.expansion-too-large" || d.Code == "cobol.copy-too-deep") && (d.Span?.FilePath ?? d.Message).Contains("c/bomb.cbl", StringComparison.Ordinal)), "[c/bomb.cbl] no expansion diagnostic");
        soft.True(g.Diagnostics.Any(d => d.Code.StartsWith("cobol.copy", StringComparison.Ordinal) || d.Code.StartsWith("cobol.expansion", StringComparison.Ordinal) || (d.Code == "cobol.replacing-skipped" && d.Span?.FilePath is "c/bomb.cbl")), "[bomb] no diagnostic");
        soft.True(g.Diagnostics.Any(d => d.Code == "cobol.replacing-skipped"), "[repl] no cobol.replacing-skipped");
        // The unterminated EXEC swallows the rest: the PERFORM after it gives no edge.
        soft.True(!g.Edges.Any(e => e.Extractor == "cobol" && e.To.Contains("NEVER-SEEN", StringComparison.Ordinal)), "[e/exec.cbl] a statement inside the unterminated EXEC produced an edge");
        soft.Done();
    }
}
