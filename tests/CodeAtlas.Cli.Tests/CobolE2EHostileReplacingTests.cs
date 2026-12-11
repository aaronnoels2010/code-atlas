using System.Text;
using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "replacing and long lines": REPLACING that compounds over nested COPY levels, and one huge line of COPY statements.</summary>
public class CobolE2EHostileReplacingTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private const string Free = """{"analyzers":{"cobol":{"sourceFormat":"free"}}}""";

    private static string Header => "IDENTIFICATION DIVISION.\nPROGRAM-ID. P1.\nPROCEDURE DIVISION.\n";

    [Fact]
    public async Task Nested_replacing_that_compounds_growth_gives_a_partial_answer_and_no_isolation_failure()
    {
        var files = new List<(string, string)> { ("a.cbl", Header + "COPY L1 REPLACING ==A== BY ==AAAA==.\n") };
        for (var k = 1; k <= 8; k++) files.Add(($"copy/L{k}.cpy", $"COPY L{k + 1} REPLACING ==A== BY ==AAAA==.\n"));
        files.Add(("copy/L9.cpy", new string('A', 4000) + "\n"));
        var repo = Repo(Free, files.ToArray());

        var (g, run) = await Check(cli, repo, "nested-replacing", true);
        Assert.True(run.Seconds < 30, $"the scan took {run.Seconds:F1} s");
        Assert.True(HasNode(g, "cobol::a.cbl#P1"), $"the hostile program P1 is missing; saw: {Describe(g, "a.cbl")}");
        Assert.True(g.Diagnostics.Count(d => d.Code == "cobol.replacing-skipped") <= 1, "more than one cobol.replacing-skipped");
    }

    [Fact]
    public async Task Thirty_files_with_one_megabyte_line_of_copy_statements_finish_in_time()
    {
        var files = new List<(string, string)> { ("copy/X.cpy", "*> no facts, so the answer budget stays out of the test\n") };
        var line = string.Concat(Enumerable.Repeat("COPY X. ", 125_000));
        for (var i = 0; i < 30; i++) files.Add(($"zz/a{i}.cbl", Header + line + "\n"));
        var repo = Repo(Free, files.ToArray());

        var run = await cli.Run(repo, "copy-long-line");
        var g = AssertSane(run, "copy-long-line");
        Assert.True(run.Seconds < 60, $"the scan took {run.Seconds:F1} s");
        Assert.DoesNotContain(g.Diagnostics, d => d.Code == "cobol.deadline-exceeded");
        Assert.True(HasNode(g, "cobol::zz/a0.cbl#P1"), "the program of the first file is missing");
        await cli.NoWorkerLeft("copy-long-line");
    }
}
