using Xunit.Abstractions;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>
/// The context-free backstop lets nesting up to 4000 through. Roslyn alone, on the 256 MiB analyzer stack and with no pre-parse
/// check, must parse and bind these without killing the process, or the cap is too high.
/// </summary>
public sealed class NearCapTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Shapes() => HostileShapes.NearCapShapeNames.Select(n => new object[] { n });

    [Theory]
    [MemberData(nameof(Shapes))]
    public void RoslynSurvivesNestingJustUnderTheCap(string shape)
    {
        var outcome = ChildProcess.Run(60_000, "raw", shape);
        output.WriteLine($"{shape}: exit={outcome.ExitCode} {outcome.Text.Replace('\n', ' ')}");
        Assert.False(outcome.TimedOut, "child hung");
        Assert.True(outcome.ExitCode == 0, $"Roslyn died on '{shape}' (exit {outcome.ExitCode}): {outcome.Text}");
        var result = Assert.Single(outcome.Results);
        Assert.True(result.Milliseconds < 10_000, $"parse and bind took {result.Milliseconds} ms");
    }
}
