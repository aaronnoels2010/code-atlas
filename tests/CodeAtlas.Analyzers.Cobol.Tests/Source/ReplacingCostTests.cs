using System.Diagnostics;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

/// <summary>Security round 2, BLOCK-1: the cost of REPLACING over one long line is linear, and the match count per line is bounded.</summary>
public sealed class ReplacingCostTests
{
    private const string Free = """{"sourceFormat":"free"}""";

    private static SourceEnv Repo(string copybook) =>
        new SourceEnv().Add("a.cbl", "COPY X REPLACING ==A== BY ==B==.").Add("copy/X.cpy", copybook).Build(Free);

    private static string GapLine(int n) => "01 " + string.Concat(Enumerable.Repeat("A ", n)) + ".";

    [Fact]
    public void SmallGapSeparatedLineGivesTheExactReplacedText()
    {
        using var env = Repo(GapLine(1000));
        var line = Assert.Single(env.Expand("a.cbl").Lines);
        Assert.Equal("01 " + string.Concat(Enumerable.Repeat("B ", 1000)) + ".", line.Text);
        Assert.Empty(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void TwoHundredThousandGapSeparatedMatchesInOneLineTakeLinearTime()
    {
        using var env = Repo(GapLine(200_000));
        var clock = Stopwatch.StartNew();
        var e = env.Expand("a.cbl");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        var text = Assert.Single(e.Lines).Text;
        Assert.Equal(3 + 400_000 + 1, text.Length);
        Assert.Equal("01 " + string.Concat(Enumerable.Repeat("B ", 23)) + "B", text[..50]);
        Assert.Equal(" " + string.Concat(Enumerable.Repeat("B ", 24)) + ".", text[^50..]);
        Assert.DoesNotContain('A', text);
        Assert.Empty(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void MoreMatchesThanTheBoundGiveOneNoteAndTheOriginalText()
    {
        var original = new string('A', 4097) + new string('C', 4096);   // 8193 chars: the bound is 4096, the matches are 4097
        using var env = Repo(original);
        var line = Assert.Single(env.Expand("a.cbl").Lines);
        Assert.Equal(original, line.Text);
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void AdjacentSingleCharMatchesOverHalfTheLineAreSkippedWithOneNote()
    {
        var original = new string('A', 20_000);   // bound 10000, matches 20000
        using var env = Repo(original);
        Assert.Equal(original, Assert.Single(env.Expand("a.cbl").Lines).Text);
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void ExactlyTheBoundOfMatchesStillReplaces()
    {
        using var env = Repo(new string('A', 4096) + new string('C', 4096));   // 8192 chars: the bound is 4096, the matches are 4096
        var line = Assert.Single(env.Expand("a.cbl").Lines);
        Assert.Equal(new string('B', 4096) + new string('C', 4096), line.Text);
        Assert.Empty(env.Codes("cobol.replacing-skipped"));
    }
}
