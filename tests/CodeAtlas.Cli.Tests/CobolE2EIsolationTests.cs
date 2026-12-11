using CodeAtlas.Core;
using CodeAtlas.Isolation;

namespace CodeAtlas.Cli.Tests;

/// <summary>The cobol analyzer runs in the ADR-003 worker child process, not in the scan host, and no worker outlives the scan.
/// The default pipeline is wrapped exactly as the CLI does (every analyzer in a ProcessAnalyzer) with a launcher that records each worker start.
/// The global launcher seam is NOT changed: other test classes run in parallel and would start workers through it.</summary>
public class CobolE2EIsolationTests
{
    /// <summary>A copy of the CLI in a unique folder (its name is the pgrep marker) and a wrapper script that records every worker start, then runs the real worker.</summary>
    private static (string Marker, string Log, ScanPipeline Pipeline) Wrapped()
    {
        var copy = Path.Combine(CliHarness.TempDir(), "cli-" + Guid.NewGuid().ToString("N"));
        CliHarness.CopyDirectory(AppContext.BaseDirectory, copy);
        var log = Path.Combine(CliHarness.TempDir(), "workers.log");
        var script = Path.Combine(CliHarness.TempDir(), OperatingSystem.IsWindows() ? "worker.cmd" : "worker.sh");
        File.WriteAllText(script, OperatingSystem.IsWindows()
            ? $"@echo off\r\n>>\"{log}\" echo %*\r\n%*\r\n"
            : $"#!/bin/sh\necho \"$@\" >> '{log}'\nexec \"$@\"\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        var launcher = new WorkerLauncher(script, [dotnet, Path.Combine(copy, "CodeAtlas.Cli.dll")]);
        var options = new IsolationOptions(TimeSpan.FromSeconds(120));
        var defaults = ScanPipeline.Default;
        var pipeline = defaults with { Analyzers = defaults.Analyzers.Select(a => (CodeAtlas.Core.IAnalyzer)new ProcessAnalyzer(a, launcher, options)).ToList() };
        return (Path.GetFileName(copy), log, pipeline);
    }

    private static async Task<(int Code, string Out, string Err, string Snap)> Run(string repo, ScanPipeline pipeline)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", repo, "--out", snap], new StringReader(""), o, e, pipeline, CancellationToken.None);
        return (code, o.ToString(), e.ToString(), snap);
    }

    [Fact]
    public async Task The_cobol_analyzer_runs_in_one_worker_and_none_is_left()
    {
        var (marker, log, pipeline) = Wrapped();
        var r = await Run(CobolE2ESupport.Fixture("cobol-free"), pipeline);
        Assert.True(r.Code == 0, r.Err);
        var cobol = Assert.Single(File.ReadAllLines(log), l => l.EndsWith("__worker cobol", StringComparison.Ordinal));
        Assert.Contains(marker, cobol);
        var graph = SnapshotReader.Read(r.Snap).Graph;
        Assert.DoesNotContain(graph.Diagnostics, d => d.Code.StartsWith("isolation.", StringComparison.Ordinal));
        Assert.Contains(graph.Nodes, n => n.Extractor == "cobol");   // its facts came back from the worker
        Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(marker + ".*__worker").Count == 0, 5_000), "a worker process is left");

        // The in-process scan (no wrapper) gives the same ID as the isolated scan.
        var inProcess = await CobolE2ESupport.Scan(CobolE2ESupport.Fixture("cobol-free"), inProcess: true);
        Assert.Equal(r.Out.Trim(), inProcess.Id);
    }

    [Fact]
    public async Task The_default_cli_scan_in_its_own_process_leaves_no_worker_and_gives_the_same_id()
    {
        var copy = Path.Combine(CliHarness.TempDir(), "cli-" + Guid.NewGuid().ToString("N"));
        CliHarness.CopyDirectory(AppContext.BaseDirectory, copy);
        var marker = Path.GetFileName(copy);
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet") { RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true };
        foreach (var a in new[] { Path.Combine(copy, "CodeAtlas.Cli.dll"), "scan", CobolE2ESupport.Fixture("cobol-ibm"), "--out", Path.Combine(CliHarness.TempDir(), "snap") }) psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.StandardInput.Close();
        var outText = await p.StandardOutput.ReadToEndAsync();
        _ = await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        Assert.Equal(0, p.ExitCode);
        Assert.Equal((await CobolE2ESupport.Scan(CobolE2ESupport.Fixture("cobol-ibm"), inProcess: true)).Id, outText.Trim());
        Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(marker).Count == 0, 5_000), "a process of the CLI copy is left");
    }

    [Fact]
    public async Task A_section_with_no_cobol_file_starts_no_cobol_worker()
    {
        var (_, log, pipeline) = Wrapped();
        var r = await Run(CobolE2ESupport.Repo("""{"analyzers":{"cobol":{"tabStop":4}}}""", ("a.txt", "x")), pipeline);
        Assert.Equal(0, r.Code);
        Assert.False(File.Exists(log) && File.ReadAllLines(log).Any(l => l.EndsWith("__worker cobol", StringComparison.Ordinal)));
    }
}
