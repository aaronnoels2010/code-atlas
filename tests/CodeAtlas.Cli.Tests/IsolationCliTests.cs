using System.Diagnostics;
using System.Text;
using CodeAtlas.Analyzers.CSharp;
using CodeAtlas.Core;
using CodeAtlas.Isolation;

namespace CodeAtlas.Cli.Tests;

public class IsolationCliTests
{
    private const string CSharpAnchor = "ffdbc7311e57512702a97bd7d80d4aa1c37967c922586f8ac0e7041e166c4ea4";
    private const string WebJsAnchor = "38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198";

    [Fact]
    public async Task Isolated_scan_of_csharp_mixed_equals_anchor()
    {
        var r = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"));
        Assert.Equal(0, r.Code);
        Assert.Equal(CSharpAnchor, r.Out.Trim());
    }

    [Fact]
    public async Task Isolated_scan_of_web_js_equals_anchor()
    {
        var r = await CliHarness.Run("scan", CliHarness.WebJsRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"));
        Assert.Equal(0, r.Code);
        Assert.Equal(WebJsAnchor, r.Out.Trim());
    }

    [Fact]
    public async Task In_process_scan_equals_anchors()
    {
        var a = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"), "--in-process");
        var b = await CliHarness.Run("scan", CliHarness.WebJsRoot, "--in-process", "--out", Path.Combine(CliHarness.TempDir(), "s"));
        Assert.Equal(0, a.Code);
        Assert.Equal(CSharpAnchor, a.Out.Trim());
        Assert.Equal(0, b.Code);
        Assert.Equal(WebJsAnchor, b.Out.Trim());
    }

    [Theory]
    [InlineData("0")]
    [InlineData("86401")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1.5")]
    public async Task Invalid_deadline_is_a_usage_error(string value)
    {
        var r = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"), "--deadline", value);
        Assert.Equal(2, r.Code);
        Assert.Contains("--deadline", r.Err);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public async Task Deadline_without_value_is_a_usage_error()
    {
        var r = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"), "--deadline");
        Assert.Equal(2, r.Code);
        Assert.Contains("--deadline", r.Err);
    }

    [Fact]
    public async Task Deadline_bounds_are_accepted()
    {
        foreach (var v in new[] { "1", "86400" })
        {
            var r = await CliHarness.Run("scan", CliHarness.WebJsRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"), "--deadline", v);
            Assert.Equal(0, r.Code);
            // One second may expire on a loaded machine (a timeout diagnostic changes the ID); only the long deadline pins the anchor.
            if (v == "86400") Assert.Equal(WebJsAnchor, r.Out.Trim());
        }
    }

    [Fact]
    public void Usage_text_lists_the_new_options_but_not_the_worker_argument()
    {
        Assert.Contains("--in-process", CliTexts.Usage);
        Assert.Contains("--deadline", CliTexts.Usage);
        Assert.DoesNotContain("__worker", CliTexts.Usage);
    }

    [Fact]
    public async Task Worker_argument_answers_an_order_with_a_fragment()
    {
        var repo = CliHarness.CopyOf(CliHarness.WebJsRoot, "repo");
        var scan = CodeAtlas.Scanner.RepositoryScanner.Scan(repo, null, CancellationToken.None);
        var order = new WorkOrder(Path.GetFullPath(repo), scan.Files, scan.Projects, scan.DiskPaths);
        var psi = DotnetStart("__worker", "js-http-stub");
        using var p = Process.Start(psi)!;
        var errTask = p.StandardError.ReadToEndAsync();
        p.StandardInput.BaseStream.Write(Encoding.UTF8.GetBytes(WorkerProtocol.WriteOrder(order)));
        p.StandardInput.Close();
        var fragment = WorkerProtocol.ReadFragment(p.StandardOutput, 64 * 1024 * 1024);
        Assert.True(p.WaitForExit(30_000));
        Assert.Equal(0, p.ExitCode);
        Assert.NotEmpty(fragment.Nodes);
        Assert.Equal("", await errTask);
    }

    [Fact]
    public async Task Worker_argument_with_unknown_analyzer_exits_with_the_host_code()
    {
        using var p = Process.Start(DotnetStart("__worker", "nope"))!;
        p.StandardInput.Close();
        Assert.True(p.WaitForExit(30_000));
        Assert.Equal(WorkerHost.ExitUnknownAnalyzer, p.ExitCode);
        await p.StandardError.ReadToEndAsync();
    }

    [Fact]
    public async Task Hanging_bind_is_killed_at_the_deadline_and_the_other_analyzer_still_reports()
    {
        var repo = HangRepo();
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var clock = Stopwatch.StartNew();
        using var p = Process.Start(DotnetStart("scan", repo, "--out", snap, "--deadline", "5"))!;
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        Assert.True(p.WaitForExit(40_000), "scan did not end");
        var seconds = clock.Elapsed.TotalSeconds;
        Assert.Equal(0, p.ExitCode);
        Assert.True(seconds < 30, $"took {seconds:F1} s");
        Assert.Matches("^[0-9a-f]{64}$", (await outTask).Trim());
        _ = await errTask;
        var diagnostics = CodeAtlas.Core.SnapshotReader.Read(snap).Graph.Diagnostics;
        Assert.Contains(diagnostics, d => d.Code == "isolation.worker-timeout" && d.Message.Contains("csharp-roslyn"));
        Assert.Contains(diagnostics, d => d.Code == "link.http-no-endpoint" && d.Span?.FilePath == "app.js");
    }

    [Fact]
    public async Task Deadline_together_with_in_process_is_a_usage_error()
    {
        var r = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"), "--in-process", "--deadline", "10");
        Assert.Equal(2, r.Code);
        Assert.Contains("--deadline", r.Err);
        Assert.Contains("--in-process", r.Err);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public async Task Sigkill_of_the_scan_host_leaves_no_worker()
    {
        var (host, marker) = await StartHangingScan();
        try
        {
            Signal("KILL", host.Id);
            host.WaitForExit(5000);
            Assert.True(await WaitFor(() => WorkerPids(marker).Count == 0, 5_000), "worker survived the SIGKILL of its host");
        }
        finally { Cleanup(host, marker); }
    }

    [Fact]
    public async Task Sigterm_to_the_scan_host_only_ends_it_with_143_and_leaves_no_worker()
    {
        var (host, marker) = await StartHangingScan();
        try
        {
            Signal("TERM", host.Id);
            Assert.True(host.WaitForExit(15_000), "host did not exit on SIGTERM");
            Assert.Equal(143, host.ExitCode);
            Assert.Empty(WorkerPids(marker)); // the host kills the worker tree before it exits; the host watcher alone would be too late
            Assert.True(await WaitFor(() => WorkerPids(marker).Count == 0, 5_000), "worker survived the SIGTERM of its host");
        }
        finally { Cleanup(host, marker); }
    }

    [Fact]
    public async Task Sigint_to_the_scan_host_only_ends_it_with_130_and_leaves_no_worker()
    {
        var (host, marker) = await StartHangingScan();
        try
        {
            Signal("INT", host.Id);
            Assert.True(host.WaitForExit(15_000), "host did not exit on SIGINT");
            Assert.Equal(130, host.ExitCode);
            Assert.Empty(WorkerPids(marker)); // the host kills the worker tree before it exits; the host watcher alone would be too late
            Assert.True(await WaitFor(() => WorkerPids(marker).Count == 0, 5_000), "worker survived the SIGINT of its host");
        }
        finally { Cleanup(host, marker); }
    }

    private static async Task<(Process Host, string Marker)> StartHangingScan()
    {
        var copy = Path.Combine(CliHarness.TempDir(), "cli-" + Guid.NewGuid().ToString("N"));
        CliHarness.CopyDirectory(AppContext.BaseDirectory, copy);
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { UseShellExecute = false };
        foreach (var a in new[] { Path.Combine(copy, "CodeAtlas.Cli.dll"), "scan", HangRepo(), "--out", Path.Combine(CliHarness.TempDir(), "s"), "--deadline", "300" }) psi.ArgumentList.Add(a);
        var host = Process.Start(psi)!;
        var marker = Path.GetFileName(copy);
        if (!await WaitFor(() => WorkerPids(marker).Count > 0, 30_000))
        {
            Cleanup(host, marker);
            Assert.Fail("worker never started");
        }
        return (host, marker);
    }

    private static void Signal(string name, int pid)
    {
        using var k = Process.Start("kill", ["-" + name, pid.ToString()])!;
        k.WaitForExit();
    }

    private static void Cleanup(Process host, string marker)
    {
        try { host.Kill(true); } catch (Exception) { /* gone */ }
        foreach (var pid in WorkerPids(marker)) Signal("KILL", int.Parse(pid));
        host.Dispose();
    }

    [Fact]
    public async Task Cancel_kills_the_worker_and_leaves_no_child_process()
    {
        var copy = Path.Combine(CliHarness.TempDir(), "cli-" + Guid.NewGuid().ToString("N"));
        CliHarness.CopyDirectory(AppContext.BaseDirectory, copy);
        var launcher = TestLauncher.For(Path.Combine(copy, "CodeAtlas.Cli.dll"));
        var pipeline = new ScanPipeline([new ProcessAnalyzer(new CSharpAnalyzer(), launcher, new IsolationOptions(TimeSpan.FromSeconds(120)))], []);
        var repo = HangRepo();
        using var cts = new CancellationTokenSource();
        var o = new StringWriter();
        var e = new StringWriter();
        var run = Task.Run(() => CliApp.RunAsync(["scan", repo, "--out", Path.Combine(CliHarness.TempDir(), "s")], new StringReader(""), o, e, pipeline, cts.Token));
        var marker = Path.GetFileName(copy);
        Assert.True(await WaitFor(() => WorkerPids(marker).Count > 0, 30_000), "worker never started");
        var clock = Stopwatch.StartNew();
        cts.Cancel();
        Assert.Equal(130, await run.WaitAsync(TimeSpan.FromSeconds(30)));
        Assert.True(clock.Elapsed.TotalSeconds < 15);
        Assert.True(await WaitFor(() => WorkerPids(marker).Count == 0, 10_000), "worker process is still alive");
    }

    private static async Task<bool> WaitFor(Func<bool> condition, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return condition();
    }

    private static List<string> WorkerPids(string marker)
    {
        var psi = new ProcessStartInfo("pgrep", ["-f", marker + ".*__worker"]) { RedirectStandardOutput = true };
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    private static ProcessStartInfo DotnetStart(params string[] args)
    {
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll"));
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Proven hang (decisions.md): a 400 KB bind with 100,000 generic-looking comparisons never checks the token. A tiny JS file feeds the other analyzer.</summary>
    private static string HangRepo()
    {
        var repo = Path.Combine(CliHarness.TempDir(), "hang");
        Directory.CreateDirectory(repo);
        File.WriteAllText(Path.Combine(repo, "Hang.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        var sb = new StringBuilder("class A{ void M(){ var y=a");
        for (var i = 0; i < 100_000; i++) sb.Append("<b>a");
        sb.Append("<b>(c);}}");
        File.WriteAllText(Path.Combine(repo, "A.cs"), sb.ToString());
        File.WriteAllText(Path.Combine(repo, "app.js"), "fetch('/api/x');\n");
        return repo;
    }
}
