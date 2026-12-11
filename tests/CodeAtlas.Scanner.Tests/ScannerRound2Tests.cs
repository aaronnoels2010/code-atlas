using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerRound2Tests
{
    private static bool IsWindows => OperatingSystem.IsWindows();

    /// <summary>Runs the scan on a worker. A hang or a throw becomes an assertion failure, not a stuck run.</summary>
    private static async Task<ScanResult> ScanGuarded(string root, int timeoutMs = 8000)
    {
        var task = Task.Run(() => RepositoryScanner.Scan(root));
        if (await Task.WhenAny(task, Task.Delay(timeoutMs)) != task) Assert.Fail($"Scan did not finish within {timeoutMs} ms (hang).");
        try { return await task; }
        catch (Exception e) { Assert.Fail("Scan threw " + e.GetType().Name); throw; }
    }

    private static void Mkfifo(string path)
    {
        using var p = Process.Start(new ProcessStartInfo("mkfifo", path) { UseShellExecute = false })!;
        p.WaitForExit();
        Assert.Equal(0, p.ExitCode);
    }

    // 1. .gitignore is an ordinary input

    [Fact]
    public async Task Fifo_named_gitignore_does_not_hang_and_is_skipped()
    {
        if (IsWindows) return;
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        Mkfifo(Path.Combine(t.Root, ".gitignore"));
        var r = await ScanGuarded(t.Root);
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        Assert.Contains(r.Diagnostics, d => d.Code == "SCAN003" && d.Span?.FilePath == ".gitignore");
    }

    [Fact]
    public async Task Symlinked_gitignore_is_not_followed()
    {
        if (IsWindows) return;
        using var outside = new Temp();
        outside.Write("rules", "*.cs\n");
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        File.CreateSymbolicLink(Path.Combine(t.Root, ".gitignore"), Path.Combine(outside.Root, "rules"));
        var r = await ScanGuarded(t.Root);
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        Assert.Contains(r.Diagnostics, d => d.Code == "SCAN003" && d.Span?.FilePath == ".gitignore");
        Assert.DoesNotContain(r.Diagnostics, d => d.Message.Contains(outside.Root));
    }

    [Fact]
    public async Task Oversize_gitignore_is_not_applied_and_gives_a_diagnostic()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        t.Write(".gitignore", "*.cs\n" + new string('#', 300 * 1024) + "\n");
        var r = await ScanGuarded(t.Root);
        Assert.Contains("a.cs", r.Files.Select(f => f.Path));
        Assert.Contains(r.Diagnostics, d => d.Code == ScannerTexts.CodeGitIgnoreTooLarge && d.Span?.FilePath == ".gitignore");
    }

    [Fact]
    public async Task Normal_gitignore_still_applies()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        t.Write("b.txt", "x");
        t.Write(".gitignore", "*.txt\n");
        var r = await ScanGuarded(t.Root);
        Assert.DoesNotContain("b.txt", r.Files.Select(f => f.Path));
        Assert.Contains("a.cs", r.Files.Select(f => f.Path));
    }

    // 2. glob regex cannot hang

    [Fact]
    public async Task Pathological_glob_does_not_hang()
    {
        using var t = new Temp();
        t.Write(".gitignore", "*a*a*a*a*a*a*a*a*a*b\n");
        t.Write(new string('a', 250), "x");
        t.Write("ok.cs", "class A{}");
        var r = await ScanGuarded(t.Root, 10000);
        Assert.Contains("ok.cs", r.Files.Select(f => f.Path));
        Assert.Contains(new string('a', 250), r.Files.Select(f => f.Path));
    }

    // 3. enumeration errors

    [Fact]
    public async Task Unreadable_directory_gives_a_diagnostic_and_scan_continues()
    {
        if (OperatingSystem.IsWindows()) return;
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        t.Write("locked/inner.cs", "class B{}");
        t.Write("open/c.cs", "class C{}");
        var locked = Path.Combine(t.Root, "locked");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            var r = await ScanGuarded(t.Root);
            Assert.Equal(["a.cs", "open/c.cs"], r.Files.Select(f => f.Path).ToArray());
            var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeDirectoryUnreadable);
            Assert.Equal("locked", d.Span?.FilePath);
            Assert.DoesNotContain(t.Root, d.Message);
        }
        finally
        {
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    // 4. DiskPaths

    [Fact]
    public async Task DiskPaths_is_empty_when_names_match()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        Assert.Empty((await ScanGuarded(t.Root)).DiskPaths);
    }

    [Fact]
    public async Task DiskPaths_maps_nfc_path_to_nfd_disk_path()
    {
        using var t = new Temp();
        var nfd = "é.cs";
        var nfc = "é.cs";
        File.WriteAllText(Path.Combine(t.Root, nfd), "class A{}");
        var onDisk = new DirectoryInfo(t.Root).GetFileSystemInfos().Single().Name;
        if (onDisk != nfd) return; // this file system normalizes names itself
        var r = await ScanGuarded(t.Root);
        Assert.Equal([nfc], r.Files.Select(f => f.Path).ToArray());
        Assert.Equal(nfd, r.DiskPaths[nfc]);
        Assert.Single(r.DiskPaths);
    }

    [Fact]
    public void ScanResult_old_three_argument_constructor_still_works()
    {
        var r = new ScanResult([], [], []);
        Assert.Empty(r.DiskPaths);
    }

    // 5. NFC duplicates

    [Fact]
    public void Duplicate_nfc_names_keep_first_ordinal_and_report_SCAN006()
    {
        var nfc = "é.cs";
        var nfd = "é.cs";
        var diagnostics = new List<Diagnostic>();
        var kept = RepositoryScanner.DeduplicateNames([nfc, "z.cs", nfd, "a.cs"], "sub", diagnostics);
        Assert.Equal(["a.cs", nfd, "z.cs"], kept); // NFD is first by ordinal ('e' < U+00E9)
        var d = Assert.Single(diagnostics);
        Assert.Equal("SCAN006", d.Code);
        Assert.Equal("sub/" + nfc, d.Span?.FilePath);
    }

    [Fact]
    public void Distinct_names_are_all_kept_without_diagnostic()
    {
        var diagnostics = new List<Diagnostic>();
        Assert.Equal(["a", "b"], RepositoryScanner.DeduplicateNames(["b", "a"], "", diagnostics));
        Assert.Empty(diagnostics);
    }

    // 6. open fallback

    private static int Throwing(string path, int flags) => throw new DllNotFoundException("libc");

    [Fact]
    public void Fallback_reads_a_regular_file_when_libc_is_missing()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        var path = Path.Combine(t.Root, "a.cs");
        var result = RegularFile.TryHash(path, Throwing, TimeSpan.FromSeconds(5));
        Assert.NotNull(result);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("class A{}"))), result.Value.Hash);
        Assert.Equal(9, result.Value.Size);
    }

    [Fact]
    public void Fallback_reads_a_regular_file_when_entry_point_is_missing()
    {
        using var t = new Temp();
        t.Write("a.cs", "x");
        var result = RegularFile.TryHash(Path.Combine(t.Root, "a.cs"),
            (_, _) => throw new EntryPointNotFoundException(), TimeSpan.FromSeconds(5));
        Assert.Equal(1, result?.Size);
    }

    [Fact]
    public async Task Fallback_skips_a_fifo_by_timeout_instead_of_hanging()
    {
        if (IsWindows) return;
        using var t = new Temp();
        var path = Path.Combine(t.Root, "x.cs");
        Mkfifo(path);
        var sw = Stopwatch.StartNew();
        var task = Task.Run(() => Record.Exception(() => RegularFile.TryHash(path, Throwing, TimeSpan.FromMilliseconds(300))));
        if (await Task.WhenAny(task, Task.Delay(8000)) != task) Assert.Fail("Fallback hung on a FIFO.");
        Assert.IsType<IOException>(await task);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(6));
    }

    [Fact]
    public async Task Native_path_still_skips_a_fifo()
    {
        if (IsWindows) return;
        using var t = new Temp();
        var path = Path.Combine(t.Root, "x.cs");
        Mkfifo(path);
        var task = Task.Run(() => RegularFile.TryHash(path));
        if (await Task.WhenAny(task, Task.Delay(8000)) != task) Assert.Fail("Native path hung on a FIFO.");
        Assert.Null(await task);
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-r2-").FullName;
        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
