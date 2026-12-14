using CodeAtlas.Core;

namespace CodeAtlas.Scanner;

public enum RootLocation { Local, NetworkShare, NetworkDrive }

public sealed record RootReport(string Name, string Path, RootLocation Location, int Files, long Bytes);

public sealed record ExtensionReport(string Extension, string Language, int Files, long Bytes);

/// <summary>
/// What a scan will read, before any analyzer runs. The memory and output sizes are rough estimates from the size of the files that an analyzer reads,
/// not measurements (output: within about 2x on the fixtures). Analyzers run one at a time, so only one worker counts for memory.
/// <see cref="WorkerCount"/> is the number of analyzer workers the caller will start.
/// </summary>
public sealed record PreScanReport(IReadOnlyList<RootReport> Roots, int FileCount, long TotalBytes, IReadOnlyList<ExtensionReport> Extensions,
    int AnalyzedFileCount, long AnalyzedBytes, int WorkerCount, long EstimatedMemoryBytes, long ExpectedOutputBytes, int IgnoredLinkCount)
{
    internal const long BaseMemoryBytes = 96L * 1024 * 1024;
    internal const long MemoryBytesPerFile = 2 * 1024;
    internal const long MemoryBytesPerWorker = 48L * 1024 * 1024;
    internal const long MemoryBytesPerSourceByte = 6;
    internal const long OutputBaseBytes = 6000;
    internal const long OutputBytesPerAnalyzedFile = 1000;
    internal const long OutputBytesPerSourceByte = 3;

    /// <param name="repoRoot">The main root directory.</param>
    /// <param name="scan">A scan of the roots. It does not need file hashes.</param>
    /// <param name="workerCount">The number of analyzer workers the caller will start.</param>
    public static PreScanReport Create(string repoRoot, ScanResult scan, int workerCount)
    {
        var mainRoot = System.IO.Path.GetFullPath(repoRoot);
        var rootReports = new List<RootReport> { Report("", mainRoot, scan.Files.Where(f => !InExtraRoot(scan, f.Path))) };
        foreach (var (name, path) in scan.Roots.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            rootReports.Add(Report(name, path, scan.Files.Where(f => f.Path.StartsWith(name + "/", StringComparison.Ordinal))));

        var analyzed = scan.Files.Where(f => f.Language != Languages.Unknown).ToList();
        var extensions = analyzed
            .GroupBy(f => (Ext: System.IO.Path.GetExtension(f.Path).ToLowerInvariant(), f.Language))
            .Select(g => new ExtensionReport(g.Key.Ext, g.Key.Language, g.Count(), g.Sum(f => f.Size)))
            .OrderByDescending(e => e.Files).ThenBy(e => e.Extension, StringComparer.Ordinal).ToList();
        var analyzedBytes = analyzed.Sum(f => f.Size);
        var memory = BaseMemoryBytes + scan.Files.Count * MemoryBytesPerFile + Math.Min(workerCount, 1) * MemoryBytesPerWorker + analyzedBytes * MemoryBytesPerSourceByte;
        var output = OutputBaseBytes + analyzed.Count * OutputBytesPerAnalyzedFile + analyzedBytes * OutputBytesPerSourceByte;
        return new PreScanReport(rootReports, scan.Files.Count, scan.Files.Sum(f => f.Size), extensions, analyzed.Count, analyzedBytes,
            workerCount, memory, output, scan.IgnoredLinks.Count);
    }

    private static bool InExtraRoot(ScanResult scan, string path)
    {
        var slash = path.IndexOf('/');
        return slash > 0 && scan.Roots.ContainsKey(path[..slash]);
    }

    private static RootReport Report(string name, string path, IEnumerable<ScannedFile> files)
    {
        var list = files.ToList();
        return new RootReport(name, path, Locate(path), list.Count, list.Sum(f => f.Size));
    }

    /// <summary>
    /// Windows: a UNC path is a network share, and a drive letter that maps to a network drive is a network drive.
    /// Other systems: only a <c>//server/share</c> path is told apart, because a mounted share looks like a local folder.
    /// </summary>
    internal static RootLocation Locate(string fullPath)
    {
        if (fullPath.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) return RootLocation.NetworkShare;
        if (fullPath.StartsWith(@"\\?\", StringComparison.Ordinal) || fullPath.StartsWith(@"\\.\", StringComparison.Ordinal)) return RootLocation.Local;
        if (fullPath.StartsWith(@"\\", StringComparison.Ordinal) || (!OperatingSystem.IsWindows() && fullPath.StartsWith("//", StringComparison.Ordinal)))
            return RootLocation.NetworkShare;
        if (OperatingSystem.IsWindows() && fullPath.Length >= 2 && char.IsAsciiLetter(fullPath[0]) && fullPath[1] == ':')
        {
            try
            {
                if (new DriveInfo(fullPath[..1]).DriveType == DriveType.Network) return RootLocation.NetworkDrive;
            }
            catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException)
            {
                return RootLocation.Local;
            }
        }
        return RootLocation.Local;
    }
}
