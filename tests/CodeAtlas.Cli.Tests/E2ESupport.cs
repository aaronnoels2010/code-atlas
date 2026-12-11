using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

internal sealed record ChildResult(int Code, string Out, string Err, double Seconds);

internal static class E2ESupport
{
    public static string VueTsRoot { get; } = FindUp("fixtures/vue-ts");

    public static string FindUp(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(relative + " not found above " + AppContext.BaseDirectory);
    }

    public static Graph ReadGraph(string snapshotDir) => SnapshotReader.Read(snapshotDir).Graph;

    /// <summary>Runs the built CLI in a child process with its own environment (null value removes a variable).</summary>
    public static async Task<ChildResult> RunChild(string[] args, IReadOnlyDictionary<string, string?>? env = null, int timeoutMs = 120_000)
    {
        var psi = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll"));
        foreach (var a in args) psi.ArgumentList.Add(a);
        if (env is not null)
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
        using var cts = new CancellationTokenSource(timeoutMs);
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { /* gone */ }
            Assert.Fail($"child scan did not end within {timeoutMs} ms");
        }
        return new ChildResult(p.ExitCode, await outTask, await errTask, clock.Elapsed.TotalSeconds);
    }

    public static async Task<bool> WaitFor(Func<bool> condition, int ms)
    {
        var clock = Stopwatch.StartNew();
        while (clock.ElapsedMilliseconds < ms)
        {
            if (condition()) return true;
            await Task.Delay(100);
        }
        return condition();
    }

    /// <summary>Pids whose command line matches the pattern.</summary>
    public static List<int> Pids(string pattern) => ProcessTools.FindByCommandLine(pattern);

    public static void KillAll(string pattern) => ProcessTools.KillByCommandLine(pattern);

    /// <summary>A worker launcher whose workers see CODEATLAS_NODE; the test process environment stays untouched.</summary>
    public static CodeAtlas.Isolation.WorkerLauncher LauncherWithNode(string nodePath, string cli)
    {
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        if (!OperatingSystem.IsWindows()) return new CodeAtlas.Isolation.WorkerLauncher("/usr/bin/env", ["CODEATLAS_NODE=" + nodePath, dotnet, cli]);
        var script = Path.Combine(CliHarness.TempDir(), "worker-env.cmd");
        File.WriteAllText(script, $"@echo off\r\nset \"CODEATLAS_NODE={nodePath}\"\r\n%*\r\n");
        return new CodeAtlas.Isolation.WorkerLauncher(script, [dotnet, cli]);
    }
}

/// <summary>A fake node binary (shell script, or batch file on Windows). It answers --version with v20.0.0 and runs the body otherwise.</summary>
internal sealed class FakeNodeDir : IDisposable
{
    private static int _counter = Random.Shared.Next(100_000, 800_000);

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "atlas-e2e-fake-" + Guid.NewGuid().ToString("N"));
    public string NodePath => Path.Combine(Dir, OperatingSystem.IsWindows() ? "node.cmd" : "node");
    /// <summary>A unique sleep duration: the pattern finds the hanging child and nothing else.</summary>
    public int SleepSeconds { get; } = Interlocked.Increment(ref _counter);
    public string SleepPattern => OperatingSystem.IsWindows() ? $"-n {SleepSeconds} 127.0.0.1" : $"sleep {SleepSeconds}";

    public FakeNodeDir(string kind)
    {
        Directory.CreateDirectory(Dir);
        if (OperatingSystem.IsWindows())
        {
            var windowsBody = kind switch
            {
                "hang" => $"ping -n {SleepSeconds} 127.0.0.1 >nul\r\n",
                "crash" => "findstr \"^\" >nul\r\necho crashed 1>&2\r\nexit /b 3\r\n",
                "garbage" => "findstr \"^\" >nul\r\necho this is not json\r\n",
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            };
            File.WriteAllText(NodePath, "@echo off\r\nif \"%~1\"==\"--version\" (\r\n  echo v20.0.0\r\n  exit /b 0\r\n)\r\n" + windowsBody);
            return;
        }
        var body = kind switch
        {
            "hang" => $"sleep {SleepSeconds}\n",
            "crash" => "cat > /dev/null\necho crashed >&2\nexit 3\n",
            "garbage" => "cat > /dev/null\necho 'this is not json'\n",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        File.WriteAllText(NodePath, "#!/bin/sh\nif [ \"$1\" = \"--version\" ]; then echo v20.0.0; exit 0; fi\n" + body);
        File.SetUnixFileMode(NodePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose()
    {
        E2ESupport.KillAll(SleepPattern);
        try { Directory.Delete(Dir, true); } catch (IOException) { /* temp */ }
    }
}
