using System.Globalization;

namespace CodeAtlas.Isolation;

/// <summary>User-visible strings of the isolation library.</summary>
public static class IsolationTexts
{
    public const string DiagTimeout = "isolation.worker-timeout";
    public const string DiagCrashed = "isolation.worker-crashed";
    public const string DiagProtocol = "isolation.worker-protocol";
    public const string DiagMemory = "isolation.worker-memory";
    public const string Extractor = "isolation";

    private static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    public static string WorkerTimeout(string analyzerId, TimeSpan deadline) =>
        F($"Analyzer '{analyzerId}' did not finish within {deadline.TotalSeconds:0.###} s. The worker process tree was killed and its output is missing from this scan.");

    public static string WorkerCrashed(string analyzerId, int exitCode, string stderrTail) =>
        F($"Analyzer '{analyzerId}' worker ended with exit code {exitCode}{SignalHint(exitCode)}. Its output is missing from this scan.{Tail(stderrTail)}");

    public static string WorkerStartFailed(string analyzerId, string reason) =>
        F($"Analyzer '{analyzerId}' worker could not start: {reason}. Its output is missing from this scan.");

    public static string WorkerProtocol(string analyzerId, string detail, string stderrTail) =>
        F($"Analyzer '{analyzerId}' worker gave an invalid answer: {detail} Its output is missing from this scan.{Tail(stderrTail)}");

    public static string WorkerMemory(string analyzerId, long limitBytes, long observedBytes) =>
        F($"Analyzer '{analyzerId}' worker used {observedBytes / (1024 * 1024)} MiB, above the cap of {limitBytes / (1024 * 1024)} MiB. The worker process tree was killed and its output is missing from this scan.");

    public static string UnknownAnalyzerLine(string analyzerId) => F($"Unknown analyzer id '{analyzerId}'.");
    public static string BadOrderLine(string detail) => F($"Invalid work order: {detail}");

    public const string NoProcessStarted = "The operating system returned no process for the worker.";
    public const string NoProcessPath = "The path of the current process is not known, so no worker can be started.";

    // Protocol errors
    public const string OrderEmpty = "The work order is empty or null.";
    public static string OrderInvalid(string detail) => F($"The work order is not valid JSON of the expected shape: {detail}");
    public const string AnswerNotObject = "A line of the answer is not a JSON object.";
    public const string AnswerBadDone = "The done line is not valid.";
    public const string AnswerBadType = "A line of the answer has an unknown type.";
    public const string AnswerEmpty = "The worker wrote no answer.";
    public static string AnswerTooLarge(long maxBytes) => F($"The answer is larger than {maxBytes} bytes.");
    public const string AnswerTruncated = "The answer ends inside a line.";
    public const string AnswerNoDone = "The answer has no final done line.";
    public const string AnswerAfterDone = "The answer has data after the done line.";
    public static string AnswerBadLine(string detail) => F($"A line of the answer is not valid: {detail}");
    public static string AnswerCountMismatch(int nodes, int edges, int diagnostics, long dn, long de, long dd) =>
        F($"The done line says {dn} nodes, {de} edges, {dd} diagnostics, but the answer has {nodes}, {edges}, {diagnostics}.");

    private static string SignalHint(int exitCode) =>
        exitCode is > 128 and < 160 && !OperatingSystem.IsWindows() ? F($" (signal {exitCode - 128})") : "";

    private static string Tail(string stderrTail) =>
        string.IsNullOrWhiteSpace(stderrTail) ? "" : F($" Stderr tail: {stderrTail.Trim()}");
}
