using System.Security.Cryptography;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerConcurrencyTests
{
    private static string Dump(ScanResult r) =>
        string.Join('\n', r.Files.Select(f => $"{f.Path}|{f.Language}|{f.ContentHash}|{f.Size}")) + "\n" +
        string.Join('\n', r.Diagnostics.Select(d => $"{d.Code}|{d.Span?.FilePath}"));

    [Fact]
    public void The_result_is_the_same_for_one_thread_and_many_threads()
    {
        using var t = new Temp();
        for (var i = 0; i < 300; i++) t.Write($"d{i % 7}/f{i}.cs", "class C" + i + " {}" + new string('x', i * 13));
        var one = RepositoryScanner.Scan(t.Root, new ScanOptions(MaxConcurrency: 1));
        var many = RepositoryScanner.Scan(t.Root, new ScanOptions(MaxConcurrency: 16));

        Assert.Equal(300, many.Files.Count);
        Assert.Equal(Dump(one), Dump(many));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(RegularFile.HashBufferBytes - 1)]
    [InlineData(RegularFile.HashBufferBytes)]
    [InlineData(RegularFile.HashBufferBytes + 1)]
    [InlineData(3 * RegularFile.HashBufferBytes + 17)]
    public void The_hash_equals_SHA256_of_the_content_around_the_buffer_size(int size)
    {
        using var t = new Temp();
        var bytes = new byte[size];
        new Random(size).NextBytes(bytes);
        File.WriteAllBytes(Path.Combine(t.Root, "a.bin"), bytes);

        var file = Assert.Single(RepositoryScanner.Scan(t.Root).Files);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.ContentHash);
        Assert.Equal(size, file.Size);
    }

    [Fact]
    public void A_file_that_cannot_be_opened_gives_SCAN005_and_the_other_files_are_kept()
    {
        if (!OperatingSystem.IsWindows()) return; // a share-none lock is the portable way to make a file unreadable on Windows only
        using var t = new Temp();
        for (var i = 0; i < 40; i++) t.Write($"f{i}.cs", "class C {}");
        using var locked = new FileStream(Path.Combine(t.Root, "f7.cs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var r = RepositoryScanner.Scan(t.Root, new ScanOptions(MaxConcurrency: 8));

        Assert.Equal(39, r.Files.Count);
        Assert.DoesNotContain(r.Files, f => f.Path == "f7.cs");
        Assert.Equal("f7.cs", Assert.Single(r.Diagnostics, d => d.Code == ScannerTexts.CodeFileUnreadable).Span?.FilePath);
    }

    [Fact]
    public void A_cancelled_token_stops_the_scan()
    {
        using var t = new Temp();
        for (var i = 0; i < 50; i++) t.Write($"f{i}.cs", "x");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => RepositoryScanner.Scan(t.Root, new ScanOptions(MaxConcurrency: 4), cts.Token));
    }

    [Fact]
    public void Concurrency_is_bounded_and_a_network_root_gets_more_than_one_thread()
    {
        Assert.Equal(1, RepositoryScanner.ConcurrencyFor(@"C:\x", 0));
        Assert.Equal(RepositoryScanner.MaxConcurrencyLimit, RepositoryScanner.ConcurrencyFor(@"C:\x", 100_000));
        Assert.Equal(5, RepositoryScanner.ConcurrencyFor(@"C:\x", 5));
        var local = RepositoryScanner.ConcurrencyFor(Path.GetTempPath(), null);
        Assert.InRange(local, 1, 8);
        Assert.Equal(8, RepositoryScanner.ConcurrencyFor(@"\\server\share\dir", null));
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-conc-").FullName;

        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
