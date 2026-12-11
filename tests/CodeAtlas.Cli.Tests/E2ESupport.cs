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

    /// <summary>Pids whose command line matches the pattern (pgrep -f).</summary>
    public static List<string> Pids(string pattern)
    {
        using var p = Process.Start(new ProcessStartInfo("pgrep", ["-f", pattern]) { RedirectStandardOutput = true })!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
    }

    public static void KillAll(string pattern)
    {
        foreach (var pid in Pids(pattern))
        {
            using var k = Process.Start("kill", ["-KILL", pid])!;
            k.WaitForExit();
        }
    }
}

/// <summary>A fake node binary (shell script). It answers --version with v20.0.0 and runs the body otherwise.</summary>
internal sealed class FakeNodeDir : IDisposable
{
    private static int _counter = Random.Shared.Next(100_000, 800_000);

    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "atlas-e2e-fake-" + Guid.NewGuid().ToString("N"));
    public string NodePath => Path.Combine(Dir, "node");
    /// <summary>A unique sleep duration: the pattern "sleep N" finds the hanging child and nothing else.</summary>
    public int SleepSeconds { get; } = Interlocked.Increment(ref _counter);
    public string SleepPattern => $"sleep {SleepSeconds}";

    public FakeNodeDir(string kind)
    {
        Directory.CreateDirectory(Dir);
        var body = kind switch
        {
            "hang" => $"sleep {SleepSeconds}\n",
            "crash" => "cat > /dev/null\necho crashed >&2\nexit 3\n",
            "garbage" => "cat > /dev/null\necho 'this is not json'\n",
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        File.WriteAllText(NodePath, "#!/bin/sh\nif [ \"$1\" = \"--version\" ]; then echo v20.0.0; exit 0; fi\n" + body);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(NodePath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public void Dispose()
    {
        E2ESupport.KillAll(SleepPattern);
        try { Directory.Delete(Dir, true); } catch (IOException) { /* temp */ }
    }
}
