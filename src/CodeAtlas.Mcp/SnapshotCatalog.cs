using CodeAtlas.Core;

namespace CodeAtlas.Mcp;

internal sealed record LoadedSnapshot(string Name, IGraphQuery Query, Graph Graph, SnapshotManifest Manifest);

/// <summary>
/// The snapshots one server serves: a single snapshot directory, or a root directory whose subdirectories are snapshots.
/// The directory is listed on every call, and a snapshot is read on first use and again after a rescan, so the server needs no restart.
/// </summary>
internal sealed class SnapshotCatalog(string directory)
{
    private readonly Dictionary<string, (DateTime Manifest, DateTime Graph, LoadedSnapshot Snapshot)> cache = new(StringComparer.Ordinal);

    /// <summary>Snapshot name to directory, ordered by name. In single mode the name is the folder name.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Entries()
    {
        if (SnapshotReader.IsSnapshotDirectory(directory))
        {
            var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)));
            return [KeyValuePair.Create(string.IsNullOrEmpty(name) ? "snapshot" : name, directory)];
        }

        if (!Directory.Exists(directory)) return [];
        try
        {
            return Directory.EnumerateDirectories(directory)
                .Where(SnapshotReader.IsSnapshotDirectory)
                .Select(d => KeyValuePair.Create(Path.GetFileName(d), d))
                .OrderBy(e => e.Key, StringComparer.Ordinal)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Finds a snapshot by name: an exact match first, then a case-insensitive match that must be unique.</summary>
    public bool Has(string name) => Match(Entries(), name) is not null;

    /// <param name="name">A snapshot name, or null when the caller gave none. Null is allowed only when one snapshot exists.</param>
    public (LoadedSnapshot? Snapshot, string? Error) Get(string? name)
    {
        var entries = Entries();
        if (entries.Count == 0) return (null, McpTexts.SnapshotUnavailable(McpTexts.NoSnapshotFound(directory)));

        KeyValuePair<string, string> entry;
        if (name is null)
        {
            if (entries.Count > 1) return (null, McpTexts.SnapshotRequired(entries.Select(e => e.Key)));
            entry = entries[0];
        }
        else if (Match(entries, name) is { } match) entry = match;
        else return (null, McpTexts.UnknownSnapshot(name, entries.Select(e => e.Key)));

        return Load(entry);
    }

    private static KeyValuePair<string, string>? Match(IReadOnlyList<KeyValuePair<string, string>> entries, string name)
    {
        foreach (var e in entries) if (e.Key == name) return e;
        var folded = entries.Where(e => string.Equals(e.Key, name, StringComparison.OrdinalIgnoreCase)).ToList();
        return folded.Count == 1 ? folded[0] : null;
    }

    private (LoadedSnapshot? Snapshot, string? Error) Load(KeyValuePair<string, string> entry)
    {
        try
        {
            var manifestStamp = File.GetLastWriteTimeUtc(SnapshotReader.ManifestPath(entry.Value));
            var graphStamp = File.GetLastWriteTimeUtc(SnapshotReader.GraphPath(entry.Value));
            if (cache.TryGetValue(entry.Key, out var hit) && hit.Manifest == manifestStamp && hit.Graph == graphStamp)
                return (hit.Snapshot, null);

            cache.Remove(entry.Key);
            var (graph, manifest) = SnapshotReader.Read(entry.Value);
            var loaded = new LoadedSnapshot(entry.Key, new InMemoryGraphQuery(graph), graph, manifest);
            cache[entry.Key] = (manifestStamp, graphStamp, loaded);
            return (loaded, null);
        }
        catch (Exception e)
        {
            return (null, McpTexts.SnapshotUnavailable(e.Message));
        }
    }
}
