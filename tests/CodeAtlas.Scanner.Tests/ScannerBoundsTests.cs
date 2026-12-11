using System.Diagnostics;
using System.Text;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

/// <summary>Phase 1 hardening: hostile project XML and a huge .gitignore end in bounded time with diagnostics.</summary>
public sealed class ScannerBoundsTests
{
    private static async Task<(ScanResult Result, TimeSpan Elapsed)> ScanWithin(string root, TimeSpan limit)
    {
        var sw = Stopwatch.StartNew();
        var task = Task.Run(() => RepositoryScanner.Scan(root));
        Assert.True(await Task.WhenAny(task, Task.Delay(limit)) == task, $"scan took longer than {limit.TotalSeconds} s");
        var result = await task;
        return (result, sw.Elapsed);
    }

    private static string Nested(int depth) =>
        "<Project Sdk=\"Microsoft.NET.Sdk\">" + string.Concat(Enumerable.Repeat("<a>", depth)) + string.Concat(Enumerable.Repeat("</a>", depth)) + "</Project>";

    [Fact]
    public async Task Csproj_nested_200000_deep_gives_SCAN001_in_under_5_seconds()
    {
        using var t = new Temp();
        t.Write("Deep/Deep.csproj", Nested(200_000));
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(5));
        Assert.Equal("Unknown", Assert.Single(r.Projects).Kind);
        var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeProjectUnreadable);
        Assert.Equal("Deep/Deep.csproj", d.Span?.FilePath);
        Assert.Equal(ScannerTexts.ProjectUnreadable, d.Message);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public async Task Csproj_nested_140000_deep_under_the_size_cap_gives_SCAN001_from_the_depth_pass()
    {
        using var t = new Temp();
        var xml = Nested(140_000);
        Assert.True(xml.Length < 1024 * 1024, "must stay under the 1 MiB size cap so the depth pre-pass is what rejects it");
        t.Write("Deep/Deep.csproj", xml);
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(5));
        Assert.Equal("Unknown", Assert.Single(r.Projects).Kind);
        Assert.Equal("Deep/Deep.csproj", Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeProjectUnreadable).Span?.FilePath);
    }

    [Fact]
    public async Task Packages_config_nested_140000_deep_under_the_size_cap_gives_SCAN002_from_the_depth_pass()
    {
        using var t = new Temp();
        t.Write("L/L.csproj", "<Project ToolsVersion=\"4.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"></Project>");
        var xml = "<packages>" + string.Concat(Enumerable.Repeat("<a>", 140_000)) + string.Concat(Enumerable.Repeat("</a>", 140_000)) + "</packages>";
        Assert.True(xml.Length < 1024 * 1024);
        t.Write("L/packages.config", xml);
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(5));
        Assert.Equal("L/packages.config", Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodePackagesConfigUnreadable).Span?.FilePath);
    }

    [Fact]
    public async Task Csproj_depth_at_cap_is_accepted_and_one_over_is_rejected()
    {
        using var t = new Temp();
        // XmlReader.Depth: Project is 0, so 100 nested <a> reach Depth 100 exactly (accepted); 101 reach 101 (rejected).
        t.Write("Ok/Ok.csproj", Nested(100));
        t.Write("Over/Over.csproj", Nested(101));
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
        Assert.NotEqual("Unknown", r.Projects.Single(p => p.Name == "Ok").Kind);
        Assert.Equal("Unknown", r.Projects.Single(p => p.Name == "Over").Kind);
        Assert.Equal("Over/Over.csproj", Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeProjectUnreadable).Span?.FilePath);
    }

    [Fact]
    public async Task Csproj_over_1_MiB_is_rejected_and_large_flat_csproj_under_cap_is_accepted()
    {
        using var t = new Temp();
        var flat = new StringBuilder("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>");
        while (flat.Length < 900 * 1024) flat.Append("<Compile Include=\"x.cs\" />");
        flat.Append("</ItemGroup></Project>");
        t.Write("Flat/Flat.csproj", flat.ToString());
        var big = new StringBuilder("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>");
        while (big.Length < 1024 * 1024 + 10) big.Append("<Compile Include=\"x.cs\" />");
        big.Append("</ItemGroup></Project>");
        t.Write("Big/Big.csproj", big.ToString());
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
        Assert.NotEqual("Unknown", r.Projects.Single(p => p.Name == "Flat").Kind);
        Assert.Equal("Unknown", r.Projects.Single(p => p.Name == "Big").Kind);
        Assert.Equal("Big/Big.csproj", Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeProjectUnreadable).Span?.FilePath);
    }

    [Fact]
    public async Task Packages_config_nested_200000_deep_gives_SCAN002_in_under_5_seconds()
    {
        using var t = new Temp();
        t.Write("L/L.csproj", "<Project ToolsVersion=\"4.0\" xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\"></Project>");
        t.Write("L/packages.config", "<packages>" + string.Concat(Enumerable.Repeat("<a>", 200_000)) + string.Concat(Enumerable.Repeat("</a>", 200_000)) + "</packages>");
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(5));
        var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodePackagesConfigUnreadable);
        Assert.Equal("L/packages.config", d.Span?.FilePath);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public async Task Gitignore_with_25000_rules_and_3000_files_scans_in_under_10_seconds()
    {
        using var t = new Temp();
        var rules = new StringBuilder();
        for (var i = 0; i < 25_000; i++) rules.Append("q").Append(i).Append(".o\n");
        Assert.True(rules.Length < 256 * 1024);
        t.Write(".gitignore", rules.ToString());
        for (var i = 0; i < 3000; i++) t.Write($"src/f{i}.cs", "");
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
        Assert.Equal(3000, r.Files.Count(f => f.Path.StartsWith("src/", StringComparison.Ordinal)));
        var d = Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeGitIgnoreRuleCap);
        Assert.Equal(ScannerTexts.GitIgnoreRuleCap, d.Message);
        Assert.Equal(".gitignore", d.Span?.FilePath);
    }

    [Fact]
    public async Task Gitignore_applies_first_1000_rules_only()
    {
        using var t = new Temp();
        var rules = new StringBuilder();
        for (var i = 1; i <= 1001; i++) rules.Append("# c\n").Append("r").Append(i).Append(".txt\n");
        t.Write(".gitignore", rules.ToString());
        t.Write("r1000.txt", "");
        t.Write("r1001.txt", "");
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(r.Files, f => f.Path == "r1000.txt");
        Assert.Contains(r.Files, f => f.Path == "r1001.txt");
        Assert.Single(r.Diagnostics, x => x.Code == ScannerTexts.CodeGitIgnoreRuleCap);
    }

    [Fact]
    public async Task Gitignore_with_exactly_1000_rules_gives_no_cap_diagnostic()
    {
        using var t = new Temp();
        t.Write(".gitignore", string.Concat(Enumerable.Range(1, 1000).Select(i => $"r{i}.txt\n")));
        var (r, _) = await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
        Assert.DoesNotContain(r.Diagnostics, x => x.Code == ScannerTexts.CodeGitIgnoreRuleCap);
    }

    // Task 3 probes: other possibly unbounded inputs.
    [Fact]
    public async Task Probe_many_project_references_scans_in_bounded_time()
    {
        using var t = new Temp();
        var sb = new StringBuilder("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup>");
        while (sb.Length < 900 * 1024) sb.Append($"<ProjectReference Include=\"../p{sb.Length}/p.csproj\" />");
        sb.Append("</ItemGroup></Project>");
        t.Write("A/A.csproj", sb.ToString());
        await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Probe_huge_single_attribute_scans_in_bounded_time()
    {
        using var t = new Temp();
        t.Write("A/A.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><Compile Include=\"" + new string('x', 1000 * 1024) + "\" /></ItemGroup></Project>");
        await ScanWithin(t.Root, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Probe_many_projects_and_files_scans_in_bounded_time()
    {
        using var t = new Temp();
        for (var i = 0; i < 300; i++) t.Write($"P{i}/P{i}.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"></Project>");
        for (var i = 0; i < 20_000; i++) t.Write($"d{i % 50}/f{i}.cs", "");
        await ScanWithin(t.Root, TimeSpan.FromSeconds(30));
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-bounds-").FullName;
        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
