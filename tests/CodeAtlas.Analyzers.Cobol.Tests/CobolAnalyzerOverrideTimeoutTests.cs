using System.Text.RegularExpressions;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Tests.Source;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests;

public sealed class CobolAnalyzerOverrideTimeoutTests
{
    /// <summary>A tiny fixed-format program. Every phase runs on it and reports no diagnostic.</summary>
    private const string TinyProgram = "       IDENTIFICATION DIVISION.\n       PROGRAM-ID. TINY.\n       PROCEDURE DIVISION.\n           STOP RUN.\n";

    private const string TwoOverrides = """{"overrides":[{"paths":["a/**"],"tabStop":2},{"paths":["b/**"],"tabStop":3}]}""";

    /// <summary>Hooks whose match for the override under <paramref name="folder"/> always times out. The probe finds that override by its own pattern.</summary>
    private static AnalyzerHooks TimeOutOn(string folder) => new()
    {
        MatchForTest = (matcher, path, isDirectory) =>
        {
            if (matcher.IsMatch(folder + "/probe.cbl")) throw new RegexMatchTimeoutException();
            return matcher.IsMatch(path, isDirectory);
        },
    };

    private static WorkOrder RepoOrder(SourceEnv env, string[] paths) =>
        new(env.Root, paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(env.Root, p)).Length)).ToList(), [], null,
            new Dictionary<string, string> { ["cobol"] = TwoOverrides });

    private static IEnumerable<Diagnostic> Dropped(GraphFragment f) => f.Diagnostics.Where(d => d.Code == "cobol.element-dropped");

    [Fact]
    public void ATimedOutOverrideIsReportedOnceAndTheOtherOneIsNot()
    {
        using var env = new SourceEnv().Add("a/x.cbl", TinyProgram).Add("b/y.cbl", TinyProgram);
        var f = new CobolAnalyzer(TimeOutOn("a")).Analyze(RepoOrder(env, ["a/x.cbl", "b/y.cbl"]));
        var d = Assert.Single(Dropped(f));
        Assert.Equal(string.Format(CobolSettings.OverrideTimedOutMessage, 0), d.Message);
        Assert.DoesNotContain("/", d.Message);
        Assert.DoesNotContain(env.Root, d.Message);
    }

    [Fact]
    public void TwoFilesTimingOutOnTheSameOverrideGiveOneDiagnostic()
    {
        using var env = new SourceEnv().Add("a/x.cbl", TinyProgram).Add("a/y.cbl", TinyProgram);
        var f = new CobolAnalyzer(TimeOutOn("a")).Analyze(RepoOrder(env, ["a/x.cbl", "a/y.cbl"]));
        Assert.Single(Dropped(f), d => d.Message == string.Format(CobolSettings.OverrideTimedOutMessage, 0));
    }

    [Fact]
    public void WithoutATimeoutNoOverrideIsReported()
    {
        using var env = new SourceEnv().Add("a/x.cbl", TinyProgram).Add("b/y.cbl", TinyProgram);
        var f = new CobolAnalyzer().Analyze(RepoOrder(env, ["a/x.cbl", "b/y.cbl"]));
        Assert.Empty(Dropped(f));
    }
}
