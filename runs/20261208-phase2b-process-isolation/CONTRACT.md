# Contract: process isolation

## API (project `src/CodeAtlas.Isolation`, namespace `CodeAtlas.Isolation`, references Core only; tests in `tests/CodeAtlas.Isolation.Tests`; add both to `CodeAtlas.slnx`; Cli references Isolation)

```csharp
public sealed record IsolationOptions(TimeSpan Deadline, long MaxOutputBytes = 512L*1024*1024, long MaxWorkerMemoryBytes = 4L*1024*1024*1024, int StderrTailBytes = 4096);

public static class WorkerProtocol            // pure, unit-testable
{
    string WriteOrder(WorkOrder order);                      // one JSON document
    WorkOrder ReadOrder(Stream json);                        // throws WorkerProtocolException
    // stdout: canonical JSONL lines of nodes, edges, diagnostics (use Canonical.Line), then one last line {"done":true,"nodes":N,"edges":E,"diagnostics":D}
    void WriteFragment(GraphFragment f, TextWriter w);
    GraphFragment ReadFragment(TextReader r, long maxBytes); // throws WorkerProtocolException when truncated, no done line, counts differ, bad JSON, over maxBytes
}

public sealed class WorkerProtocolException : Exception;

public sealed class ProcessAnalyzer : IAnalyzer   // decorates a real analyzer's Id, Version, CanAnalyze (CanAnalyze runs in the host: it is cheap and does not parse)
{
    public ProcessAnalyzer(IAnalyzer inner, WorkerLauncher launcher, IsolationOptions options);
    // Analyze: start worker, write order to stdin, read fragment from stdout with a hard deadline,
    // kill the whole process tree on deadline, cancel, oversize output or memory over cap.
    // On failure return GraphFragment([], [], [one Diagnostic]) with Code isolation.worker-timeout | isolation.worker-crashed | isolation.worker-protocol | isolation.worker-memory,
    // Extractor "isolation", Message from IsolationTexts (includes analyzer id, exit code or signal, capped stderr tail), Span null.
    // On cancel: kill tree, throw OperationCanceledException.
}

public sealed record WorkerLauncher(string FileName, IReadOnlyList<string> LeadingArguments)  // e.g. ("/path/CodeAtlas.Cli", []) or ("dotnet", ["CodeAtlas.Cli.dll"]); worker args appended: "__worker", analyzerId
{
    public static WorkerLauncher ForCurrentProcess();        // Environment.ProcessPath; if the file name is `dotnet`/`dotnet.exe`, add Environment.GetCommandLineArgs()[0] (the entry dll)
}

public static class WorkerHost                // runs inside the child
{
    int Run(string analyzerId, IReadOnlyList<IAnalyzer> known, Stream stdin, Stream stdout, TextWriter stderr, CancellationToken ct);
    // exit 0 and a complete answer; 3 unknown analyzer id; 4 bad order; analyzer exception is NOT caught into a fake result: let it crash the process (exit code from the runtime), the host reports worker-crashed.
}
```

## CLI (Cli project)
- Hidden first argument `__worker <analyzerId>` calls `WorkerHost.Run` with `ScanPipeline.Default.Analyzers`; stdout is the raw stream (no BOM, `\n`). It is not in the usage text.
- `scan <repo> --out <dir> [--in-process] [--deadline <seconds>]`. Default isolated. Deadline default 300, must be an integer 1..86400, else usage error 2. Deadline = total for each worker run (per analyzer), not for the scan.
- Isolated runs wrap each analyzer in `ProcessAnalyzer` only when the scan uses the default pipeline. The internal `ScanPipeline` test seam keeps analyzers in process unless a test passes `ProcessAnalyzer` itself.
- Worker diagnostics merge like any analyzer diagnostic. The scan summary and exit code are unchanged (exit 0 when a snapshot is written).
- All user-visible strings in `IsolationTexts` and `CliTexts`.

## Rules
- The worker stdout is binary-safe UTF-8 without BOM. The host reads stdout and stderr concurrently (no pipe deadlock). Stdin is closed after the order is written.
- Kill = whole process tree (`Process.Kill(entireProcessTree: true)`), then wait up to 5 s.
- Memory watch: poll worker RSS every 250 ms; above `MaxWorkerMemoryBytes` kill and report `isolation.worker-memory`.
- Environment for the worker: the host's environment plus `DOTNET_gcServer=0`; the working directory is the repo root.
- No new NuGet packages. No analyzer version change.
- Determinism: the isolated fragment is byte-equal to the in-process fragment (same canonical rendering).

## Tests (red first, real failing assertions)
- Protocol round trip; truncated, no done line, count mismatch, oversize, bad JSON each throw.
- `ProcessAnalyzer` with a test worker executable (a small test-only console project `tests/CodeAtlas.Isolation.TestWorker` that behaves by argument: ok, hang, crash-exit-7, stack-overflow, garbage, flood, memory-hog, ignore-cancel): timeout kills the tree and returns `isolation.worker-timeout` within deadline + 5 s; crash, protocol, memory each; cancel kills and throws; no process left alive (check by pid).
- CLI: end-to-end `scan` on both fixtures isolated equals the anchors; `--in-process` equals the anchors; the hang repro (400 KB file generated in the test temp dir) ends with `isolation.worker-timeout` and exit 0 using `--deadline 5`; invalid `--deadline` exit 2.
