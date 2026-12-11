using System.Diagnostics;
using CodeAtlas.Analyzers.Cobol.Source;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

/// <summary>Hostile COPY and REPLACING input: growth over a chain of REPLACING levels, one very long line of COPY statements, one depth note per root.</summary>
public sealed class HostileReplacingTests
{
    private const string Free = """{"sourceFormat":"free"}""";

    /// <summary>Levels L1..L(levels-1) each copy the next with REPLACING ==A== BY ==AAAA==; the last one is one line of <paramref name="width"/> letters A.</summary>
    private static SourceEnv GrowthRepo(int levels, int width)
    {
        var env = new SourceEnv().Add("a.cbl", "COPY L1 REPLACING ==A== BY ==AAAA==.");
        for (var k = 1; k < levels; k++) env.Add($"copy/L{k}.cpy", $"COPY L{k + 1} REPLACING ==A== BY ==AAAA==.");
        env.Add($"copy/L{levels}.cpy", new string('A', width));
        return env.Build(Free);
    }

    [Fact]
    public void ReplacingOverManyLevelsGrowsOneLineByAtMostTheCapOverTheWholeChain()
    {
        using var env = GrowthRepo(8, 4000);
        var clock = Stopwatch.StartNew();
        var e = env.Expand("a.cbl");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        var line = Assert.Single(e.Lines);
        Assert.True(line.Text.Length <= Math.Max(4096, 4 * 4000), $"the line has {line.Text.Length} chars");
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void TheGrowthCapIsOneForTheWholeChainAndALaterLevelIsSkipped()
    {
        using var env = GrowthRepo(3, 100);   // 100 -> 400 -> 1600; the third level would give 6400, over the floor of 4096
        var e = env.Expand("a.cbl");
        Assert.Equal(1600, Assert.Single(e.Lines).Text.Length);
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void TheGrowthNoteIsOnePerRootFileNotOnePerLine()
    {
        using var env = new SourceEnv().Add("a.cbl", "COPY CB REPLACING ==A== BY ==" + new string('B', 200) + "==.")
            .Add("CB.cpy", string.Join("\n", Enumerable.Repeat(new string('A', 100), 50))).Build(Free);
        var e = env.Expand("a.cbl");
        Assert.Equal(50, e.Lines.Count);
        Assert.All(e.Lines, l => Assert.True(l.Text.Length <= 4096));
        Assert.Single(env.Codes("cobol.replacing-skipped"));
    }

    [Fact]
    public void ExpandedBytesOfOneRootAreBounded()
    {
        var wide = new string('A', 200_000);
        using var env = new SourceEnv().Add("a.cbl", string.Concat(Enumerable.Range(0, 120).Select(i => $"COPY W{i % 3}.\n")))
            .Add("W0.cpy", wide).Add("W1.cpy", wide).Add("W2.cpy", wide).Build(Free);
        var e = env.Expand("a.cbl");
        Assert.True(e.Lines.Sum(l => (long)l.Text.Length) <= SourcePreprocessor.MaxExpandedChars);
        Assert.Single(env.Codes("cobol.expansion-too-large"));
    }

    [Fact]
    public void OneMegabyteLineOfCopyStatementsIsHandledInLinearTime()
    {
        using var env = new SourceEnv().Add("a.cbl", "IDENTIFICATION DIVISION.\n" + string.Concat(Enumerable.Repeat("COPY X. ", 125_000)) + "\n")
            .Add("copy/X.cpy", "A.").Build(Free);
        var clock = Stopwatch.StartNew();
        var e = env.Expand("a.cbl");
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(1), $"took {clock.Elapsed}");
        Assert.Equal(1 + 10_000, e.Lines.Count);
        Assert.Single(env.Codes("cobol.expansion-too-large"));
    }

    [Fact]
    public void ManyCopiesOnOneLineKeepTheTextBetweenThemAndAfterThem()
    {
        using var env = new SourceEnv().Add("a.cbl", "COPY X. MOVE 1 TO A. COPY X. TAIL.").Add("X.cpy", "XX.").Build(Free);
        var e = env.Expand("a.cbl");
        Assert.Equal(["XX.", "MOVE 1 TO A.", "XX.", "TAIL."], e.Lines.Select(l => l.Text.TrimEnd()).ToArray());
    }

    [Fact]
    public void TooDeepChainGivesOneNoteForTheRootThatNamesTheFirstCopybookAndTheDepth()
    {
        var env = new SourceEnv().Add("M.cbl", "COPY C00.");
        for (var i = 0; i < 30; i++) env.Add($"copy/C{i:D2}.cpy", i < 29 ? $"COPY C{i + 1:D2}." : "END.");
        using var _ = env.Build(Free);
        env.Expand("M.cbl");
        var d = Assert.Single(env.Codes("cobol.copy-too-deep"));
        Assert.Contains("C16.cpy", d.Message);
        Assert.Contains("17", d.Message);
    }

    [Fact]
    public void TwoTooDeepChainsOfOneRootGiveOneNote()
    {
        var env = new SourceEnv().Add("M.cbl", "COPY A00.\nCOPY B00.");
        foreach (var p in new[] { "A", "B" })
            for (var i = 0; i < 20; i++) env.Add($"copy/{p}{i:D2}.cpy", i < 19 ? $"COPY {p}{i + 1:D2}." : "END.");
        using var _ = env.Build(Free);
        env.Expand("M.cbl");
        Assert.Single(env.Codes("cobol.copy-too-deep"));
    }
}
