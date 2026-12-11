using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public class ReferencesCliTests
{
    private const string UnresolvedCode = "csharp.unresolved-call", NotAvailableCode = "csharp.reference-not-available";

    private static string LegacyRepo()
    {
        var repo = Path.Combine(CliHarness.TempDir(), "legacy");
        Directory.CreateDirectory(Path.Combine(repo, "App"));
        File.WriteAllText(Path.Combine(repo, "App", "App.csproj"),
            """
            <?xml version="1.0" encoding="utf-8"?>
            <Project ToolsVersion="15.0" xmlns="http://schemas.microsoft.com/developer/msbuild/2003">
              <PropertyGroup><TargetFrameworkVersion>v4.8</TargetFrameworkVersion></PropertyGroup>
              <ItemGroup><Reference Include="CodeAtlas.Core, Version=1.0.0.0" /><Reference Include="System.Web" /></ItemGroup>
              <ItemGroup><Compile Include="Program.cs" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(repo, "App", "Program.cs"),
            "namespace App { class P { static bool M() => CodeAtlas.Core.SnapshotReader.IsSnapshotDirectory(\"x\"); } }\n");
        return repo;
    }

    /// <summary>A folder that holds one real assembly, CodeAtlas.Core.dll, standing in for a company assembly.</summary>
    private static string AssemblyFolder()
    {
        var dir = CliHarness.TempDir();
        File.Copy(typeof(Graph).Assembly.Location, Path.Combine(dir, "CodeAtlas.Core.dll"));
        return dir;
    }

    private static async Task<(string Id, Graph Graph)> Scan(string repo, params string[] flags)
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run(["scan", repo, "--out", snap, "--in-process", .. flags]);
        Assert.True(r.Code == 0, r.Err);
        return (r.Out.Trim(), SnapshotReader.Read(snap).Graph);
    }

    [Fact]
    public async Task Missing_assembly_is_reported_once_and_the_references_option_resolves_it()
    {
        var repo = LegacyRepo();
        var (withoutId, without) = await Scan(repo);
        var missing = Assert.Single(without.Diagnostics, d => d.Code == NotAvailableCode);
        Assert.Contains("'CodeAtlas.Core'", missing.Message);
        Assert.Contains(without.Diagnostics, d => d.Code == UnresolvedCode);

        var (withId, with) = await Scan(repo, "--references", AssemblyFolder());
        Assert.DoesNotContain(with.Diagnostics, d => d.Code is NotAvailableCode or UnresolvedCode);
        Assert.Contains(with.Edges, e => e.To.EndsWith("SnapshotReader.IsSnapshotDirectory", StringComparison.Ordinal) && e.Confidence == Confidence.Exact);
        Assert.NotEqual(withoutId, withId);
    }

    [Fact]
    public async Task Framework_assemblies_are_never_reported_as_missing_assemblies()
    {
        var (_, graph) = await Scan(LegacyRepo());
        Assert.DoesNotContain(graph.Diagnostics, d => d.Code == NotAvailableCode && d.Message.Contains("System.Web"));
    }

    [Fact]
    public async Task The_snapshot_id_depends_on_the_content_of_the_references_and_not_on_their_folder()
    {
        var repo = LegacyRepo();
        var (first, _) = await Scan(repo, "--references", AssemblyFolder());
        var (second, _) = await Scan(repo, "--references", AssemblyFolder());
        Assert.Equal(first, second);

        var changed = AssemblyFolder();
        File.AppendAllText(Path.Combine(changed, "CodeAtlas.Core.dll"), "x");
        var (third, _) = await Scan(repo, "--references", changed);
        Assert.NotEqual(first, third);
    }

    [Fact]
    public async Task References_path_that_does_not_exist_is_a_usage_error()
    {
        var r = await CliHarness.Run("scan", LegacyRepo(), "--out", Path.Combine(CliHarness.TempDir(), "s"), "--references", Path.Combine(CliHarness.TempDir(), "nope"));
        Assert.Equal(2, r.Code);
        Assert.Contains("--references", r.Err);
        Assert.Equal("", r.Out);
    }

    private static ProjectInfo Legacy(string tfm) => new("a/a.csproj", "a", ProjectKinds.ClassLibrary, true, [], [], [],
        new Dictionary<string, string> { ["dotnet.targetFramework"] = tfm });

    private static string FakeFrameworkRoot(string tfm)
    {
        var root = CliHarness.TempDir();
        Directory.CreateDirectory(Path.Combine(root, tfm));
        File.WriteAllText(Path.Combine(root, tfm, "mscorlib.dll"), "");
        return root;
    }

    [Fact]
    public void Framework_directory_comes_from_the_setting_or_the_nuget_cache_and_needs_mscorlib()
    {
        var viaSetting = FakeFrameworkRoot("v4.8");
        Assert.Equal(Path.Combine(viaSetting, "v4.8"), ReferenceResolver.FindFrameworkDirectory("v4.8", viaSetting, _ => null));

        var packages = CliHarness.TempDir();
        var build = Path.Combine(packages, "microsoft.netframework.referenceassemblies.net472", "1.0.3", "build", ".NETFramework", "v4.7.2");
        Directory.CreateDirectory(build);
        File.WriteAllText(Path.Combine(build, "mscorlib.dll"), "");
        var noTargetingPack = CliHarness.TempDir();
        string? Env(string name) => name switch { "NUGET_PACKAGES" => packages, "ProgramFiles(x86)" => noTargetingPack, _ => null };
        Assert.Equal(build, ReferenceResolver.FindFrameworkDirectory("v4.7.2", null, Env));

        // A folder without mscorlib.dll is not a framework folder.
        var empty = CliHarness.TempDir();
        Directory.CreateDirectory(Path.Combine(empty, "v4.8"));
        Assert.NotEqual(Path.Combine(empty, "v4.8"), ReferenceResolver.FindFrameworkDirectory("v4.8", empty, _ => null));
    }

    [Fact]
    public void Resolve_uses_framework_references_once_per_version_and_the_off_setting_disables_them()
    {
        var root = FakeFrameworkRoot("v4.8");
        File.WriteAllText(Path.Combine(root, "v4.8", "System.Web.dll"), "");
        var projects = new[] { Legacy("v4.8"), Legacy("v4.8") };

        var on = ReferenceResolver.Resolve(projects, [], n => n == ReferenceResolver.FrameworkVariable ? root : null);
        var files = Assert.Single(on.Set!.Framework).Value;
        Assert.Equal(["System.Web.dll", "mscorlib.dll"], files.Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.StartsWith(";references=", on.HashText);

        var off = ReferenceResolver.Resolve(projects, [], n => n == ReferenceResolver.FrameworkVariable ? "off" : null);
        Assert.Null(off.Set);
        Assert.Equal("", off.HashText);
    }

    [Fact]
    public void Resolve_keeps_only_managed_assemblies_and_lets_the_framework_win_a_name_clash()
    {
        var root = FakeFrameworkRoot("v4.8");
        var folder = CliHarness.TempDir();
        File.Copy(typeof(Graph).Assembly.Location, Path.Combine(folder, "Lib.dll"));
        File.WriteAllText(Path.Combine(folder, "native.dll"), "not an assembly");
        File.Copy(typeof(Graph).Assembly.Location, Path.Combine(folder, "mscorlib.dll"));

        var result = ReferenceResolver.Resolve([Legacy("v4.8")], [folder], n => n == ReferenceResolver.FrameworkVariable ? root : null);
        Assert.Equal(["Lib.dll"], result.Set!.Extra.Select(Path.GetFileName));
    }
}
