using System.Text;
using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerRootsAndLinksTests
{
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";

    private static RepoConfig Config(IReadOnlyList<ScanRoot>? roots = null, IReadOnlyList<string>? follow = null, string[]? ignore = null) =>
        new(ignore ?? [], new Dictionary<string, string>(), null, roots, follow);

    private static string[] Paths(ScanResult r) => r.Files.Select(f => f.Path).ToArray();

    // ---- scan roots ----

    [Fact]
    public void Extra_root_files_appear_under_the_root_name_and_resolve_to_that_root()
    {
        using var main = new Temp();
        using var share = new Temp();
        main.Write("a.cbl", "main");
        share.Write("deep/b.cbl", "share");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("share", share.Root)])));

        Assert.Equal(["a.cbl", "share/deep/b.cbl"], Paths(r));
        Assert.Equal(share.Root, r.Roots["share"]);
        var order = new WorkOrder(main.Root, r.Files, r.Projects, r.DiskPaths, Roots: r.Roots);
        Assert.Equal("share", File.ReadAllText(order.ResolvePath("share/deep/b.cbl")));
        Assert.Equal("main", File.ReadAllText(order.ResolvePath("a.cbl")));
        Assert.True(order.IsInExtraRoot("share/deep/b.cbl"));
        Assert.False(order.IsInExtraRoot("a.cbl"));
    }

    [Fact]
    public void Each_root_applies_its_own_gitignore_and_the_config_ignore_rules()
    {
        using var main = new Temp();
        using var share = new Temp();
        main.Write("a.cbl", "x");
        share.Write(".gitignore", "skip.cbl\n");
        share.Write("skip.cbl", "x");
        share.Write("keep.cbl", "x");
        share.Write("cfg.tmp", "x");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("share", share.Root)], ignore: ["*.tmp"])));

        Assert.DoesNotContain("share/skip.cbl", Paths(r));
        Assert.DoesNotContain("share/cfg.tmp", Paths(r));
        Assert.Contains("share/keep.cbl", Paths(r));
    }

    [Fact]
    public void A_project_of_an_extra_root_keeps_its_own_files_with_prefixed_paths()
    {
        using var main = new Temp();
        using var share = new Temp();
        main.Write("a.cs", "class A{}");
        share.Write("Lib/Lib.csproj", Sdk);
        share.Write("Lib/L.cs", "class L{}");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("share", share.Root)])));

        var p = Assert.Single(r.Projects);
        Assert.Equal("share/Lib/Lib.csproj", p.Path);
        Assert.Equal(["share/Lib/L.cs"], p.SourceFiles);
    }

    [Fact]
    public void A_missing_root_gives_SCAN014_and_the_other_roots_are_kept()
    {
        using var main = new Temp();
        main.Write("a.cbl", "x");
        var missing = Path.Combine(main.Root, "no-such-folder-" + Guid.NewGuid().ToString("N"));
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("gone", missing)])));

        Assert.Equal(["a.cbl"], Paths(r));
        var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeRootUnreadable);
        Assert.Equal("gone", d.Span?.FilePath);
        Assert.DoesNotContain(main.Root, d.Message);
    }

    [Fact]
    public void A_root_name_that_equals_a_main_top_level_folder_gives_SCAN015()
    {
        using var main = new Temp();
        using var share = new Temp();
        main.Write("share/a.cbl", "main");
        share.Write("b.cbl", "share");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("share", share.Root)])));

        Assert.Equal(["share/a.cbl"], Paths(r));
        Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeRootNameCollision);
        Assert.Empty(r.Roots);
    }

    // ---- directory links ----

    [Fact]
    public void A_directory_link_is_not_followed_by_default_and_is_reported_as_ignored()
    {
        using var main = new Temp();
        using var outside = new Temp();
        outside.Write("x.cbl", "x");
        main.Write("a.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "ext"), outside.Root);
        var r = RepositoryScanner.Scan(main.Root);

        Assert.Equal(["a.cbl"], Paths(r));
        Assert.Equal(["ext"], r.IgnoredLinks);
        var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeEntrySkipped);
        Assert.Equal(ScannerTexts.DirectoryLinkIgnored, d.Message);
        Assert.DoesNotContain(outside.Root, d.Message);
    }

    [Fact]
    public void A_configured_directory_link_is_scanned_as_a_folder_at_the_link_path()
    {
        using var main = new Temp();
        using var outside = new Temp();
        outside.Write("sub/x.cbl", "x");
        main.Write("a.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "ext"), outside.Root);
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(follow: ["ext"])));

        Assert.Equal(["a.cbl", "ext/sub/x.cbl"], Paths(r));
        Assert.Empty(r.IgnoredLinks);
        var order = new WorkOrder(main.Root, r.Files, r.Projects, r.DiskPaths);
        Assert.Equal("x", File.ReadAllText(order.ResolvePath("ext/sub/x.cbl")));
    }

    [Fact]
    public void Only_the_listed_link_is_followed()
    {
        using var main = new Temp();
        using var one = new Temp();
        using var two = new Temp();
        one.Write("1.cbl", "x");
        two.Write("2.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "one"), one.Root);
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "two"), two.Root);
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(follow: ["one"])));

        Assert.Equal(["one/1.cbl"], Paths(r));
        Assert.Equal(["two"], r.IgnoredLinks);
    }

    [Fact]
    public void A_followed_link_to_a_parent_is_a_loop_and_the_scan_ends()
    {
        using var main = new Temp();
        main.Write("a.cbl", "x");
        main.Write("sub/b.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "sub", "loop"), "..");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(follow: ["*"])));

        Assert.Equal(["a.cbl", "sub/b.cbl"], Paths(r));
        Assert.Equal("sub/loop", Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeLinkLoop).Span?.FilePath);
    }

    [Fact]
    public void Two_followed_links_that_point_at_each_other_end()
    {
        using var a = new Temp();
        using var b = new Temp();
        a.Write("a.cbl", "x");
        b.Write("b.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(a.Root, "to-b"), b.Root);
        Directory.CreateSymbolicLink(Path.Combine(b.Root, "to-a"), a.Root);
        var r = RepositoryScanner.Scan(a.Root, new ScanOptions(Config: Config(follow: ["*"])));

        Assert.Equal(["a.cbl", "to-b/b.cbl"], Paths(r));
        Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeLinkLoop);
    }

    [Fact]
    public void A_followed_link_inside_an_extra_root_is_matched_with_the_root_name()
    {
        using var main = new Temp();
        using var share = new Temp();
        using var target = new Temp();
        target.Write("t.cbl", "x");
        Directory.CreateSymbolicLink(Path.Combine(share.Root, "ext"), target.Root);
        var roots = new[] { new ScanRoot("share", share.Root) };

        Assert.Empty(Paths(RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(roots, ["ext"])))));
        Assert.Equal(["share/ext/t.cbl"], Paths(RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(roots, ["share/ext"])))));
    }

    [Fact]
    public void A_followed_link_with_a_missing_target_does_not_stop_the_scan()
    {
        using var main = new Temp();
        main.Write("a.cbl", "x");
        var gone = Directory.CreateTempSubdirectory("atlas-gone-").FullName;
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "ext"), gone);
        Directory.Delete(gone);
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config(follow: ["ext"])));

        Assert.Equal(["a.cbl"], Paths(r));
        Assert.Contains(r.Diagnostics, x => x.Span?.FilePath == "ext" && x.Code is ScannerTexts.CodeLinkTargetUnreadable or ScannerTexts.CodeEntrySkipped);
    }

    // ---- long paths ----

    [Fact]
    public void A_path_longer_than_260_characters_is_scanned_and_read()
    {
        using var t = new Temp();
        var rel = string.Join('/', Enumerable.Range(0, 8).Select(i => new string((char)('a' + i), 40))) + "/deep.cbl";
        t.Write(rel, "long");
        var r = RepositoryScanner.Scan(t.Root);

        var file = Assert.Single(r.Files);
        Assert.Equal(rel, file.Path);
        Assert.True(Path.Combine(t.Root, rel).Length > 260);
        Assert.Equal(4, file.Size);
        Assert.NotEqual("", file.ContentHash);
    }

    // ---- pre-scan ----

    [Fact]
    public void Without_hashes_the_scan_still_gives_sizes()
    {
        using var t = new Temp();
        t.Write("a.cbl", "12345");
        var f = Assert.Single(RepositoryScanner.Scan(t.Root, new ScanOptions(ComputeHashes: false)).Files);
        Assert.Equal(5, f.Size);
        Assert.Equal("", f.ContentHash);
    }

    [Fact]
    public void The_report_counts_files_bytes_extensions_and_roots()
    {
        using var main = new Temp();
        using var share = new Temp();
        main.Write("a.cbl", "12345");
        main.Write("notes.txt", "12");
        share.Write("b.CBL", "123");
        share.Write("c.jcl", "1");
        var r = RepositoryScanner.Scan(main.Root, new ScanOptions(Config: Config([new ScanRoot("share", share.Root)]), ComputeHashes: false));
        var report = PreScanReport.Create(main.Root, r, 2);

        Assert.Equal(4, report.FileCount);
        Assert.Equal(11, report.TotalBytes);
        Assert.Equal(3, report.AnalyzedFileCount);
        Assert.Equal(9, report.AnalyzedBytes);
        Assert.Equal(2, report.WorkerCount);
        Assert.Equal([("", 2, 7L), ("share", 2, 4L)], report.Roots.Select(x => (x.Name, x.Files, x.Bytes)).ToArray());
        Assert.Equal([(".cbl", 2, 8L), (".jcl", 1, 1L)], report.Extensions.Select(x => (x.Extension, x.Files, x.Bytes)).ToArray());
        Assert.True(report.EstimatedMemoryBytes > PreScanReport.BaseMemoryBytes);
        Assert.True(report.ExpectedOutputBytes > 0);
    }

    [Fact]
    public void The_report_counts_ignored_links()
    {
        using var main = new Temp();
        using var outside = new Temp();
        Directory.CreateSymbolicLink(Path.Combine(main.Root, "ext"), outside.Root);
        var report = PreScanReport.Create(main.Root, RepositoryScanner.Scan(main.Root, new ScanOptions(ComputeHashes: false)), 0);
        Assert.Equal(1, report.IgnoredLinkCount);
    }

    [Theory]
    [InlineData(@"\\server\share\code", RootLocation.NetworkShare)]
    [InlineData(@"\\?\UNC\server\share\code", RootLocation.NetworkShare)]
    [InlineData(@"\\?\C:\code", RootLocation.Local)]
    [InlineData(@"\\.\C:\code", RootLocation.Local)]
    public void A_UNC_path_is_a_network_share_and_a_device_path_is_local(string path, RootLocation expected) =>
        Assert.Equal(expected, PreScanReport.Locate(path));

    // ---- config ----

    private static string RootsJson(params (string Name, string Path)[] roots) =>
        JsonSerializer.Serialize(new { roots = roots.Select(r => new { name = r.Name, path = r.Path }) });

    [Fact]
    public void Config_reads_roots_and_follow_links_and_writes_them_to_the_canonical_form()
    {
        using var t = new Temp();
        var a = Path.GetTempPath();
        t.Write(RepoConfig.FileName, JsonSerializer.Serialize(new
        {
            roots = new[] { new { name = "zeta", path = a }, new { name = "alpha", path = a } },
            followLinks = new[] { "b/link/", "a", "a" },
        }));
        var c = RepoConfig.Load(t.Root)!;

        Assert.Equal(["zeta", "alpha"], c.Roots.Select(x => x.Name));
        Assert.Equal(["a", "b/link"], c.FollowLinks);
        Assert.False(c.IsEmpty);
        var canonical = c.Canonical();
        Assert.True(canonical.IndexOf("alpha", StringComparison.Ordinal) < canonical.IndexOf("zeta", StringComparison.Ordinal));
        Assert.Contains("\"followLinks\":[\"a\",\"b/link\"]", canonical);
    }

    [Theory]
    [InlineData("""{"roots":"x"}""")]
    [InlineData("""{"roots":[{"name":"a"}]}""")]
    [InlineData("""{"roots":[{"name":"a","path":"relative/dir"}]}""")]
    [InlineData("""{"roots":[{"name":"a","path":"C:\\x","extra":1}]}""")]
    [InlineData("""{"roots":[{"name":"../a","path":"C:\\x"}]}""")]
    [InlineData("""{"roots":[{"name":"a b","path":"C:\\x"}]}""")]
    public void A_bad_roots_section_is_CFG009(string json)
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, json);
        Assert.Equal(ScannerTexts.CodeConfigRoots, Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Fact]
    public void Two_roots_with_the_same_name_are_CFG009()
    {
        using var t = new Temp();
        var p = Path.GetTempPath();
        t.Write(RepoConfig.FileName, RootsJson(("same", p), ("SAME", p)));
        Assert.Equal(ScannerTexts.CodeConfigRoots, Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Theory]
    [InlineData("""{"followLinks":"x"}""")]
    [InlineData("""{"followLinks":[1]}""")]
    [InlineData("""{"followLinks":["/abs"]}""")]
    [InlineData("""{"followLinks":["a/../b"]}""")]
    [InlineData("""{"followLinks":["a\\b"]}""")]
    [InlineData("""{"followLinks":[""]}""")]
    public void A_bad_follow_links_section_is_CFG010(string json)
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, json);
        Assert.Equal(ScannerTexts.CodeConfigFollowLinks, Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-roots-").FullName;

        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content, new UTF8Encoding(false));
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
