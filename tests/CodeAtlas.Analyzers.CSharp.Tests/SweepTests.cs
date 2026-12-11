using Xunit.Abstractions;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>
/// Systematic sweep of the interpolation-string family: every combination of string prefix, quote count, hole brace count,
/// bracket kind, nest size and nest mode runs in a child process. Round 2 of the review found `$$"{{` by hand; this finds the
/// next such desync by construction. Each case must end with exit code 0, no crash, in under 5 s and without a budget diagnostic.
/// </summary>
public sealed class SweepTests(ITestOutputHelper output)
{
    private const int BatchSize = 48;

    public static IEnumerable<object[]> Batches() =>
        Enumerable.Range(0, (HostileShapes.Sweep.Count + BatchSize - 1) / BatchSize).Select(i => new object[] { i * BatchSize });

    [Fact]
    public void SweepCoversEveryDimensionAndStaysUnderTheFileCap()
    {
        Assert.Equal(1152, HostileShapes.Sweep.Count);
        Assert.All(HostileShapes.Sweep, c => Assert.True(c.Length < RoslynGuard.MaxSourceBytes));
        foreach (var c in HostileShapes.Sweep.Where(c => c.Size == 100_000).Take(40))
            Assert.Equal(c.Length, c.Text().Length);
    }

    [Theory]
    [MemberData(nameof(Batches))]
    public void EveryCombinationEndsCleanlyInFewSeconds(int start)
    {
        var count = Math.Min(BatchSize, HostileShapes.Sweep.Count - start);
        var outcome = ChildProcess.Run(240_000, "sweep", start.ToString(), count.ToString());
        output.WriteLine($"batch {start}+{count}: exit={outcome.ExitCode} results={outcome.Results.Count} slowest={outcome.Results.DefaultIfEmpty().Max(r => r?.Milliseconds)} ms skipped={outcome.Results.Count(r => r.CSharpCodes.Contains("csharp.source-too"))}");
        Assert.False(outcome.TimedOut, $"child hung; last case started: {outcome.LastBegin}");
        Assert.True(outcome.ExitCode == 0, $"child ended with exit code {outcome.ExitCode} in case [{outcome.LastBegin}]: {outcome.Text}");
        Assert.Equal(count, outcome.Results.Count);
        foreach (var r in outcome.Results)
        {
            Assert.True(r.Milliseconds < 5000, $"case [{r.Name}] took {r.Milliseconds} ms");
            // A shape either meets a pre-parse check, or Roslyn handles it by itself within a second or two. A budget diagnostic would
            // mean a shape reached Roslyn and hung: that is a hole in the pre-parse checks, whatever the clock says.
            var all = r.CSharpCodes + "," + r.WebFormsCodes;
            Assert.DoesNotContain("-timeout", all);
            Assert.DoesNotContain("parse-skipped", all);
        }
    }
}
