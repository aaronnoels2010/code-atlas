using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation;

/// <summary>Runs one analyzer in a child process that the host can kill (ADR-003).</summary>
public sealed class ProcessAnalyzer : IAnalyzer
{
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ExitGrace = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan FaultGrace = TimeSpan.FromSeconds(1);

    private readonly IAnalyzer _inner;
    private readonly WorkerLauncher _launcher;
    private readonly IsolationOptions _options;

    public ProcessAnalyzer(IAnalyzer inner, WorkerLauncher launcher, IsolationOptions options)
    {
        _inner = inner;
        _launcher = launcher;
        _options = options;
    }

    /// <summary>The analyzer that runs in the child process.</summary>
    public IAnalyzer Inner => _inner;

    public string Id => _inner.Id;
    public string Version => _inner.Version;
    public bool CanAnalyze(WorkOrder order) => _inner.CanAnalyze(order);

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Process process;
        try { process = Process.Start(StartInfo(order)) ?? throw new InvalidOperationException(IsolationTexts.NoProcessStarted); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return Failure(IsolationTexts.DiagCrashed, IsolationTexts.WorkerStartFailed(Id, e.Message));
        }

        using (process)
        {
            var stderr = new TailReader(process.StandardError, _options.StderrTailBytes);
            var stderrTask = Task.Run(stderr.Run, CancellationToken.None);
            var stdoutTask = Task.Run(() => WorkerProtocol.ReadFragment(process.StandardOutput, _options.MaxOutputBytes), CancellationToken.None);
            _ = stdoutTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
            var orderJson = WorkerProtocol.WriteOrder(order);
            _ = Task.Run(() => WriteOrder(process, orderJson), CancellationToken.None);
            try
            {
                return Supervise(process, stdoutTask, stderrTask, stderr, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                Kill(process);
                throw;
            }
        }
    }

    private GraphFragment Supervise(Process process, Task<GraphFragment> stdoutTask, Task stderrTask, TailReader stderr, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        while (!stdoutTask.IsCompleted)
        {
            var remaining = _options.Deadline - clock.Elapsed;
            if (remaining <= TimeSpan.Zero)
            {
                Kill(process);
                return Failure(IsolationTexts.DiagTimeout, IsolationTexts.WorkerTimeout(Id, _options.Deadline));
            }
            if (Task.WaitAny([stdoutTask], (int)(remaining < PollInterval ? remaining : PollInterval).TotalMilliseconds, ct) >= 0) break;
            var rss = ResidentBytes(process);
            if (rss > _options.MaxWorkerMemoryBytes)
            {
                Kill(process);
                return Failure(IsolationTexts.DiagMemory, IsolationTexts.WorkerMemory(Id, _options.MaxWorkerMemoryBytes, rss));
            }
        }

        var fault = stdoutTask.IsFaulted ? stdoutTask.Exception!.GetBaseException() : null;
        var exited = WaitForExit(process, fault is null ? ExitGrace : FaultGrace, ct);
        if (!exited) Kill(process);
        stderrTask.Wait(FaultGrace, CancellationToken.None);
        var tail = stderr.Text;
        if (exited && process.ExitCode != 0)
            return Failure(IsolationTexts.DiagCrashed, IsolationTexts.WorkerCrashed(Id, process.ExitCode, tail));
        if (fault is not null)
            return Failure(IsolationTexts.DiagProtocol, IsolationTexts.WorkerProtocol(Id, fault.Message, tail));
        return stdoutTask.Result;
    }

    private ProcessStartInfo StartInfo(WorkOrder order)
    {
        var psi = new ProcessStartInfo(_launcher.FileName)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = Utf8,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = order.RepoRoot,
        };
        foreach (var a in _launcher.LeadingArguments) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add(WorkerLauncher.WorkerArgument);
        psi.ArgumentList.Add(Id);
        psi.Environment["DOTNET_gcServer"] = "0";
        foreach (var (name, value) in HostWatcher.HostVariables()) psi.Environment[name] = value;
        return psi;
    }

    private static void WriteOrder(Process process, string json)
    {
        try
        {
            process.StandardInput.Write(json);
            process.StandardInput.Close();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The worker ended before it read the order; the exit code or the answer reports that.
        }
    }

    private static long ResidentBytes(Process process)
    {
        try
        {
            process.Refresh();
            return process.HasExited ? 0 : process.WorkingSet64;
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return 0;
        }
    }

    private static bool WaitForExit(Process process, TimeSpan timeout, CancellationToken ct) =>
        process.WaitForExitAsync(ct).Wait(timeout, ct);

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(KillWait);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

    private GraphFragment Failure(string code, string message) =>
        new([], [], [new Diagnostic(code, message, null, IsolationTexts.Extractor)]);

    /// <summary>Reads stderr to the end and keeps only the last characters.</summary>
    private sealed class TailReader(TextReader reader, int cap)
    {
        private readonly StringBuilder _tail = new();

        public string Text { get { lock (_tail) return _tail.ToString(); } }

        public void Run()
        {
            var buffer = new char[1024];
            try
            {
                int n;
                while ((n = reader.Read(buffer, 0, buffer.Length)) > 0)
                {
                    lock (_tail)
                    {
                        _tail.Append(buffer, 0, n);
                        if (_tail.Length > cap) _tail.Remove(0, _tail.Length - cap);
                    }
                }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // Pipe closed by a kill.
            }
        }
    }
}
