using System.Runtime.ExceptionServices;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// The one door every C# source text passes before and during its parse, for both analyzers: the pre-parse checks of
/// <see cref="RoslynGuard"/>, the parse itself under a time budget, and the checks of the parsed tree. One instance serves one
/// Analyze call on one thread.
/// <para>
/// The parse runs on a worker thread with a large stack. Roslyn's own cancellation does not stop every input (nested #if
/// directives ignore it), so the caller waits for the budget and then abandons the worker: it is a background thread that
/// ends when the parse ends. The token is cancelled first, so cooperative parses unwind and the worker is reused. Abandoned
/// workers are counted; past <see cref="GuardLimits.MaxAbandonedParses"/> no new parse starts and files are skipped.
/// </para>
/// </summary>
internal sealed class ParseGate(GuardLimits limits, Action<string, string>? probe) : IDisposable
{
    /// <summary>How long a worker gets to unwind by itself after its token is cancelled, before it counts as abandoned.</summary>
    private static readonly TimeSpan CancelGrace = TimeSpan.FromMilliseconds(250);

    private Worker? _worker;

    /// <summary>Workers left running past their budget.</summary>
    public int Abandoned { get; private set; }

    /// <summary>
    /// Parses <paramref name="text"/> and returns the tree, or reports one diagnostic through <paramref name="report"/> (code, message)
    /// and returns null. Throws <see cref="OperationCanceledException"/> only when <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public SyntaxTree? Parse(string path, string text, CSharpParseOptions options, Action<string, string> report, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var verdict = RoslynGuard.Check(text, limits);
        if (verdict != RoslynGuard.Verdict.Ok)
        {
            report(RoslynGuard.Code(verdict), RoslynGuard.Message(verdict, path));
            return null;
        }
        if (Abandoned >= limits.MaxAbandonedParses)
        {
            report(Resources.ParseSkippedCode, string.Format(Resources.ParseSkippedMessage, path, limits.MaxAbandonedParses));
            return null;
        }

        var job = RunBudgeted(path, text, options, cancellationToken);
        if (job is null)
        {
            report(Resources.ParseTimeoutCode, string.Format(Resources.ParseTimeoutMessage, path, Seconds(limits.ParseBudget)));
            return null;
        }
        if (job.Error is InsufficientExecutionStackException)
        {
            report(Resources.StackDepthCode, string.Format(Resources.StackDepthFileMessage, path));
            return null;
        }
        if (job.Error is OperationCanceledException) cancellationToken.ThrowIfCancellationRequested();
        if (job.Error is not null) ExceptionDispatchInfo.Capture(job.Error).Throw();

        var tree = job.Tree!;
        var syntax = RoslynGuard.CheckSyntax(tree.GetRoot(cancellationToken), cancellationToken);
        if (syntax != RoslynGuard.Verdict.Ok)
        {
            report(RoslynGuard.Code(syntax), RoslynGuard.Message(syntax, path));
            return null;
        }
        return tree;
    }

    /// <summary>Runs the parse on the worker. Returns the finished job, or null when the budget ran out.</summary>
    private Job? RunBudgeted(string path, string text, CSharpParseOptions options, CancellationToken cancellationToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var job = new Job(token =>
        {
            probe?.Invoke("parse", path);
            return CSharpSyntaxTree.ParseText(text, options, path, null, token);
        }, linked.Token);
        var worker = _worker ??= new Worker();
        worker.Submit(job);

        bool finished;
        try { finished = job.Done.Wait(limits.ParseBudget, cancellationToken); }
        catch (OperationCanceledException)
        {
            linked.Cancel();
            Abandon();
            throw;
        }
        if (finished)
        {
            linked.Dispose();
            return job;
        }
        linked.Cancel();
        if (job.Done.Wait(CancelGrace)) linked.Dispose(); // it noticed the token: the worker is free again
        else Abandon();
        return null;
    }

    private void Abandon()
    {
        _worker?.Abandon();
        _worker = null;
        Abandoned++;
    }

    private static string Seconds(TimeSpan span) => span.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Stops the idle worker. Abandoned workers are not touched; they end with their parse.</summary>
    public void Dispose() => _worker?.Dispose();

    private sealed class Job(Func<CancellationToken, SyntaxTree> work, CancellationToken token)
    {
        public ManualResetEventSlim Done { get; } = new();
        public SyntaxTree? Tree { get; private set; }
        public Exception? Error { get; private set; }

        public void Run()
        {
            try { Tree = work(token); }
            catch (Exception ex) { Error = ex; }
            finally { Done.Set(); }
        }
    }

    /// <summary>One background thread with a large stack that runs one job at a time. After <see cref="Abandon"/> it ends when its current job ends.</summary>
    private sealed class Worker : IDisposable
    {
        private readonly SemaphoreSlim _signal = new(0);
        private Job? _job;
        private volatile bool _abandoned;
        private volatile bool _disposed;

        public Worker() => new Thread(Loop, RoslynGuard.StackBytes) { IsBackground = true, Name = "codeatlas-parse" }.Start();

        public void Submit(Job job)
        {
            _job = job;
            _signal.Release();
        }

        public void Abandon() => _abandoned = true;

        public void Dispose()
        {
            _disposed = true;
            _signal.Release();
        }

        private void Loop()
        {
            while (true)
            {
                _signal.Wait();
                if (_disposed) return;
                _job!.Run();
                if (_abandoned) return;
            }
        }
    }
}
