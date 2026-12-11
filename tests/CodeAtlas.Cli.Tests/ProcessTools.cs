using System.Diagnostics;

namespace CodeAtlas.Cli.Tests;

/// <summary>Finds and kills processes by command line on Unix (pgrep) and on Windows (CIM).</summary>
internal static class ProcessTools
{
    private const string PatternVariable = "ATLAS_TEST_PATTERN";

    // The pattern travels in an environment variable, so the query process never matches its own command line.
    private const string WindowsQuery =
        "Get-CimInstance Win32_Process | Where-Object { $_.ProcessId -ne $PID -and $_.CommandLine -match $env:" + PatternVariable + " } | ForEach-Object { $_.ProcessId }";

    /// <summary>Ids of the processes whose command line matches the regular expression.</summary>
    public static List<int> FindByCommandLine(string pattern)
    {
        var psi = OperatingSystem.IsWindows()
            ? new ProcessStartInfo("powershell", ["-NoProfile", "-NonInteractive", "-Command", WindowsQuery])
            : new ProcessStartInfo("pgrep", ["-f", pattern]);
        psi.RedirectStandardOutput = true;
        psi.Environment[PatternVariable] = pattern;
        using var p = Process.Start(psi)!;
        var text = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text.Split(['\n', '\r'], StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
    }

    public static void Kill(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            process.Kill();
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // already gone
        }
    }

    public static void KillByCommandLine(string pattern)
    {
        foreach (var pid in FindByCommandLine(pattern)) Kill(pid);
    }
}
