using System.Diagnostics;

namespace CodeAtlas.Cli.Tests;

/// <summary>A scanned repo must never decide which program the scan runs.</summary>
public class E2ESecurityTests
{
    [Fact]
    public async Task A_planted_bin_node_in_the_repo_is_never_run_when_PATH_has_a_relative_bin_entry()
    {
        ToolchainSetup.Require();
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts-planted");
        var bin = Path.Combine(repo, "bin");
        Directory.CreateDirectory(bin);
        var marker = Path.Combine(CliHarness.TempDir(), "marker-planted");
        var node = Path.Combine(bin, "node");
        File.WriteAllText(node, $"#!/bin/sh\ntouch '{marker}'\necho v20.0.0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(node, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var path = "bin" + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH");
        var r = await RunInDirectory(repo, ["scan", repo, "--out", snap], new() { ["PATH"] = path, ["CODEATLAS_NODE"] = null });

        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.False(File.Exists(marker), "the repo's own bin/node ran");
    }

    [Fact]
    public async Task A_relative_CODEATLAS_NODE_is_never_run_and_gives_node_missing()
    {
        ToolchainSetup.Require();
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts-planted2");
        var marker = Path.Combine(CliHarness.TempDir(), "marker-relative");
        var node = Path.Combine(repo, "node");
        File.WriteAllText(node, $"#!/bin/sh\ntouch '{marker}'\necho v20.0.0\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(node, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await RunInDirectory(repo, ["scan", repo, "--out", snap], new() { ["CODEATLAS_NODE"] = "node" });

        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.False(File.Exists(marker), "the repo's own node ran");
        Assert.Contains(E2ESupport.ReadGraph(snap).Diagnostics, d => d.Code == "frontend.node-missing");
    }

    private static async Task<ChildResult> RunInDirectory(string cwd, string[] args, Dictionary<string, string?> env)
    {
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = cwd,
        };
        psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll"));
        foreach (var a in args) psi.ArgumentList.Add(a);
        foreach (var kv in env)
        {
            if (kv.Value is null) psi.Environment.Remove(kv.Key);
            else psi.Environment[kv.Key] = kv.Value;
        }
        var clock = Stopwatch.StartNew();
        using var p = Process.Start(psi)!;
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(180_000);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { /* gone */ }
            Assert.Fail("child scan did not end within 180 s");
        }
        return new ChildResult(p.ExitCode, await outTask, await errTask, clock.Elapsed.TotalSeconds);
    }
}
