using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using CodeAtlas.Core;

namespace CodeAtlas.Scanner;

public sealed record ScanOptions(IReadOnlyList<string>? AdditionalIgnoredDirectories = null, RepoConfig? Config = null, bool ComputeHashes = true,
    int? MaxConcurrency = null);

public sealed record ScanResult(
    IReadOnlyList<ScannedFile> Files, IReadOnlyList<ProjectInfo> Projects, IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyDictionary<string, string>? DiskPaths = null)
{
    /// <summary>NFC repo-relative path to on-disk repo-relative path, only for entries where the two differ. For a file of an extra root the disk path is relative to that root.</summary>
    public IReadOnlyDictionary<string, string> DiskPaths { get; init; } = DiskPaths ?? new Dictionary<string, string>();

    /// <summary>Extra scan roots that were read: root name (the first path segment of its files) to the absolute directory.</summary>
    public IReadOnlyDictionary<string, string> Roots { get; init; } = new Dictionary<string, string>();

    /// <summary>Repo-relative paths of the directory links that were not followed.</summary>
    public IReadOnlyList<string> IgnoredLinks { get; init; } = [];
}

public static class RepositoryScanner
{
    internal const string Extractor = "scanner";
    private static readonly string[] DefaultIgnoredDirectories = ["bin", "obj", "node_modules", ".git", ".vs"];
    private static readonly StringComparison PathComparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public static ScanResult Scan(string repoRoot, ScanOptions? options = null, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(repoRoot);
        var config = options?.Config;
        var main = ScanTree(root, "", options, config, cancellationToken);
        var files = main.Files;
        var projects = main.Projects;
        var diagnostics = main.Diagnostics;
        var diskPaths = main.DiskPaths;
        var ignoredLinks = main.IgnoredLinks;
        var roots = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var extra in config?.Roots ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            var directory = Path.GetFullPath(extra.Path);
            if (files.Any(f => f.Path.StartsWith(extra.Name + "/", StringComparison.Ordinal) || f.Path == extra.Name))
            {
                Skip(diagnostics, ScannerTexts.CodeRootNameCollision, ScannerTexts.RootNameCollision, extra.Name);
                continue;
            }
            if (!Directory.Exists(directory))
            {
                Skip(diagnostics, ScannerTexts.CodeRootUnreadable, ScannerTexts.RootUnreadable, extra.Name);
                continue;
            }
            var tree = ScanTree(directory, extra.Name + "/", options, config, cancellationToken);
            roots[extra.Name] = directory;
            files.AddRange(tree.Files.Select(f => f with { Path = extra.Name + "/" + f.Path }));
            projects.AddRange(tree.Projects.Select(p => Prefixed(extra.Name, p)));
            diagnostics.AddRange(tree.Diagnostics.Select(d => d with { Span = d.Span is null ? null : d.Span with { FilePath = extra.Name + "/" + d.Span.FilePath } }));
            foreach (var (rel, disk) in tree.DiskPaths) diskPaths[extra.Name + "/" + rel] = disk;
            ignoredLinks.AddRange(tree.IgnoredLinks.Select(l => extra.Name + "/" + l));
        }

        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        projects.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        ignoredLinks.Sort(StringComparer.Ordinal);
        var distinct = diagnostics.DistinctBy(d => (d.Code, d.Span?.FilePath, d.Message)).ToList();
        distinct.Sort(CompareDiagnostics);
        return new ScanResult(files, projects, distinct, diskPaths) { Roots = roots, IgnoredLinks = ignoredLinks };
    }

    private static ProjectInfo Prefixed(string name, ProjectInfo p) =>
        p with
        {
            Path = name + "/" + p.Path,
            SourceFiles = p.SourceFiles.Select(s => name + "/" + s).ToList(),
            ProjectReferences = p.ProjectReferences.Select(s => name + "/" + s).ToList(),
        };

    private sealed record TreeScan(List<ScannedFile> Files, List<ProjectInfo> Projects, List<Diagnostic> Diagnostics, Dictionary<string, string> DiskPaths, List<string> IgnoredLinks);

    /// <summary>Scans one root directory. Paths are relative to it. <paramref name="linkPrefix"/> turns them into graph paths for the <c>followLinks</c> match only.</summary>
    private static TreeScan ScanTree(string root, string linkPrefix, ScanOptions? options, RepoConfig? config, CancellationToken cancellationToken)
    {
        var ignoredDirs = new HashSet<string>(DefaultIgnoredDirectories, StringComparer.Ordinal);
        foreach (var d in options?.AdditionalIgnoredDirectories ?? []) ignoredDirs.Add(d);
        var diagnostics = new List<Diagnostic>();
        var gitignore = GitIgnore.Load(root, diagnostics);
        if (config is not null) gitignore.AddRules(config.Ignore.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), RepoConfig.FileName);

        var files = new List<ScannedFile>();
        var diskPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        var walk = new WalkState(root, linkPrefix, ignoredDirs, gitignore, config?.Languages, new LinkPolicy(config?.FollowLinks ?? []),
            options?.ComputeHashes ?? true, files, diskPaths, diagnostics, [], cancellationToken);
        var realRoot = RealRoot(root);
        Walk(walk, "", "", realRoot, [realRoot]);
        HashPending(walk, ConcurrencyFor(root, options?.MaxConcurrency));
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

        var projects = new List<ProjectInfo>();
        foreach (var f in files.Where(f => f.Language == Languages.MsBuild && f.Path.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            projects.Add(ProjectParser.Parse(root, f.Path, files, diskPaths, diagnostics));
        }
        var differing = diskPaths.Where(kv => kv.Key != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        return new TreeScan(files, projects, diagnostics, differing, walk.IgnoredLinks);
    }

    private static int CompareDiagnostics(Diagnostic a, Diagnostic b)
    {
        var c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Code, b.Code);
        return c != 0 ? c : string.CompareOrdinal(a.Message, b.Message);
    }

    private sealed record LinkPolicy(IReadOnlyList<string> Configured)
    {
        private readonly bool _all = Configured.Contains("*");
        private readonly HashSet<string> _paths = Configured.ToHashSet(StringComparer.Ordinal);
        public bool Follows(string graphPath) => _all || _paths.Contains(graphPath);
    }

    private sealed record WalkState(string Root, string LinkPrefix, HashSet<string> IgnoredDirs, GitIgnore GitIgnore,
        IReadOnlyDictionary<string, string>? ExtraLanguages, LinkPolicy Links, bool Hash, List<ScannedFile> Files,
        Dictionary<string, string> DiskPaths, List<Diagnostic> Diagnostics, List<string> IgnoredLinks, CancellationToken Ct)
    {
        public List<PendingFile> Pending { get; } = [];
    }

    /// <summary>The root as the file system names it, so a link back to it is found even when the root path itself goes through a link.</summary>
    private static string RealRoot(string root)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator((new DirectoryInfo(root).ResolveLinkTarget(returnFinalTarget: true) ?? new DirectoryInfo(root)).FullName);
        }
        catch (IOException)
        {
            return Path.TrimEndingDirectorySeparator(root);
        }
    }

    /// <summary>A directory loops when its target is one of the directories being walked, or contains one of them.</summary>
    private static bool Loops(string target, List<string> walking) =>
        walking.Any(w => string.Equals(w, target, PathComparison)
            || w.StartsWith(target + Path.DirectorySeparatorChar, PathComparison));

    /// <summary>Walks one directory. <paramref name="relDir"/> is the NFC repo-relative path, <paramref name="diskRelDir"/> the name as stored on disk, <paramref name="realDir"/> the directory after links, <paramref name="walking"/> the real directories from the root to here.</summary>
    private static void Walk(WalkState s, string relDir, string diskRelDir, string realDir, List<string> walking)
    {
        var dir = diskRelDir.Length == 0 ? s.Root : Path.Combine(s.Root, diskRelDir);
        var entries = new List<FileSystemInfo>();
        try
        {
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()) entries.Add(e);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or PathTooLongException)
        {
            Skip(s.Diagnostics, ScannerTexts.CodeDirectoryUnreadable, ScannerTexts.DirectoryUnreadable, relDir.Length == 0 ? "." : relDir);
            return;
        }
        var byName = entries.GroupBy(e => e.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var kept in DeduplicateNames(byName.Keys, relDir, s.Diagnostics))
        {
            var entry = byName[kept];
            s.Ct.ThrowIfCancellationRequested();
            var isDir = entry is DirectoryInfo;
            var name = entry.Name.Normalize(NormalizationForm.FormC);
            var rel = relDir.Length == 0 ? name : relDir + "/" + name;
            var diskRel = diskRelDir.Length == 0 ? entry.Name : diskRelDir + "/" + entry.Name;
            if (isDir && s.IgnoredDirs.Contains(name)) continue;
            if (s.GitIgnore.IsIgnored(rel, name, isDir)) continue;
            if (!SchemaValidator.IsValidRepoPath(s.LinkPrefix + rel))
            {
                s.Diagnostics.Add(new Diagnostic(ScannerTexts.CodeInvalidPath, ScannerTexts.InvalidPath(rel), null, Extractor));
                continue;
            }
            // The attribute comes from the directory listing. LinkTarget opens the entry, which is one extra round trip per entry on a network share.
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                if (isDir && entry.LinkTarget is not null) FollowOrReport(s, entry, rel, diskRel, walking);
                else Skip(s.Diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, rel);
                continue;
            }
            if (isDir)
            {
                var real = Path.Combine(realDir, entry.Name);
                walking.Add(real);
                Walk(s, rel, diskRel, real, walking);
                walking.RemoveAt(walking.Count - 1);
                continue;
            }
            if (!s.Hash)
            {
                try
                {
                    s.Files.Add(new ScannedFile(rel, Languages.ForPath(rel, s.ExtraLanguages), "", ((FileInfo)entry).Length));
                    s.DiskPaths[rel] = diskRel;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Skip(s.Diagnostics, ScannerTexts.CodeFileUnreadable, ScannerTexts.FileUnreadable, rel);
                }
                continue;
            }
            s.Pending.Add(new PendingFile(rel, diskRel, entry.FullName));
        }
    }

    private sealed record PendingFile(string Rel, string DiskRel, string FullPath);

    /// <summary>Few threads for a local disk (hashing is CPU work), more for a network share (each read waits for the network), always bounded.</summary>
    internal static int ConcurrencyFor(string root, int? configured)
    {
        if (configured is { } n) return Math.Clamp(n, 1, MaxConcurrencyLimit);
        return PreScanReport.Locate(root) == RootLocation.Local ? Math.Clamp(Environment.ProcessorCount, 1, 8) : NetworkConcurrency;
    }

    /// <summary>The highest value of <see cref="ScanOptions.MaxConcurrency"/>.</summary>
    public const int MaxConcurrencyLimit = 64;
    private const int NetworkConcurrency = 8;

    /// <summary>
    /// Hashes the collected files with at most <paramref name="concurrency"/> reads at a time. The results are added in walk order,
    /// so the output does not depend on which read finishes first.
    /// </summary>
    private static void HashPending(WalkState s, int concurrency)
    {
        var pending = s.Pending;
        if (pending.Count == 0) return;
        var results = new (string Hash, long Size)?[pending.Count];
        var failed = new bool[pending.Count];
        Parallel.For(0, pending.Count, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = s.Ct }, i =>
        {
            try
            {
                results[i] = RegularFile.TryHash(pending[i].FullPath);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                failed[i] = true;
            }
        });
        for (var i = 0; i < pending.Count; i++)
        {
            var p = pending[i];
            if (failed[i]) Skip(s.Diagnostics, ScannerTexts.CodeFileUnreadable, ScannerTexts.FileUnreadable, p.Rel);
            else if (results[i] is not { } read) Skip(s.Diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, p.Rel);
            else
            {
                s.Files.Add(new ScannedFile(p.Rel, Languages.ForPath(p.Rel, s.ExtraLanguages), read.Hash, read.Size));
                s.DiskPaths[p.Rel] = p.DiskRel;
            }
        }
        pending.Clear();
    }

    /// <summary>A directory link is walked when <c>followLinks</c> lists it, as if its target were a folder at the same path. Otherwise it is reported as ignored.</summary>
    private static void FollowOrReport(WalkState s, FileSystemInfo link, string rel, string diskRel, List<string> walking)
    {
        if (!s.Links.Follows(s.LinkPrefix + rel))
        {
            s.IgnoredLinks.Add(rel);
            Skip(s.Diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.DirectoryLinkIgnored, rel);
            return;
        }
        string target;
        try
        {
            var resolved = link.ResolveLinkTarget(returnFinalTarget: true);
            if (resolved is null || !Directory.Exists(resolved.FullName)) throw new DirectoryNotFoundException();
            target = Path.TrimEndingDirectorySeparator(resolved.FullName);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Skip(s.Diagnostics, ScannerTexts.CodeLinkTargetUnreadable, ScannerTexts.LinkTargetUnreadable, rel);
            return;
        }
        if (Loops(target, walking))
        {
            Skip(s.Diagnostics, ScannerTexts.CodeLinkLoop, ScannerTexts.LinkLoop, rel);
            return;
        }
        walking.Add(target);
        Walk(s, rel, diskRel, target, walking);
        walking.RemoveAt(walking.Count - 1);
    }

    /// <summary>Keeps the first on-disk name (ordinal) for each NFC name. Later names with the same NFC form get SCAN006. Result is in ordinal order.</summary>
    internal static IReadOnlyList<string> DeduplicateNames(IEnumerable<string> diskNames, string relDir, List<Diagnostic> diagnostics)
    {
        var sorted = diskNames.ToList();
        sorted.Sort(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<string>(sorted.Count);
        foreach (var disk in sorted)
        {
            var nfc = disk.Normalize(NormalizationForm.FormC);
            if (seen.Add(nfc)) kept.Add(disk);
            else Skip(diagnostics, ScannerTexts.CodeDuplicateNfcName, ScannerTexts.DuplicateNfcName, relDir.Length == 0 ? nfc : relDir + "/" + nfc);
        }
        return kept;
    }

    internal static void Skip(List<Diagnostic> diagnostics, string code, string message, string relPath) =>
        diagnostics.Add(new Diagnostic(code, message, new SourceSpan(relPath, 1, 1, 1, 1), Extractor));
}

/// <summary>Reads a regular file only. A FIFO, socket or device is never read and never blocks the scan.</summary>
internal static class RegularFile
{
    internal static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    [DllImport("libc", EntryPoint = "open", SetLastError = true)]
    private static extern int Open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    /// <summary>O_RDONLY | O_NONBLOCK | O_NOFOLLOW for the known OS and CPU pairs (unverified hint), else null.</summary>
    internal static int? KnownOpenFlags()
    {
        if (OperatingSystem.IsMacOS()) return 0x4 | 0x100;
        if (!OperatingSystem.IsLinux()) return null;
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X86 or Architecture.X64 => 0x800 | 0x20000,
            Architecture.Arm or Architecture.Arm64 => 0x800 | 0x8000,
            _ => null,
        };
    }

    /// <summary>Opens a regular file for reading, or returns null for a non-regular file. Throws <see cref="IOException"/> on failure or timeout.</summary>
    public static FileStream? TryOpen(string fullPath, Func<string, int, int>? open = null, TimeSpan? timeout = null)
    {
        if (OperatingSystem.IsWindows()) return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.SequentialScan);
        if (KnownOpenFlags() is { } flags)
        {
            try
            {
                var fd = (open ?? Open)(fullPath, flags);
                if (fd >= 0)
                {
                    var handle = new SafeFileHandle(fd, ownsHandle: true);
                    var stream = new FileStream(handle, FileAccess.Read, 4096, false);
                    if (stream.CanSeek) return stream;
                    stream.Dispose();
                    return null;
                }
            }
            catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                                          or MarshalDirectiveException or NotSupportedException)
            {
                // fall through to the portable path
            }
        }
        return OpenOnWorker(fullPath, timeout ?? DefaultTimeout);
    }

    /// <summary>Portable path. A FIFO without a writer blocks the open, so the open runs on a worker with a timeout.</summary>
    private static FileStream? OpenOnWorker(string fullPath, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<FileStream?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try
            {
                var stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (stream.CanSeek) { tcs.SetResult(stream); return; }
                stream.Dispose();
                tcs.SetResult(null);
            }
            catch (Exception e) { tcs.SetException(e); }
        }) { IsBackground = true };
        worker.Start();
        if (!tcs.Task.Wait(timeout)) throw new IOException("open timed out");
        try { return tcs.Task.GetAwaiter().GetResult(); }
        catch (Exception e) when (e is not IOException and not UnauthorizedAccessException) { throw new IOException("open failed", e); }
    }

    /// <summary>Block size for hashing. One large read costs one network round trip instead of many small ones.</summary>
    internal const int HashBufferBytes = 128 * 1024;

    internal static (string Hash, long Size)? TryHash(string fullPath, Func<string, int, int>? open = null, TimeSpan? timeout = null)
    {
        using var stream = TryOpen(fullPath, open, timeout);
        if (stream is null) return null;
        var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(HashBufferBytes);
        try
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            int read;
            while ((read = stream.Read(buffer, 0, HashBufferBytes)) > 0) hash.AppendData(buffer, 0, read);
            return (Convert.ToHexStringLower(hash.GetHashAndReset()), stream.Length);
        }
        finally
        {
            System.Buffers.ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}

internal static class Languages
{
    public const string MsBuild = "msbuild";
    public const string Unknown = "unknown";

    /// <summary>Built-in map first. Only an <c>unknown</c> result looks at <paramref name="extra"/> (the repository config).</summary>
    public static string ForPath(string path, IReadOnlyDictionary<string, string>? extra = null)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        var builtIn = BuiltIn(ext);
        return builtIn == Unknown && extra is not null && extra.TryGetValue(ext, out var name) ? name : builtIn;
    }

    private static string BuiltIn(string ext) => ext switch
    {
        ".cbl" or ".cob" or ".cobol" or ".cpy" or ".copy" or ".pco" => "cobol",
        ".jcl" => "jcl",
        ".cs" => "csharp",
        ".js" or ".mjs" => "javascript",
        ".ts" or ".tsx" or ".mts" or ".cts" or ".jsx" => "typescript",
        ".html" => "angular-template",
        ".vue" => "vue",
        ".aspx" or ".ascx" or ".master" or ".asax" or ".svc" => "webforms-markup",
        ".razor" or ".cshtml" => "razor",
        ".xaml" => "xaml",
        ".csproj" => MsBuild,
        _ => Unknown,
    };
}
