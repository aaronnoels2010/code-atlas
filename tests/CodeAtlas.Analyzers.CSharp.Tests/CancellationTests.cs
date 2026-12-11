using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class CancellationTests
{
    /// <summary>Many files with many calls, so one full analysis takes seconds.</summary>
    private static TempRepo BigRepo(int files)
    {
        var repo = new TempRepo();
        var sources = new List<string>();
        for (var i = 0; i < files; i++)
        {
            var sb = new StringBuilder($"namespace N{i % 20} {{ public partial class C{i} {{ public int V; ");
            for (var m = 0; m < 40; m++)
                sb.Append($"public int M{m}(int a) {{ var s = System.Math.Abs(a) + M{(m + 1) % 40}(a) + V; return s.ToString().Length + System.Math.Max(a, {m}); }} ");
            sb.Append("} }");
            var path = $"Lib/C{i}.cs";
            repo.Write(path, sb.ToString());
            sources.Add(path);
        }
        // Markup files make the WebForms analyzer compile the same project.
        repo.Write("Lib/P0.aspx", "<%@ Page CodeBehind=\"C0.cs\" Inherits=\"N0.C0\" %>\n<asp:Button runat=\"server\" OnClick=\"M1\" />");
        repo.Project("Lib/Lib.csproj", "Lib", sources.ToArray());
        return repo;
    }

    public static IEnumerable<object[]> Analyzers() =>
    [
        [new CSharpAnalyzer()],
        [new WebFormsAnalyzer()],
    ];

    [Theory]
    [MemberData(nameof(Analyzers))]
    public void PreCancelledTokenThrowsAtOnce(IAnalyzer analyzer)
    {
        using var repo = BigRepo(5);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var watch = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() => analyzer.Analyze(repo.Order(), cts.Token));
        Assert.True(watch.ElapsedMilliseconds < 1000, $"took {watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void CSharpTokenCancelledDuringAnalysisStopsPromptly()
    {
        using var repo = BigRepo(700);
        var order = repo.Order();
        var full = Stopwatch.StartNew();
        new CSharpAnalyzer().Analyze(order);
        var fullMs = full.ElapsedMilliseconds;
        Assert.True(fullMs > 2000, $"workload too small to test cancellation: {fullMs} ms");

        using var cts = new CancellationTokenSource();
        cts.CancelAfter(500);
        var watch = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() => new CSharpAnalyzer().Analyze(order, cts.Token));
        Assert.True(watch.ElapsedMilliseconds < 500 + 1500, $"stopped after {watch.ElapsedMilliseconds} ms (full run {fullMs} ms)");
    }

    [Fact]
    public void WebFormsTokenCancelledDuringAnalysisStopsPromptly()
    {
        using var repo = BigRepo(700);
        // Many markup files that each name a handler keep the WebForms analyzer busy in its own loop.
        for (var i = 0; i < 1500; i++)
            repo.Write($"Lib/Q{i}.aspx", $"<%@ Page CodeBehind=\"C{i % 700}.cs\" Inherits=\"N{(i % 700) % 20}.C{i % 700}\" %>\n<asp:Button runat=\"server\" OnClick=\"M1\" />");
        var order = repo.Order();
        var full = Stopwatch.StartNew();
        new WebFormsAnalyzer().Analyze(order);
        var fullMs = full.ElapsedMilliseconds;
        Assert.True(fullMs > 1500, $"workload too small to test cancellation: {fullMs} ms");

        using var cts = new CancellationTokenSource();
        cts.CancelAfter(400);
        var watch = Stopwatch.StartNew();
        Assert.Throws<OperationCanceledException>(() => new WebFormsAnalyzer().Analyze(order, cts.Token));
        Assert.True(watch.ElapsedMilliseconds < 400 + 1500, $"stopped after {watch.ElapsedMilliseconds} ms (full run {fullMs} ms)");
    }
}
