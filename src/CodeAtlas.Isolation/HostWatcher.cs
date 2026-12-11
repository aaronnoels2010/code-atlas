using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace CodeAtlas.Isolation;

/// <summary>Makes a worker end when its host is gone (SIGKILL, crash). The host passes its pid and start time in the environment.</summary>
public static class HostWatcher
{
    public const string HostPidVariable = "CODEATLAS_HOST_PID";
    public const string HostStartVariable = "CODEATLAS_HOST_START";
    public const int ExitHostGone = 5;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <summary>The variables a host sets for its workers.</summary>
    public static IEnumerable<KeyValuePair<string, string>> HostVariables()
    {
        using var self = Process.GetCurrentProcess();
        yield return new(HostPidVariable, self.Id.ToString(CultureInfo.InvariantCulture));
        yield return new(HostStartVariable, self.StartTime.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Starts a background watcher when the host variables are set. Does nothing otherwise.</summary>
    public static void StartFromEnvironment()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable(HostPidVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var pid)) return;
        long? start = long.TryParse(Environment.GetEnvironmentVariable(HostStartVariable), NumberStyles.None, CultureInfo.InvariantCulture, out var t) ? t : null;
        var parent = OperatingSystem.IsWindows() ? 0 : getppid();
        var thread = new Thread(() => Watch(pid, start, parent)) { IsBackground = true, Name = "host-watcher" };
        thread.Start();
    }

    private static void Watch(int pid, long? startTicks, int parent)
    {
        while (HostAlive(pid, startTicks, parent)) Thread.Sleep(PollInterval);
        Environment.Exit(ExitHostGone);
    }

    internal static bool HostAlive(int pid, long? startTicks, int parent)
    {
        // A new parent pid means the original parent ended (the process was re-parented). This also covers a zombie host and a reused pid.
        if (!OperatingSystem.IsWindows() && getppid() != parent) return false;
        try
        {
            using var host = Process.GetProcessById(pid);
            if (host.HasExited) return false;
            return startTicks is null || host.StartTime.ToUniversalTime().Ticks == startTicks;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException)
        {
            return false;
        }
    }

    [DllImport("libc")]
    private static extern int getppid();
}
