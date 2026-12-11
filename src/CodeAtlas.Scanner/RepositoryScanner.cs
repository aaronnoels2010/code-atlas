using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using CodeAtlas.Core;

namespace CodeAtlas.Scanner;

public sealed record ScanOptions(IReadOnlyList<string>? AdditionalIgnoredDirectories = null, RepoConfig? Config = null);

public sealed record ScanResult(
    IReadOnlyList<ScannedFile> Files, IReadOnlyList<ProjectInfo> Projects, IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyDictionary<string, string>? DiskPaths = null)
{
    /// <summary>NFC repo-relative path to on-disk repo-relative path, only for entries where the two differ.</summary>
    public IReadOnlyDictionary<string, string> DiskPaths { get; init; } = DiskPaths ?? new Dictionary<string, string>();
}

public static class RepositoryScanner
{
    internal const string Extractor = "scanner";
    private static readonly string[] DefaultIgnoredDirectories = ["bin", "obj", "node_modules", ".git", ".vs"];

    public static ScanResult Scan(string repoRoot, ScanOptions? options = null, CancellationToken cancellationToken = default)
    {
        var root = Path.GetFullPath(repoRoot);
        var ignoredDirs = new HashSet<string>(DefaultIgnoredDirectories, StringComparer.Ordinal);
        foreach (var d in options?.AdditionalIgnoredDirectories ?? []) ignoredDirs.Add(d);
        var diagnostics = new List<Diagnostic>();
        var gitignore = GitIgnore.Load(root, diagnostics);
        var config = options?.Config;
        if (config is not null) gitignore.AddRules(config.Ignore.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal), RepoConfig.FileName);

        var files = new List<ScannedFile>();
        var diskPaths = new Dictionary<string, string>(StringComparer.Ordinal);
        Walk(root, "", "", ignoredDirs, gitignore, config?.Languages, files, diskPaths, diagnostics, cancellationToken);
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

        var projects = new List<ProjectInfo>();
        foreach (var f in files.Where(f => f.Language == Languages.MsBuild && f.Path.EndsWith(".csproj", StringComparison.Ordinal)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            projects.Add(ProjectParser.Parse(root, f.Path, files, diskPaths, diagnostics));
        }
        projects.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var distinct = diagnostics.DistinctBy(d => (d.Code, d.Span?.FilePath, d.Message)).ToList();
        distinct.Sort(CompareDiagnostics);
        var differing = diskPaths.Where(kv => kv.Key != kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
        return new ScanResult(files, projects, distinct, differing);
    }

    private static int CompareDiagnostics(Diagnostic a, Diagnostic b)
    {
        var c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Code, b.Code);
        return c != 0 ? c : string.CompareOrdinal(a.Message, b.Message);
    }

    /// <summary>Walks one directory. <paramref name="relDir"/> is the NFC repo-relative path, <paramref name="diskRelDir"/> the name as stored on disk.</summary>
    private static void Walk(string root, string relDir, string diskRelDir, HashSet<string> ignoredDirs, GitIgnore gitignore,
        IReadOnlyDictionary<string, string>? extraLanguages, List<ScannedFile> files, Dictionary<string, string> diskPaths, List<Diagnostic> diagnostics, CancellationToken ct)
    {
        var dir = diskRelDir.Length == 0 ? root : Path.Combine(root, diskRelDir);
        var entries = new List<FileSystemInfo>();
        try
        {
            foreach (var e in new DirectoryInfo(dir).EnumerateFileSystemInfos()) entries.Add(e);
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or PathTooLongException)
        {
            Skip(diagnostics, ScannerTexts.CodeDirectoryUnreadable, ScannerTexts.DirectoryUnreadable, relDir.Length == 0 ? "." : relDir);
            return;
        }
        var byName = entries.GroupBy(e => e.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var kept in DeduplicateNames(byName.Keys, relDir, diagnostics))
        {
            var entry = byName[kept];
            ct.ThrowIfCancellationRequested();
            var isDir = entry is DirectoryInfo;
            var name = entry.Name.Normalize(NormalizationForm.FormC);
            var rel = relDir.Length == 0 ? name : relDir + "/" + name;
            var diskRel = diskRelDir.Length == 0 ? entry.Name : diskRelDir + "/" + entry.Name;
            if (isDir && ignoredDirs.Contains(name)) continue;
            if (gitignore.IsIgnored(rel, name, isDir)) continue;
            if (!SchemaValidator.IsValidRepoPath(rel))
            {
                diagnostics.Add(new Diagnostic(ScannerTexts.CodeInvalidPath, ScannerTexts.InvalidPath(rel), null, Extractor));
                continue;
            }
            if (entry.LinkTarget is not null || entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                Skip(diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, rel);
                continue;
            }
            if (isDir)
            {
                Walk(root, rel, diskRel, ignoredDirs, gitignore, extraLanguages, files, diskPaths, diagnostics, ct);
                continue;
            }
            try
            {
                var read = RegularFile.TryHash(entry.FullName);
                if (read is null)
                {
                    Skip(diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, rel);
                    continue;
                }
                files.Add(new ScannedFile(rel, Languages.ForPath(rel, extraLanguages), read.Value.Hash, read.Value.Size));
                diskPaths[rel] = diskRel;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Skip(diagnostics, ScannerTexts.CodeFileUnreadable, ScannerTexts.FileUnreadable, rel);
            }
        }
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
        if (OperatingSystem.IsWindows()) return new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read);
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

    internal static (string Hash, long Size)? TryHash(string fullPath, Func<string, int, int>? open = null, TimeSpan? timeout = null)
    {
        using var stream = TryOpen(fullPath, open, timeout);
        return stream is null ? null : (Convert.ToHexStringLower(SHA256.HashData(stream)), stream.Length);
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
