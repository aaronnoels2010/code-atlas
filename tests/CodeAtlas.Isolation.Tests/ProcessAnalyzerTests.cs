using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation.Tests;

public sealed class ProcessAnalyzerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ca-iso-" + Guid.NewGuid().ToString("N"));

    public ProcessAnalyzerTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        foreach (var pid in Pids()) { try { Process.GetProcessById(pid).Kill(true); } catch (Exception) { /* already gone */ } }
        try { Directory.Delete(_root, true); } catch (IOException) { /* best effort */ }
    }

    private static WorkerLauncher Launcher()
    {
        var host = Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet" ? Environment.ProcessPath! : "dotnet";
        return new WorkerLauncher(host, [Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Isolation.TestWorker.dll")]);
    }

    /// <summary>The inner analyzer throws when run in the host: only the worker may run it.</summary>
    private sealed class HostMustNotRun(string id) : IAnalyzer
    {
        public string Id => id;
        public string Version => "9.9";
        public bool CanAnalyze(WorkOrder order) => order.Files.Count > 0;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => throw new InvalidOperationException("ran in host");
    }

    private ProcessAnalyzer Make(string mode, TimeSpan? deadline = null, long maxOutput = 64L * 1024 * 1024, long maxMemory = 4L * 1024 * 1024 * 1024, WorkerLauncher? launcher = null) =>
        new(new HostMustNotRun(mode), launcher ?? Launcher(), new IsolationOptions(deadline ?? TimeSpan.FromSeconds(10), maxOutput, maxMemory));

    private WorkOrder Order() => Samples.Order(_root);

    private List<int> Pids()
    {
        var f = Path.Combine(_root, "pids.txt");
        return File.Exists(f) ? File.ReadAllLines(f).Where(l => int.TryParse(l, out _)).Select(int.Parse).ToList() : [];
    }

    private static bool Alive(int pid)
    {
        try { return !Process.GetProcessById(pid).HasExited; }
        catch (ArgumentException) { return false; }
    }

    private static void AssertAllDead(IReadOnlyList<int> pids)
    {
        var sw = Stopwatch.StartNew();
        while (pids.Any(Alive) && sw.Elapsed < TimeSpan.FromSeconds(3)) Thread.Sleep(50);
        Assert.All(pids, pid => Assert.False(Alive(pid), $"process {pid} survived"));
    }

    private static Diagnostic Single(GraphFragment f)
    {
        Assert.Empty(f.Nodes);
        Assert.Empty(f.Edges);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("isolation", d.Extractor);
        Assert.Null(d.Span);
        return d;
    }

    [Fact]
    public void Decorates_id_version_and_can_analyze_of_the_inner_analyzer()
    {
        var a = Make("ok");
        Assert.Equal("ok", a.Id);
        Assert.Equal("9.9", a.Version);
        Assert.True(a.CanAnalyze(Order()));
        Assert.False(a.CanAnalyze(Order() with { Files = [] }));
    }

    [Fact]
    public void Launcher_for_current_process_uses_the_process_path_and_adds_the_entry_dll_for_dotnet()
    {
        var l = WorkerLauncher.ForCurrentProcess();
        Assert.Equal(Environment.ProcessPath, l.FileName);
        if (Path.GetFileNameWithoutExtension(l.FileName) == "dotnet") Assert.Equal([Environment.GetCommandLineArgs()[0]], l.LeadingArguments);
        else Assert.Empty(l.LeadingArguments);
    }

    [Fact]
    public void Ok_worker_returns_the_fragment_byte_equal_to_the_in_process_one()
    {
        var result = Make("ok").Analyze(Order());
        Assert.Equal(Samples.Written(Samples.Fragment()), Samples.Written(result));
    }

    [Fact]
    public void Worker_runs_in_the_repo_root_with_server_gc_off()
    {
        var d = Assert.Single(Make("info").Analyze(Order()).Diagnostics);
        var cwd = d.Message.Split('|')[0];
        Assert.Equal(Path.GetFileName(_root), Path.GetFileName(cwd)); // /var is a symlink to /private/var on macOS
        Assert.Equal("0", d.Message.Split('|')[1]);
    }

    [Fact]
    public void The_child_sees_the_settings_of_the_order()
    {
        var settings = new Dictionary<string, string> { ["b"] = "{\"x\":\"\u00c4 \\\"q\\\"\"}", ["a"] = "{}" };
        var d = Assert.Single(Make("settings").Analyze(Order() with { Settings = settings }).Diagnostics);
        Assert.Equal("a={}|b={\"x\":\"\u00c4 \\\"q\\\"\"}", d.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_child_sees_no_settings_when_null_or_empty(bool empty)
    {
        var d = Assert.Single(Make("settings").Analyze(Order() with { Settings = empty ? new Dictionary<string, string>() : null }).Diagnostics);
        Assert.Equal("none", d.Message);
    }

    [Fact]
    public void Hang_is_killed_at_the_deadline_with_its_whole_process_tree()
    {
        var deadline = TimeSpan.FromSeconds(3);
        var sw = Stopwatch.StartNew();
        var d = Single(Make("hang", deadline).Analyze(Order()));
        Assert.True(sw.Elapsed < deadline + TimeSpan.FromSeconds(5), $"took {sw.Elapsed}");
        Assert.Equal("isolation.worker-timeout", d.Code);
        Assert.Contains("hang", d.Message);
        var pids = Pids();
        Assert.Equal(2, pids.Count);
        AssertAllDead(pids);
    }

    [Fact]
    public void Crash_exit_code_is_reported_with_the_stderr_tail()
    {
        var d = Single(Make("crash-exit-7").Analyze(Order()));
        Assert.Equal("isolation.worker-crashed", d.Code);
        Assert.Contains("exit code 7", d.Message);
        Assert.Contains("crash marker", d.Message);
    }

    [Fact]
    public void Stack_overflow_is_reported_as_crashed_and_the_stderr_tail_is_capped()
    {
        var d = Single(Make("stack-overflow").Analyze(Order()));
        Assert.Equal("isolation.worker-crashed", d.Code);
        Assert.True(d.Message.Length < 8192, $"message length {d.Message.Length}");
        AssertAllDead(Pids());
    }

    [Fact]
    public void Garbage_answer_is_a_protocol_error()
    {
        var d = Single(Make("garbage").Analyze(Order()));
        Assert.Equal("isolation.worker-protocol", d.Code);
    }

    [Fact]
    public void Flood_over_the_output_cap_is_killed_as_a_protocol_error()
    {
        var sw = Stopwatch.StartNew();
        var d = Single(Make("flood", maxOutput: 1024 * 1024).Analyze(Order()));
        Assert.Equal("isolation.worker-protocol", d.Code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed}");
    }

    [Fact]
    public void Memory_over_the_cap_kills_the_worker()
    {
        var sw = Stopwatch.StartNew();
        var d = Single(Make("memory-hog", maxMemory: 250L * 1024 * 1024).Analyze(Order()));
        Assert.Equal("isolation.worker-memory", d.Code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10), $"took {sw.Elapsed}");
        AssertAllDead(Pids());
    }

    [Fact]
    public void Cancel_kills_a_worker_that_ignores_signals_and_throws()
    {
        using var cts = new CancellationTokenSource();
        var analyzer = Make("ignore-cancel", TimeSpan.FromSeconds(60));
        var task = Task.Run(() => analyzer.Analyze(Order(), cts.Token));
        var sw = Stopwatch.StartNew();
        while (Pids().Count < 2 && sw.Elapsed < TimeSpan.FromSeconds(10)) Thread.Sleep(50);
        var pids = Pids();
        Assert.Equal(2, pids.Count);
        cts.Cancel();
        var ex = Assert.ThrowsAny<OperationCanceledException>(() => task.GetAwaiter().GetResult());
        Assert.NotNull(ex);
        AssertAllDead(pids);
    }

    [Fact]
    public void Already_cancelled_token_throws_before_a_worker_starts()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Make("hang").Analyze(Order(), cts.Token));
        Assert.Empty(Pids());
    }

    [Fact]
    public void Missing_executable_is_reported_as_crashed_and_does_not_throw()
    {
        var d = Single(Make("ok", launcher: new WorkerLauncher(Path.Combine(_root, "no-such-exe"), [])).Analyze(Order()));
        Assert.Equal("isolation.worker-crashed", d.Code);
        Assert.Contains("ok", d.Message);
    }

    [Fact]
    public void Unknown_analyzer_id_in_the_worker_is_reported_as_crashed_with_exit_code_3()
    {
        var d = Single(Make("not-known-to-worker").Analyze(Order()));
        Assert.Equal("isolation.worker-crashed", d.Code);
        Assert.Contains("exit code 3", d.Message);
    }

    [Fact]
    public void Worker_dies_when_its_host_is_killed_with_sigkill()
    {
        var psi = new ProcessStartInfo(Launcher().FileName) { UseShellExecute = false };
        foreach (var a in Launcher().LeadingArguments) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("__host");
        psi.ArgumentList.Add("hang");
        psi.ArgumentList.Add(_root);
        using var host = Process.Start(psi)!;
        try
        {
            var sw = Stopwatch.StartNew();
            while (Pids().Count < 2 && sw.Elapsed < TimeSpan.FromSeconds(30)) Thread.Sleep(50);
            var pids = Pids();
            Assert.Equal(2, pids.Count);
            Assert.All(pids, pid => Assert.True(Alive(pid)));
            Kill9(host.Id);
            host.WaitForExit(5000);
            sw.Restart();
            while (pids.Any(Alive) && sw.Elapsed < TimeSpan.FromSeconds(5)) Thread.Sleep(50);
            Assert.All(pids, pid => Assert.False(Alive(pid), $"process {pid} survived its host"));
        }
        finally
        {
            try { host.Kill(true); } catch (Exception) { /* gone */ }
        }
    }

    private static void Kill9(int pid)
    {
        using var k = Process.Start("kill", ["-9", pid.ToString()])!;
        k.WaitForExit();
    }

    [Fact]
    public void Worker_that_exits_before_reading_a_very_large_order_gives_a_clean_diagnostic()
    {
        var order = Samples.Order(_root);
        var files = Enumerable.Range(0, 300_000).Select(i => new ScannedFile($"src/dir{i % 100}/File{i}.cs", "csharp", "0123456789abcdef0123456789abcdef", 12)).ToList();
        var big = order with { Files = files };
        Assert.True(WorkerProtocol.WriteOrder(big).Length > 30_000_000);
        var sw = Stopwatch.StartNew();
        var d = Single(Make("early-exit", TimeSpan.FromSeconds(30)).Analyze(big));
        Assert.Contains(d.Code, new[] { "isolation.worker-protocol", "isolation.worker-crashed" });
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), $"took {sw.Elapsed}");
    }

    [Fact]
    public void Worker_that_writes_100_MB_to_stderr_and_a_valid_answer_is_accepted()
    {
        var sw = Stopwatch.StartNew();
        var f = Make("stderr-flood", TimeSpan.FromSeconds(60)).Analyze(Order());
        Assert.Equal("x.flood", Assert.Single(f.Diagnostics).Code);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(50), $"took {sw.Elapsed}");
    }
}
