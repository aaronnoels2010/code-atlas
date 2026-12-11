using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Tests.Support;

public sealed class PhaseRunnerTests
{
    [Fact]
    public void ReturnsTheBodyResultWhenNothingFails()
    {
        var bag = new DiagnosticBag();
        var r = new PhaseRunner(bag).Run(CobolPhase.Read, "a.cbl", () => 7, () => -1);
        Assert.Equal(7, r);
        Assert.Empty(bag.ToList());
    }

    [Fact]
    public void AFailureGivesTheFallbackAndOnePhaseFailedDiagnosticNamingPhaseAndFile()
    {
        var bag = new DiagnosticBag();
        var r = new PhaseRunner(bag).Run<int>(CobolPhase.Parse, "src/a.cbl", () => throw new InvalidOperationException("boom with /Users/x/secret"), () => -1);
        Assert.Equal(-1, r);
        var d = Assert.Single(bag.ToList());
        Assert.Equal("cobol.phase-failed", d.Code);
        Assert.Contains("parse", d.Message);
        Assert.Contains("src/a.cbl", d.Message);
        Assert.DoesNotContain("/Users/x", d.Message);   // the exception text is not echoed
        Assert.DoesNotContain("boom", d.Message);
    }

    [Fact]
    public void CancellationIsNotSwallowed()
    {
        var runner = new PhaseRunner(new DiagnosticBag());
        Assert.Throws<OperationCanceledException>(() => runner.Run<int>(CobolPhase.Scan, "a", () => throw new OperationCanceledException(), () => 0));
    }

    [Theory]
    [InlineData(CobolPhase.Read, "read")]
    [InlineData(CobolPhase.Format, "format")]
    [InlineData(CobolPhase.Preprocess, "preprocess")]
    [InlineData(CobolPhase.Scan, "scan")]
    [InlineData(CobolPhase.Parse, "parse")]
    [InlineData(CobolPhase.Link, "link")]
    [InlineData(CobolPhase.Emit, "emit")]
    public void TheSeamMakesExactlyTheNamedPhaseThrow(CobolPhase phase, string name)
    {
        var bag = new DiagnosticBag();
        var runner = new PhaseRunner(bag, (p, _) => p == phase);
        foreach (var other in Enum.GetValues<CobolPhase>())
        {
            var ran = false;
            runner.Run(other, "f.cbl", () => { ran = true; return 1; }, () => 0);
            Assert.Equal(other != phase, ran);
        }
        var d = Assert.Single(bag.ToList());
        Assert.Equal("cobol.phase-failed", d.Code);
        Assert.Contains($"'{name}'", d.Message);
    }

    [Fact]
    public void TheSeamCanTargetOneFile()
    {
        var bag = new DiagnosticBag();
        var runner = new PhaseRunner(bag, (_, f) => f == "bad.cbl");
        Assert.Equal(0, runner.Run(CobolPhase.Read, "bad.cbl", () => 1, () => 0));
        Assert.Equal(1, runner.Run(CobolPhase.Read, "good.cbl", () => 1, () => 0));
        Assert.Single(bag.ToList());
    }
}
