using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>
/// Time budgets: a parse that runs past its budget is abandoned on a background worker, the file is skipped with a diagnostic, and
/// only a limited number of workers may be abandoned per Analyze call. Binding has a budget per project. The mechanism is proved with a
/// probe that blocks (it ignores every token, like Roslyn's directive lexer) and with real quadratic Roslyn input.
/// </summary>
public sealed class BudgetTests
{
    private static readonly GuardLimits NoLineCaps = GuardLimits.Default with { MaxDirectiveLines = int.MaxValue, MaxRawStringLines = int.MaxValue };

    private static TempRepo Repo(params string[] files)
    {
        var repo = new TempRepo();
        foreach (var f in files)
            repo.Write($"Lib/{f}.cs", $"namespace N{f} {{ public class {f} {{ public void M() {{ System.Math.Abs(1); }} }} }}");
        return repo.Project("Lib/Lib.csproj", "Lib", files.Select(f => $"Lib/{f}.cs").ToArray());
    }

    /// <summary>A probe that blocks on spin files until the test releases it (a worker that never reacts to cancellation).</summary>
    private static Action<string, string> Spinner(ManualResetEventSlim release) => (stage, path) =>
    {
        if (stage == "parse" && path.Contains("Spin", StringComparison.Ordinal)) release.Wait(TimeSpan.FromSeconds(30));
    };

    [Fact]
    public void ParseOverBudgetGivesTimeoutDiagnosticAndOtherFilesAreStillAnalysed()
    {
        using var release = new ManualResetEventSlim();
        using var repo = Repo("Good", "Spin1", "Zeta");
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), Spinner(release), GuardLimits.Default with { ParseBudget = TimeSpan.FromMilliseconds(500) });
        var watch = Stopwatch.StartNew();
        try
        {
            var fragment = analyzer.Analyze(repo.Order());
            Assert.True(watch.ElapsedMilliseconds < 4000, $"took {watch.ElapsedMilliseconds} ms");
            var d = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.parse-timeout");
            Assert.Contains("Lib/Spin1.cs", d.Message);
            Assert.Contains("0.5", d.Message);
            Assert.DoesNotContain(repo.Root, d.Message);
            Assert.Equal("csharp-roslyn", d.Extractor);
            Assert.DoesNotContain(fragment.Nodes, n => n.Name == "Spin1");
            Assert.DoesNotContain(fragment.Nodes, n => n.Id == SymbolIds.File("Lib/Spin1.cs"));
            Assert.Contains(fragment.Nodes, n => n.Name == "Good");
            Assert.Contains(fragment.Nodes, n => n.Name == "Zeta");
            Assert.Contains(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.From.Contains("Zeta"));
            Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.parse-skipped");
        }
        finally { release.Set(); }
    }

    [Fact]
    public void AbandonedWorkersAreCappedAtEightAndLaterFilesAreSkippedWithoutAParse()
    {
        using var release = new ManualResetEventSlim();
        var names = Enumerable.Range(0, 12).Select(i => $"Spin{i:00}").Append("Zgood").ToArray();
        var parsed = new List<string>();
        var probe = Spinner(release);
        using var repo = Repo(names);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), (stage, path) => { lock (parsed) parsed.Add(path); probe(stage, path); },
            GuardLimits.Default with { ParseBudget = TimeSpan.FromMilliseconds(100) });
        try
        {
            var fragment = analyzer.Analyze(repo.Order());
            Assert.Equal(8, fragment.Diagnostics.Count(d => d.Code == "csharp.parse-timeout"));
            var skipped = fragment.Diagnostics.Where(d => d.Code == "csharp.parse-skipped").ToList();
            Assert.Equal(5, skipped.Count);
            Assert.Contains(skipped, d => d.Message.Contains("Lib/Zgood.cs"));
            Assert.All(skipped, d => Assert.DoesNotContain(repo.Root, d.Message));
            Assert.All(skipped, d => Assert.Contains("8", d.Message));
            lock (parsed) Assert.Equal(8, parsed.Count); // the skipped files never reached a parse
            Assert.DoesNotContain(fragment.Nodes, n => n.Name == "Zgood");
        }
        finally { release.Set(); }
    }

    [Fact]
    public void WebFormsCompileHasTheSameBudgetAndCap()
    {
        using var release = new ManualResetEventSlim();
        using var repo = new TempRepo()
            .Write("P/Page.aspx", "<%@ Page CodeBehind=\"Page.aspx.cs\" Inherits=\"P.Page\" %>\n<asp:Button runat=\"server\" OnClick=\"Go\" />")
            .Write("P/Page.aspx.cs", "namespace P { public partial class Page { protected void Go(object s, System.EventArgs e) { } } }")
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);
        var analyzer = new WebFormsAnalyzer(TimeSpan.FromSeconds(2), (stage, path) => { if (stage == "parse") release.Wait(TimeSpan.FromSeconds(30)); },
            GuardLimits.Default with { ParseBudget = TimeSpan.FromMilliseconds(300) });
        try
        {
            var watch = Stopwatch.StartNew();
            var fragment = analyzer.Analyze(repo.Order());
            Assert.True(watch.ElapsedMilliseconds < 4000, $"took {watch.ElapsedMilliseconds} ms");
            var d = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.parse-timeout");
            Assert.Equal("webforms-markup", d.Extractor);
            Assert.Contains("P/Page.aspx.cs", d.Message);
            Assert.DoesNotContain(fragment.Edges, e => e.Kind == EdgeKinds.CodeBehind && e.Confidence == Confidence.Exact);
        }
        finally { release.Set(); }
    }

    [Fact]
    public void RealDirectiveNestThatPassesNoCapIsStoppedByTheBudget()
    {
        // 20,000 nested #if take about 1.5 s in Roslyn and its CancellationToken does not stop them: only the watchdog can.
        using var repo = new TempRepo()
            .Write("Lib/Slow.cs", string.Concat(Enumerable.Repeat("#if A\n", 20_000)) + "class C{}\n" + string.Concat(Enumerable.Repeat("#endif\n", 20_000)))
            .Write("Lib/Good.cs", "namespace G { public class Good { } }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Slow.cs", "Lib/Good.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), null, NoLineCaps with { ParseBudget = TimeSpan.FromMilliseconds(300) });
        var watch = Stopwatch.StartNew();
        var fragment = analyzer.Analyze(repo.Order());
        Assert.True(watch.ElapsedMilliseconds < 3500, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.parse-timeout" && d.Message.Contains("Lib/Slow.cs"));
        Assert.Contains(fragment.Nodes, n => n.Name == "Good");
    }

    [Fact]
    public void RealRawStringThatPassesNoCapIsStoppedByTheBudgetOrTheCancellationToken()
    {
        using var repo = new TempRepo()
            .Write("Lib/Slow.cs", "class C { string x = \"\"\"" + string.Concat(Enumerable.Repeat("a\n", 60_000)) + "\"\"\"; }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Slow.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), null, NoLineCaps with { ParseBudget = TimeSpan.FromMilliseconds(300) });
        var watch = Stopwatch.StartNew();
        var fragment = analyzer.Analyze(repo.Order());
        Assert.True(watch.ElapsedMilliseconds < 3500, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.parse-timeout");
    }

    [Fact]
    public void CallerCancellationStillWinsOverTheBudget()
    {
        using var release = new ManualResetEventSlim();
        using var repo = Repo("Spin1");
        using var cts = new CancellationTokenSource(200);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), Spinner(release), GuardLimits.Default with { ParseBudget = TimeSpan.FromSeconds(20) });
        try
        {
            var watch = Stopwatch.StartNew();
            Assert.ThrowsAny<OperationCanceledException>(() => analyzer.Analyze(repo.Order(), cts.Token));
            Assert.True(watch.ElapsedMilliseconds < 8000, $"took {watch.ElapsedMilliseconds} ms");
        }
        finally { release.Set(); }
    }

    // ---------- bind budget ----------

    [Fact]
    public void BindOverBudgetGivesTimeoutDiagnosticAndOtherProjectsAreStillBound()
    {
        using var repo = new TempRepo()
            .Write("A/Slow.cs", "namespace A1 { public class Slow { public void M() { System.Math.Abs(1); System.Math.Abs(2); } } }")
            .Write("B/Fast.cs", "namespace B1 { public class Fast { public void M() { System.Math.Abs(3); } } }")
            .Project("A/A.csproj", "A", ["A/Slow.cs"])
            .Project("B/B.csproj", "B", ["B/Fast.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), (stage, path) =>
        {
            if (stage == "bind" && path.Contains("Slow", StringComparison.Ordinal)) Thread.Sleep(700);
        }, GuardLimits.Default with { BindBudget = TimeSpan.FromMilliseconds(250) });
        var watch = Stopwatch.StartNew();
        var fragment = analyzer.Analyze(repo.Order());
        Assert.True(watch.ElapsedMilliseconds < 5000, $"took {watch.ElapsedMilliseconds} ms");
        var d = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.bind-timeout");
        Assert.Contains("'A'", d.Message);
        Assert.Contains("0.25", d.Message);
        Assert.Contains(fragment.Nodes, n => n.Name == "Slow"); // declarations were emitted before the call phase
        Assert.DoesNotContain(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.From.Contains("Slow"));
        Assert.Contains(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.From.Contains("Fast"));
    }

    [Fact]
    public void BindBudgetCountsAllPhasesOfAProjectTogether()
    {
        // Only the call phase probes; the budget starts at the first phase, so time spent there still counts after the first phases ran.
        using var repo = new TempRepo()
            .Write("A/F.cs", "namespace A1 { public class F { public void M() { System.Math.Abs(1); } } }")
            .Project("A/A.csproj", "A", ["A/F.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), (stage, path) => { if (stage == "bind") Thread.Sleep(300); },
            GuardLimits.Default with { BindBudget = TimeSpan.FromMilliseconds(150) });
        var fragment = analyzer.Analyze(repo.Order());
        Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.bind-timeout");
    }

    [Fact]
    public void RealQuadraticBindingIsStoppedByTheBindBudget()
    {
        // 20,000 methods with the same name and a call each: binding is quadratic and takes seconds without a budget.
        var source = new StringBuilder("class C { ");
        for (var i = 0; i < 20_000; i++) source.Append("void M(){ a<b, c>(d); } ");
        source.Append('}');
        using var repo = new TempRepo().Write("Lib/F.cs", source.ToString()).Project("Lib/Lib.csproj", "Lib", ["Lib/F.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), null, GuardLimits.Default with { BindBudget = TimeSpan.FromMilliseconds(500) });
        var watch = Stopwatch.StartNew();
        var fragment = analyzer.Analyze(repo.Order());
        Assert.True(watch.ElapsedMilliseconds < 4000, $"took {watch.ElapsedMilliseconds} ms");
        Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.bind-timeout");
    }

    [Fact]
    public void NormalProjectsNeverReportTimeouts()
    {
        using var repo = Repo("A", "B", "C");
        var fragment = new CSharpAnalyzer().Analyze(repo.Order());
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code is "csharp.parse-timeout" or "csharp.parse-skipped" or "csharp.bind-timeout");
        Assert.Equal(3, fragment.Nodes.Count(n => n.Kind == NodeKinds.File));
    }
}
