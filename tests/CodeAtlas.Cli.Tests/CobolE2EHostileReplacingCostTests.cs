using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Security round 2, BLOCK-1: REPLACING over one 960 KB line with 480,000 gap-separated matches costs linear time, not 155 to 186 s.</summary>
public class CobolE2EHostileReplacingCostTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private const string Free = """{"analyzers":{"cobol":{"sourceFormat":"free"}}}""";

    [Fact]
    public async Task Replacing_over_a_960_kb_line_of_480000_gap_separated_matches_finishes_fast()
    {
        var copybook = "01 " + string.Concat(Enumerable.Repeat("A ", 480_000)) + ".\n";
        var main = "IDENTIFICATION DIVISION.\nPROGRAM-ID. P1.\nPROCEDURE DIVISION.\nCOPY X REPLACING ==A== BY ==B==.\n";
        var repo = Repo(Free, ("a.cbl", main), ("copy/X.cpy", copybook));

        var run = await cli.Run(repo, "replacing-cost-480000");
        var g = AssertSane(run, "replacing-cost-480000");
        Assert.True(run.Seconds < 30, $"[replacing-cost] the scan took {run.Seconds:F1} s (limit 30 s)");
        Assert.True(HasNode(g, "cobol::a.cbl#P1"), $"[replacing-cost] the program P1 is missing; saw: {Describe(g, "a.cbl")}");
        Assert.Single(g.Nodes, n => n.Extractor == "cobol" && n.Id == "cobol::a.cbl#P1");
        await cli.NoWorkerLeft("replacing-cost");
    }
}
