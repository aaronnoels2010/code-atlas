using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerHardeningTests
{
    private const string Sdk = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";

    private static bool IsWindows => OperatingSystem.IsWindows();

    [Fact]
    public void Symlink_to_file_outside_root_is_skipped_with_SCAN003()
    {
        using var outside = new Temp();
        outside.Write("secret.cs", "class Secret{}");
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        File.CreateSymbolicLink(Path.Combine(t.Root, "link.cs"), Path.Combine(outside.Root, "secret.cs"));
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        var d = Assert.Single(r.Diagnostics, x => x.Code == "SCAN003");
        Assert.Equal("link.cs", d.Span?.FilePath);
        Assert.DoesNotContain(t.Root, d.Message);
        Assert.DoesNotContain(outside.Root, d.Message);
    }

    [Fact]
    public void Symlink_to_parent_directory_does_not_recurse()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        Directory.CreateDirectory(Path.Combine(t.Root, "sub"));
        Directory.CreateSymbolicLink(Path.Combine(t.Root, "sub", "loop"), "..");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        Assert.Equal("sub/loop", Assert.Single(r.Diagnostics, x => x.Code == "SCAN003").Span?.FilePath);
    }

    [Fact]
    public void Dangling_symlink_does_not_abort_scan()
    {
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        File.CreateSymbolicLink(Path.Combine(t.Root, "dangling.cs"), Path.Combine(t.Root, "missing-target.cs"));
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        Assert.Equal("dangling.cs", Assert.Single(r.Diagnostics, x => x.Code == "SCAN003").Span?.FilePath);
    }

    [Fact]
    public async Task Fifo_is_skipped_and_scan_does_not_block()
    {
        if (IsWindows) return; // mkfifo does not exist on Windows
        using var t = new Temp();
        t.Write("a.cs", "class A{}");
        var psi = new ProcessStartInfo("mkfifo", Path.Combine(t.Root, "x.cs")) { UseShellExecute = false };
        using (var p = Process.Start(psi)!) { p.WaitForExit(); Assert.Equal(0, p.ExitCode); }
        var task = Task.Run(() => RepositoryScanner.Scan(t.Root));
        Assert.True(await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(20))) == task, "scan blocked on a FIFO");
        var r = await task;
        Assert.Equal(["a.cs"], r.Files.Select(f => f.Path).ToArray());
        Assert.Equal("x.cs", Assert.Single(r.Diagnostics, x => x.Code == "SCAN003").Span?.FilePath);
    }

    [Fact]
    public void Csproj_with_dtd_billion_laughs_gives_SCAN001_and_unknown()
    {
        using var t = new Temp();
        t.Write("Bomb/Bomb.csproj", """
            <?xml version="1.0"?>
            <!DOCTYPE Project [
              <!ENTITY a "aaaaaaaaaa">
              <!ENTITY b "&a;&a;&a;&a;&a;&a;&a;&a;&a;&a;">
              <!ENTITY c "&b;&b;&b;&b;&b;&b;&b;&b;&b;&b;">
            ]>
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><Description>&c;</Description></PropertyGroup></Project>
            """);
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(ProjectKinds.Unknown, r.Projects.Single().Kind);
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("SCAN001", d.Code);
        Assert.Equal("Bomb/Bomb.csproj", d.Span?.FilePath);
    }

    [Fact]
    public void Packages_config_with_dtd_gives_SCAN002()
    {
        using var t = new Temp();
        t.Write("P/P.csproj", Sdk);
        t.Write("P/packages.config", "<?xml version=\"1.0\"?><!DOCTYPE packages [<!ENTITY a \"x\">]><packages><package id=\"&a;\" /></packages>");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal("SCAN002", Assert.Single(r.Diagnostics).Code);
        Assert.Empty(r.Projects.Single().PackageReferences);
    }

    [Fact]
    public void Project_reference_outside_root_is_dropped_with_diagnostic()
    {
        using var t = new Temp();
        t.Write("a/A.csproj", """
            <Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup>
            <ItemGroup><ProjectReference Include="..\..\other\Lib.csproj" /><ProjectReference Include="..\b\B.csproj" /></ItemGroup></Project>
            """);
        t.Write("b/B.csproj", Sdk);
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["b/B.csproj"], r.Projects.Single(p => p.Name == "A").ProjectReferences.ToArray());
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("SCAN004", d.Code);
        Assert.Equal("a/A.csproj", d.Span?.FilePath);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public void Paths_are_nfc_normalized()
    {
        const string nfd = "Café";
        const string nfc = "Café";
        using var t = new Temp();
        t.Write($"{nfd}/{nfd}.csproj", Sdk);
        t.Write($"{nfd}/{nfd}.cs", "class C{}");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.All(r.Files, f => Assert.True(f.Path.IsNormalized(NormalizationForm.FormC), f.Path));
        Assert.Equal([$"{nfc}/{nfc}.cs", $"{nfc}/{nfc}.csproj"], r.Files.Select(f => f.Path).ToArray());
        var p = r.Projects.Single();
        Assert.Equal($"{nfc}/{nfc}.csproj", p.Path);
        Assert.Equal([$"{nfc}/{nfc}.cs"], p.SourceFiles.ToArray());
        Assert.Equal(nfc, p.Name);
    }

    [Fact]
    public void Diagnostics_do_not_depend_on_the_absolute_root()
    {
        string Run(out string root)
        {
            using var t = new Temp();
            root = t.Root;
            t.Write("Bad/Bad.csproj", "<Project><oops");
            t.Write("Bomb/Bomb.csproj", "<!DOCTYPE Project [<!ENTITY a \"x\">]><Project>&a;</Project>");
            t.Write("P/P.csproj", Sdk);
            t.Write("P/packages.config", "<packages><oops");
            t.Write("a.cs", "class A{}");
            File.CreateSymbolicLink(Path.Combine(t.Root, "link.cs"), Path.Combine(t.Root, "nowhere"));
            var r = RepositoryScanner.Scan(t.Root);
            Assert.NotEmpty(r.Diagnostics);
            return string.Join("\n", r.Diagnostics.Select(d => $"{d.Code}|{d.Message}|{d.Span}|{d.Extractor}"));
        }
        var one = Run(out var root1);
        var two = Run(out var root2);
        Assert.Equal(one, two);
        Assert.DoesNotContain(root1, one);
        Assert.DoesNotContain(root2, two);
    }

    [Fact]
    public void Legacy_when_packages_config_sits_beside_project()
    {
        using var t = new Temp();
        t.Write("L/L.csproj", "<Project><PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup></Project>");
        t.Write("L/packages.config", "<packages><package id=\"Newtonsoft.Json\" version=\"13.0.1\" /></packages>");
        t.Write("N/N.csproj", "<Project><PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup></Project>");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.True(r.Projects.Single(p => p.Name == "L").Legacy);
        Assert.False(r.Projects.Single(p => p.Name == "N").Legacy);
    }

    [Fact]
    public void Cancelled_token_throws()
    {
        using var t = new Temp();
        t.Write("P/P.csproj", Sdk);
        t.Write("P/a.cs", "class A{}");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => RepositoryScanner.Scan(t.Root, null, cts.Token));
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-hard-").FullName;
        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
    }
}
