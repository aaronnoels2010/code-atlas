using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Tests.Dialect;
using CodeAtlas.Analyzers.Cobol.Tests.Source;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests;

public sealed class CobolAnalyzerTests
{
    /// <summary>A tiny fixed-format program. Every phase runs on it and reports no diagnostic.</summary>
    private const string TinyProgram = "       IDENTIFICATION DIVISION.\n       PROGRAM-ID. TINY.\n       PROCEDURE DIVISION.\n           STOP RUN.\n";

    private static WorkOrder Order(string[] paths, Dictionary<string, string>? settings = null) =>
        new("/nonexistent-root", paths.Select(p => new ScannedFile(p, "cobol", "h", 1)).ToList(), [], null, settings);

    /// <summary>An order over the real files of a temp repo. Each path must already exist in the repo.</summary>
    private static WorkOrder RepoOrder(SourceEnv env, string[] paths, Dictionary<string, string>? settings = null) =>
        new(env.Root, paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(env.Root, p)).Length)).ToList(), [], null, settings);

    [Fact]
    public void IdentityAndSettingsKey()
    {
        var a = new CobolAnalyzer();
        Assert.Equal("cobol", a.Id);
        Assert.Equal("cobol", a.SettingsKey);
        Assert.Equal("0.1.0", a.Version);
        Assert.IsAssignableFrom<IConfigurableAnalyzer>(a);
    }

    [Theory]
    [InlineData("src/A.cbl", true)]
    [InlineData("src/A.COB", true)]
    [InlineData("a.cobol", true)]
    [InlineData("a.cpy", true)]
    [InlineData("a.copy", true)]
    [InlineData("a.pco", true)]
    [InlineData("a.cs", false)]
    [InlineData("a.cblx", false)]
    public void CanAnalyzeByBuiltInExtension(string path, bool expected) =>
        Assert.Equal(expected, new CobolAnalyzer().CanAnalyze(Order([path, "readme.md"])));

    [Fact]
    public void CanAnalyzeIsFalseWithNoFiles() => Assert.False(new CobolAnalyzer().CanAnalyze(Order([])));

    [Fact]
    public void CanAnalyzeUsesTheSettingsExtensionsWhenTheOrderHasSettings()
    {
        var settings = new Dictionary<string, string> { ["cobol"] = """{"extensions":[".xyz"]}""" };
        var a = new CobolAnalyzer();
        Assert.True(a.CanAnalyze(Order(["a.xyz"], settings)));
        Assert.False(a.CanAnalyze(Order(["a.cbl"], settings)));
    }

    [Fact]
    public void CanAnalyzeFallsBackToBuiltInWhenTheSettingsAreUnreadable()
    {
        var settings = new Dictionary<string, string> { ["cobol"] = "not json" };
        Assert.True(new CobolAnalyzer().CanAnalyze(Order(["a.cbl"], settings)));
    }

    [Fact]
    public void CheckSettingsOkForEmptyObject()
    {
        var r = new CobolAnalyzer().CheckSettings("{}");
        Assert.True(r.IsOk);
        Assert.Equal("{}", r.CanonicalJson);
    }

    [Fact]
    public void CheckSettingsOkForTheContractExampleWithCanonicalJson()
    {
        var r = new CobolAnalyzer().CheckSettings(CobolSettingsTests.ContractExample);
        Assert.True(r.IsOk);
        Assert.StartsWith("{\"copyReplacing\":true,", r.CanonicalJson);
        Assert.Equal(r.CanonicalJson, new CobolAnalyzer().CheckSettings(r.CanonicalJson!).CanonicalJson);
    }

    [Fact]
    public void CheckSettingsReturnsProblemsNamingTheKey()
    {
        var r = new CobolAnalyzer().CheckSettings("""{"tabStop":99,"bogus":1}""");
        Assert.False(r.IsOk);
        Assert.Null(r.CanonicalJson);
        Assert.Equal(2, r.ProblemMessages.Count);
        Assert.Contains(r.ProblemMessages, m => m.Contains("tabStop"));
        Assert.Contains(r.ProblemMessages, m => m.Contains("bogus"));
    }

    [Fact]
    public void AnalyzeGivesProgramAndFileNodesForCobolFilesOnly()
    {
        using var env = new SourceEnv().Add("a.cbl", TinyProgram).Add("b.cpy", "       01 REC PIC X.\n").Add("c.cs", "class C { }\n");
        var f = new CobolAnalyzer().Analyze(RepoOrder(env, ["a.cbl", "b.cpy", "c.cs"]));
        // the real phases now run: a.cbl gives its program and file nodes, b.cpy (no PROGRAM-ID) gives only its file node, c.cs is not COBOL
        Assert.Equal(["cobol::a.cbl#TINY", "file::a.cbl", "file::b.cpy"], f.Nodes.Select(n => n.Id).Order(StringComparer.Ordinal));
        var edge = Assert.Single(f.Edges);
        Assert.Equal("contains", edge.Kind);
        Assert.Equal("file::a.cbl", edge.From);
        Assert.Equal("cobol::a.cbl#TINY", edge.To);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void AnalyzeWithNoCobolFilesGivesAnEmptyFragment()
    {
        var f = new CobolAnalyzer().Analyze(Order(["c.cs"]));
        Assert.Empty(f.Nodes);
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void AnalyzeRunsThePhasesInTheOrderOfTheContractFilesSortedOrdinal()
    {
        using var env = new SourceEnv().Add("A.cbl", TinyProgram).Add("b.cbl", TinyProgram);
        var calls = new List<string>();
        var a = new CobolAnalyzer(new AnalyzerHooks { FaultPhase = (p, f) => { calls.Add($"{p}:{f}"); return false; } });
        a.Analyze(RepoOrder(env, ["b.cbl", "A.cbl"]));
        Assert.Equal(
            ["Read:A.cbl", "Format:A.cbl", "Preprocess:A.cbl", "Scan:A.cbl", "Parse:A.cbl",
             "Read:b.cbl", "Format:b.cbl", "Preprocess:b.cbl", "Scan:b.cbl", "Parse:b.cbl",
             "Link:", "Emit:"], calls);
    }

    [Theory]
    [InlineData(CobolPhase.Read)]
    [InlineData(CobolPhase.Format)]
    [InlineData(CobolPhase.Preprocess)]
    [InlineData(CobolPhase.Scan)]
    [InlineData(CobolPhase.Parse)]
    [InlineData(CobolPhase.Link)]
    [InlineData(CobolPhase.Emit)]
    public void AFailingPhaseGivesOnePhaseFailedAndTheLaterPhasesStillRun(CobolPhase failing)
    {
        using var env = new SourceEnv().Add("only.cbl", TinyProgram);
        var seen = new List<CobolPhase>();
        var a = new CobolAnalyzer(new AnalyzerHooks { FaultPhase = (p, _) => { seen.Add(p); return p == failing; } });
        var f = a.Analyze(RepoOrder(env, ["only.cbl"]));
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("cobol.phase-failed", d.Code);
        Assert.Contains(failing.ToString().ToLowerInvariant(), d.Message);
        if (failing is not (CobolPhase.Link or CobolPhase.Emit)) Assert.Contains("only.cbl", d.Message);
        // every phase after the failing one was still called (a failed read ends the per-file phases but link and emit run)
        var after = Enum.GetValues<CobolPhase>().Where(p => p > failing && (failing != CobolPhase.Read || p >= CobolPhase.Link));
        Assert.All(after, p => Assert.Contains(p, seen));
    }

    [Fact]
    public void ACancelledTokenThrowsOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => new CobolAnalyzer().Analyze(Order(["a.cbl"]), cts.Token));
    }

    [Fact]
    public void ADeadlineStopsTheFileLoopWithOneDiagnosticAndAPartialAnswer()
    {
        long now = 0;
        var hooks = new AnalyzerHooks { ClockMs = () => now += 200_000 };
        var f = new CobolAnalyzer(hooks).Analyze(Order(["a.cbl", "b.cbl"]));
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("cobol.deadline-exceeded", d.Code);
    }

    [Fact]
    public void UnreadableSettingsInTheOrderAreIgnoredWithOneDiagnostic()
    {
        using var env = new SourceEnv().Add("a.cbl", TinyProgram);
        var f = new CobolAnalyzer().Analyze(RepoOrder(env, ["a.cbl"], new() { ["cobol"] = "{" }));
        Assert.Single(f.Diagnostics, d => d.Code == "cobol.element-dropped");
    }

    [Fact]
    public void SettingsOfAnotherAnalyzerAreNotRead()
    {
        var a = new CobolAnalyzer();
        Assert.False(a.CanAnalyze(Order(["a.xyz"], new() { ["other"] = """{"extensions":[".xyz"]}""" })));
    }
}
