namespace CodeAtlas.History;

public sealed record HistoryAuthor(string Author, int Commits);

public sealed record HistoryFile(
    string Path,
    int Commits,
    int AddedLines,
    int DeletedLines,
    long? FirstChange,
    long? LastChange,
    IReadOnlyList<HistoryAuthor> Authors);

public sealed record HistorySnapshot(
    string Schema,
    string Digest,
    string ConfigHash,
    int Commits,
    bool Truncated,
    IReadOnlyList<HistoryFile> Files)
{
    public string ToJson() => HistoryJson.Render(this);
}

public sealed record HistoryDiagnostic(string Code, string Message);

public sealed record HistoryReadResult(HistorySnapshot? Snapshot, IReadOnlyList<HistoryDiagnostic> Diagnostics);
