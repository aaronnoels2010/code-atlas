using System.ComponentModel;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeAtlas.Analyzers.Frontend;

/// <summary>Result of one process run. <see cref="ExitCode"/> is -1 when the process did not start or was killed.</summary>
internal sealed record NodeResult(int ExitCode, string Stdout, string StderrTail, bool Overflow, bool TimedOut = false);

/// <summary>Runs a node process: argument list (no shell), request on stdin, capped stdout, capped stderr tail, tree kill.</summary>
internal static class NodeRunner
{
    public const int StderrTailChars = 4096;
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Short = TimeSpan.FromSeconds(1);
    private static readonly UTF8Encoding Utf8 = new(false);
    private static readonly ConcurrentDictionary<string, int?> Versions = new(StringComparer.Ordinal);

    /// <summary>Major version of <c>node --version</c>, cached per binary on success only. Null when it cannot run or the text is not a version.</summary>
    public static int? MajorVersion(string node)
    {
        if (Versions.TryGetValue(node, out var known)) return known;
        var major = Probe(node);
        if (major is not null) Versions[node] = major;
        return major;
    }

    private static int? Probe(string node)
    {
        using var cts = new CancellationTokenSource(Wait);
        try
        {
            var r = Run(node, ["--version"], AppContext.BaseDirectory, "", 4096, cts.Token);
            var m = Regex.Match(r.Stdout, @"^v?(\d+)\.");
            return r.ExitCode == 0 && m.Success ? int.Parse(m.Groups[1].Value) : null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>Throws <see cref="OperationCanceledException"/> after the token is cancelled; the process tree is killed first. After <paramref name="timeoutMs"/> the tree is killed and the result is flagged TimedOut.</summary>
    public static NodeResult Run(string node, IReadOnlyList<string> args, string workDir, string stdin, long maxOutputBytes, CancellationToken ct, int timeoutMs = Timeout.Infinite)
    {
        ct.ThrowIfCancellationRequested();
        Process process;
        try { process = Process.Start(StartInfo(node, args, workDir)) ?? throw new InvalidOperationException(node); }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return new NodeResult(-1, "", e.Message, false);
        }

        using (process)
        {
            var killed = false;
            var timedOut = false;
            try
            {
                var stderr = new TailReader(process.StandardError, StderrTailChars);
                var stderrTask = Task.Run(stderr.Run, CancellationToken.None);
                var stdoutTask = Task.Run(() => ReadCapped(process.StandardOutput.BaseStream, maxOutputBytes), CancellationToken.None);
                _ = Task.Run(() => WriteRequest(process, stdin), CancellationToken.None);
                var exitTask = process.WaitForExitAsync(CancellationToken.None);

                // Host-side hard deadline: Node has its own, but a hung or wrapped process must never hang the scan.
                if (Task.WaitAny([stdoutTask, exitTask], timeoutMs, ct) < 0) { Kill(process); killed = timedOut = true; }
                // A grandchild can keep the pipe open after the exit; do not wait for it for ever.
                if (!stdoutTask.Wait(Wait, ct)) { Kill(process); killed = true; stdoutTask.Wait(Short, CancellationToken.None); }
                var (bytes, overflow) = stdoutTask.IsCompletedSuccessfully ? stdoutTask.Result : ([], false);
                if (overflow) { Kill(process); killed = true; }
                else if (!exitTask.Wait(Wait, ct)) { Kill(process); killed = true; }
                stderrTask.Wait(Short, CancellationToken.None);
                return new NodeResult(killed ? -1 : process.ExitCode, Utf8.GetString(bytes), stderr.Text, overflow, timedOut);
            }
            finally
            {
                Kill(process);
            }
        }
    }

    private static ProcessStartInfo StartInfo(string node, IReadOnlyList<string> args, string workDir)
    {
        var psi = new ProcessStartInfo(Path.GetFullPath(node))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Utf8,
            StandardErrorEncoding = Utf8,
            WorkingDirectory = workDir,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment.Remove("NODE_OPTIONS");
        psi.Environment["NO_COLOR"] = "1";
        return psi;
    }

    private static (byte[] Bytes, bool Overflow) ReadCapped(Stream stream, long cap)
    {
        var buffer = new byte[64 * 1024];
        using var all = new MemoryStream();
        try
        {
            int n;
            while ((n = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                if (all.Length + n > cap) return ([], true);
                all.Write(buffer, 0, n);
            }
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            // Pipe closed by a kill: the caller sees the exit code.
        }
        return (all.ToArray(), false);
    }

    private static void WriteRequest(Process process, string text)
    {
        try
        {
            using var stdin = process.StandardInput;
            var bytes = Utf8.GetBytes(text);
            stdin.BaseStream.Write(bytes, 0, bytes.Length);
            stdin.BaseStream.Flush();
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process ended or ignored the request; the exit code or the answer reports that.
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(Wait);
        }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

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
                    lock (_tail)
                    {
                        _tail.Append(buffer, 0, n);
                        if (_tail.Length > cap) _tail.Remove(0, _tail.Length - cap);
                    }
            }
            catch (Exception e) when (e is IOException or ObjectDisposedException)
            {
                // Pipe closed by a kill.
            }
        }
    }
}
