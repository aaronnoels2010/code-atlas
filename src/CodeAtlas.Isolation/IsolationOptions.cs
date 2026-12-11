namespace CodeAtlas.Isolation;

public sealed record IsolationOptions(TimeSpan Deadline, long MaxOutputBytes = 512L * 1024 * 1024,
    long MaxWorkerMemoryBytes = 4L * 1024 * 1024 * 1024, int StderrTailBytes = 4096);
