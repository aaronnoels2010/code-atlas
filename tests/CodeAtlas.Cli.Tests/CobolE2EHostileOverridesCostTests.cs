using System.Text;
using System.Text.Json;
using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Security round 2, BLOCK-2: the cost of override resolution (50 overrides x 20 globs, a deep path, many EXEC SQL INCLUDE) stays small.</summary>
public class CobolE2EHostileOverridesCostTests(HostileCli cli) : IClassFixture<HostileCli>
{
    [Fact]
    public async Task Fifty_overrides_of_twenty_globs_and_thirty_thousand_includes_at_a_deep_path_finish_fast()
    {
        string[] bad = ["*a*a*a*a*b", "**/**/x", "*a*a*a*a*c", "**/*a*b/x"];
        var overrides = Enumerable.Range(0, 50).Select(_ => new { paths = Enumerable.Range(0, 20).Select(i => bad[i % bad.Length]).ToArray(), tabStop = 4 }).ToArray();
        var config = JsonSerializer.Serialize(new { analyzers = new { cobol = new { overrides } } });
        var dir = string.Join("/", Enumerable.Range(0, 40).Select(i => "dirname" + (i % 10).ToString("D4")));
        Assert.Equal(11, dir.Split('/')[0].Length);
        var text = F("IDENTIFICATION DIVISION.", "PROGRAM-ID. COSTP.", "PROCEDURE DIVISION.", "MAIN-PARA.")
            + Lines(15_000, _ => "       EXEC SQL INCLUDE M END-EXEC. EXEC SQL INCLUDE M END-EXEC.")   // 30,000 includes, file under 1 MiB
             + F("    GOBACK.");
        Assert.True(Encoding.UTF8.GetByteCount(text) < 1024 * 1024);
        var repo = Repo(config, ($"{dir}/p.cbl", text));
        var run = await cli.Run(repo, "overrides-cost-30000-includes");
        Assert.True(run.Code == 0, $"[overrides-cost] exit {run.Code}: {Cut(run.Err)}");
        Assert.True(run.Seconds < 20, $"[overrides-cost] the scan took {run.Seconds:F1} s (limit 20 s)");
        Assert.True(HasNode(run.Graph, $"cobol::{dir}/p.cbl#COSTP"), "[overrides-cost] the program node is missing");
        await cli.NoWorkerLeft("overrides-cost");
    }
}
