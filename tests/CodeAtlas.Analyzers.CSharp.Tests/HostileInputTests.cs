using Xunit.Abstractions;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Hostile source files must end in diagnostics (or a normal result) inside a few seconds and never kill the process.</summary>
public sealed class HostileInputTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Shapes() =>
        HostileShapes.Names.Concat(HostileShapes.FileShapeNames).Select(n => new object[] { n });

    /// <summary>The diagnostic code the C# analyzer must report for a shape ("" when the shape is analysed normally).</summary>
    private static string ExpectedCode(string shape) => shape switch
    {
        "plus-chain" => "",
        "if-nest-100k" or "elif-ladder-100k" or "raw-unindented-900k" or "bases-200k" or "generic-plus-50k" => "csharp.source-too-complex",
        "generic-calls-50k" => "csharp.unresolved-call", // linear: 50,000 statements bind in a few seconds, no cap applies
        _ => "csharp.source-too-deep",
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void HostileShapeEndsWithoutCrashInFewSeconds(string shape)
    {
        var outcome = ChildProcess.Run(30_000, "hostile", shape);
        output.WriteLine($"{shape}: exit={outcome.ExitCode} timedOut={outcome.TimedOut} {outcome.Text.Replace('\n', ' ')}");
        Assert.False(outcome.TimedOut, "child hung");
        Assert.True(outcome.ExitCode == 0, $"child of shape '{shape}' ended with exit code {outcome.ExitCode}: {outcome.Text}");
        var result = Assert.Single(outcome.Results);
        Assert.True(result.Milliseconds < 5000, $"analysis took {result.Milliseconds} ms");
        var expected = ExpectedCode(shape);
        if (expected.Length == 0) // flat binary chains work without a cap: guard test
            Assert.DoesNotContain("csharp.source-too", result.CSharpCodes);
        else
            Assert.Contains(expected, result.CSharpCodes);
    }
}
