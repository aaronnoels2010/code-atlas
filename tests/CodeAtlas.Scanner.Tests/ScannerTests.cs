using System.Text;
using CodeAtlas.Core;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerTests
{
    private static string FixtureRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "csharp-mixed");
            if (Directory.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("fixtures/csharp-mixed not found");
    }

    // Records with list members use reference equality for the lists, so compare a text dump.
    private static string Dump(ScanResult r)
    {
        var sb = new StringBuilder();
        foreach (var f in r.Files) sb.Append("F|").Append(f.Path).Append('|').Append(f.Language).Append('|').Append(f.ContentHash).Append('|').Append(f.Size).Append('\n');
        foreach (var p in r.Projects)
        {
            sb.Append("P|").Append(p.Path).Append('|').Append(p.Name).Append('|').Append(p.Kind).Append('|').Append(p.Legacy)
              .Append("|src=").Append(string.Join(",", p.SourceFiles))
              .Append("|refs=").Append(string.Join(",", p.ProjectReferences))
              .Append("|pkgs=").Append(string.Join(",", p.PackageReferences))
              .Append("|facets=").Append(string.Join(",", p.Facets.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}")))
              .Append('\n');
        }
        foreach (var d in r.Diagnostics) sb.Append("D|").Append(d.Code).Append('|').Append(d.Message).Append('|').Append(d.Span?.FilePath).Append('\n');
        return sb.ToString();
    }

    private static ProjectInfo Proj(ScanResult r, string name) => r.Projects.Single(p => p.Name == name);

    [Fact]
    public void Fixture_detects_kinds()
    {
        var r = RepositoryScanner.Scan(FixtureRoot());
        Assert.Equal(ProjectKinds.ClassLibrary, Proj(r, "Lib").Kind);
        Assert.Equal(ProjectKinds.Console, Proj(r, "ConsoleApp").Kind);
        Assert.Equal(ProjectKinds.AspNetWebForms, Proj(r, "WebFormsApp").Kind);
        Assert.Equal(ProjectKinds.AspNetCore, Proj(r, "CoreWeb").Kind);
        Assert.Equal(ProjectKinds.WinForms, Proj(r, "Desktop").Kind);
        Assert.Equal(ProjectKinds.Wpf, Proj(r, "Wpf").Kind);
        Assert.Equal(ProjectKinds.AzureFunctions, Proj(r, "Func").Kind);
        Assert.Equal(ProjectKinds.Test, Proj(r, "Tests").Kind);
        Assert.Equal(8, r.Projects.Count);
    }

    [Fact]
    public void Fixture_webforms_is_legacy_with_normalized_sources()
    {
        var p = Proj(RepositoryScanner.Scan(FixtureRoot()), "WebFormsApp");
        Assert.True(p.Legacy);
        Assert.Equal("WebFormsApp/WebFormsApp.csproj", p.Path);
        Assert.Equal(["WebFormsApp/Default.aspx.cs", "WebFormsApp/Properties/AssemblyInfo.cs"], p.SourceFiles.ToArray());
    }

    [Fact]
    public void Fixture_sdk_project_sources_and_facets()
    {
        var p = Proj(RepositoryScanner.Scan(FixtureRoot()), "CoreWeb");
        Assert.False(p.Legacy);
        Assert.Equal(["CoreWeb/Controllers/CalcController.cs", "CoreWeb/Program.cs"], p.SourceFiles.ToArray());
        Assert.Equal("net8.0", p.Facets["dotnet.targetFramework"]);
        Assert.Equal("Microsoft.NET.Sdk.Web", p.Facets["dotnet.sdk"]);
    }

    [Theory]
    [InlineData("ConsoleApp")]
    [InlineData("CoreWeb")]
    [InlineData("WebFormsApp")]
    public void Fixture_project_references_lib(string name)
    {
        var p = Proj(RepositoryScanner.Scan(FixtureRoot()), name);
        Assert.Contains("Lib/Lib.csproj", p.ProjectReferences);
    }

    [Fact]
    public void Fixture_files_skip_ignored_and_detect_language()
    {
        var r = RepositoryScanner.Scan(FixtureRoot());
        Assert.DoesNotContain(r.Files, f => f.Path.StartsWith("bin/") || f.Path.StartsWith("obj/") || f.Path.StartsWith("node_modules/"));
        Assert.DoesNotContain(r.Files, f => f.Path.Contains('\\'));
        Assert.Equal("msbuild", r.Files.Single(f => f.Path == "Lib/Lib.csproj").Language);
        Assert.Equal("webforms-markup", r.Files.Single(f => f.Path == "WebFormsApp/Default.aspx").Language);
        Assert.Equal("csharp", r.Files.Single(f => f.Path == "Lib/Calculator.cs").Language);
        var paths = r.Files.Select(f => f.Path).ToArray();
        Assert.Equal(paths.OrderBy(x => x, StringComparer.Ordinal).ToArray(), paths);
        var lib = r.Files.Single(f => f.Path == "Lib/Lib.csproj");
        var bytes = File.ReadAllBytes(Path.Combine(FixtureRoot(), "Lib", "Lib.csproj"));
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)), lib.ContentHash);
        Assert.Equal(bytes.Length, lib.Size);
    }

    [Fact]
    public void Scan_twice_is_equal() =>
        Assert.Equal(Dump(RepositoryScanner.Scan(FixtureRoot())), Dump(RepositoryScanner.Scan(FixtureRoot())));

    [Fact]
    public void Copy_of_fixture_in_other_dir_is_equal()
    {
        using var t = new TempRepo();
        CopyDir(FixtureRoot(), t.Root);
        var original = Dump(RepositoryScanner.Scan(FixtureRoot()));
        Assert.NotEmpty(original);
        Assert.Equal(original, Dump(RepositoryScanner.Scan(t.Root)));
    }

    [Fact]
    public void Gitignore_dirs_and_globs_are_honoured()
    {
        using var t = new TempRepo();
        t.Write(".gitignore", "# c\ngenerated/\n*.log\n");
        t.Write("a.cs", "class A{}");
        t.Write("generated/b.cs", "class B{}");
        t.Write("x/run.log", "x");
        t.Write("x/keep.txt", "x");
        var paths = RepositoryScanner.Scan(t.Root).Files.Select(f => f.Path).ToArray();
        Assert.Equal([".gitignore", "a.cs", "x/keep.txt"], paths);
    }

    [Fact]
    public void Blazor_by_razor_file()
    {
        using var t = new TempRepo();
        t.Write("App/App.csproj", Sdk("Microsoft.NET.Sdk", ""));
        t.Write("App/Counter.razor", "<h1/>");
        Assert.Equal(ProjectKinds.Blazor, Kind(t, "App"));
    }

    [Fact]
    public void Maui_by_property_and_by_package()
    {
        using var t = new TempRepo();
        t.Write("A/A.csproj", Sdk("Microsoft.NET.Sdk", "<UseMaui>true</UseMaui>"));
        t.Write("B/B.csproj", Sdk("Microsoft.NET.Sdk", "", "<PackageReference Include=\"Xamarin.Forms\" Version=\"5\" />"));
        Assert.Equal(ProjectKinds.MauiOrXamarin, Kind(t, "A"));
        Assert.Equal(ProjectKinds.MauiOrXamarin, Kind(t, "B"));
    }

    [Fact]
    public void Worker_by_sdk_and_by_hosting_package()
    {
        using var t = new TempRepo();
        t.Write("A/A.csproj", Sdk("Microsoft.NET.Sdk.Worker", ""));
        t.Write("B/B.csproj", Sdk("Microsoft.NET.Sdk", "<OutputType>Exe</OutputType>", "<PackageReference Include=\"Microsoft.Extensions.Hosting\" Version=\"8\" />"));
        Assert.Equal(ProjectKinds.WorkerService, Kind(t, "A"));
        Assert.Equal(ProjectKinds.WorkerService, Kind(t, "B"));
    }

    [Fact]
    public void Wcf_by_svc_file()
    {
        using var t = new TempRepo();
        t.Write("S/S.csproj", Sdk("Microsoft.NET.Sdk", ""));
        t.Write("S/Svc.svc", "<%@ ServiceHost %>");
        Assert.Equal(ProjectKinds.WcfService, Kind(t, "S"));
    }

    [Fact]
    public void Unity_by_parent_assets_and_project_settings()
    {
        using var t = new TempRepo();
        t.Write("Game/Assets/Scripts/Assembly-CSharp.csproj", Sdk("Microsoft.NET.Sdk", ""));
        t.Write("Game/ProjectSettings/ProjectVersion.txt", "x");
        Assert.Equal(ProjectKinds.Unity, Kind(t, "Assembly-CSharp"));
    }

    [Fact]
    public void Legacy_mvc_by_reference()
    {
        using var t = new TempRepo();
        t.Write("M/M.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup><Reference Include="System.Web.Mvc, Version=5.2.7.0, Culture=neutral" /><Compile Include="C\X.cs" /></ItemGroup>
            </Project>
            """);
        t.Write("M/C/X.cs", "class X{}");
        var p = Proj(RepositoryScanner.Scan(t.Root), "M");
        Assert.Equal(ProjectKinds.AspNetMvcLegacy, p.Kind);
        Assert.True(p.Legacy);
        Assert.Equal(["M/C/X.cs"], p.SourceFiles.ToArray());
        Assert.Equal("v4.8", p.Facets["dotnet.targetFramework"]);
    }

    [Fact]
    public void Legacy_packages_config_feeds_packages_and_test_kind()
    {
        using var t = new TempRepo();
        t.Write("T/T.csproj", """
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003"><PropertyGroup/></Project>
            """);
        t.Write("T/packages.config", "<packages><package id=\"NUnit\" version=\"3.0\" /></packages>");
        var p = Proj(RepositoryScanner.Scan(t.Root), "T");
        Assert.Equal(["NUnit"], p.PackageReferences.ToArray());
        Assert.Equal(ProjectKinds.Test, p.Kind);
    }

    [Fact]
    public void Test_by_package()
    {
        using var t = new TempRepo();
        t.Write("T/T.csproj", Sdk("Microsoft.NET.Sdk", "", "<PackageReference Include=\"MSTest.TestFramework\" Version=\"3\" />"));
        Assert.Equal(ProjectKinds.Test, Kind(t, "T"));
    }

    [Fact]
    public void Nested_project_folder_is_excluded_from_parent_glob()
    {
        using var t = new TempRepo();
        t.Write("P/P.csproj", Sdk("Microsoft.NET.Sdk", ""));
        t.Write("P/a.cs", "class A{}");
        t.Write("P/Inner/Inner.csproj", Sdk("Microsoft.NET.Sdk", ""));
        t.Write("P/Inner/b.cs", "class B{}");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["P/a.cs"], Proj(r, "P").SourceFiles.ToArray());
        Assert.Equal(["P/Inner/b.cs"], Proj(r, "Inner").SourceFiles.ToArray());
    }

    [Fact]
    public void Broken_csproj_gives_diagnostic_and_unknown_without_throwing()
    {
        using var t = new TempRepo();
        t.Write("Bad/Bad.csproj", "<Project><oops");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(ProjectKinds.Unknown, Proj(r, "Bad").Kind);
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("Bad/Bad.csproj", d.Span?.FilePath);
    }

    private static string Kind(TempRepo t, string name) => Proj(RepositoryScanner.Scan(t.Root), name).Kind;

    private static string Sdk(string sdk, string props, string items = "") =>
        $"<Project Sdk=\"{sdk}\"><PropertyGroup><TargetFramework>net8.0</TargetFramework>{props}</PropertyGroup><ItemGroup>{items}</ItemGroup></Project>";

    private static void CopyDir(string from, string to)
    {
        foreach (var d in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, d)));
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            File.Copy(f, Path.Combine(to, Path.GetRelativePath(from, f)));
    }

    private sealed class TempRepo : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-scan-").FullName;
        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }
        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
    }
}
