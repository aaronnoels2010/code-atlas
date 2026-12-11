using CodeAtlas.Core;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerWebLanguageTests
{
    [Fact]
    public void JavaScript_and_TypeScript_files_get_their_language_and_ignored_directories_stay_ignored()
    {
        using var t = new Temp();
        t.Write("web/app.js", "export const a = 1;");
        t.Write("web/x.mjs", "export const b = 2;");
        t.Write("web/y.ts", "export const c = 3;");
        t.Write("web/w.tsx", "export const d = 4;");
        t.Write("node_modules/z.js", "module.exports = 5;");
        t.Write("bin/b.js", "1;");
        t.Write("obj/o.js", "2;");
        t.Write(".git/g.js", "3;");
        t.Write(".vs/v.js", "4;");

        var files = RepositoryScanner.Scan(t.Root).Files.Select(f => (f.Path, f.Language)).ToList();

        Assert.Equal(
            [("web/app.js", "javascript"), ("web/w.tsx", "typescript"), ("web/x.mjs", "javascript"), ("web/y.ts", "typescript")],
            files);
    }

    [Fact]
    public void Vue_mts_and_cts_files_get_their_built_in_language()
    {
        using var t = new Temp();
        t.Write("ui/App.vue", "<template/>");
        t.Write("ui/a.mts", "export const a = 1;");
        t.Write("ui/b.cts", "export const b = 2;");

        var files = RepositoryScanner.Scan(t.Root).Files.Select(f => (f.Path, f.Language)).ToList();

        Assert.Equal([("ui/App.vue", "vue"), ("ui/a.mts", "typescript"), ("ui/b.cts", "typescript")], files);
    }

    [Fact]
    public void Jsx_and_html_files_get_their_built_in_language()
    {
        using var t = new Temp();
        t.Write("web/App.jsx", "export function App() { return null; }");
        t.Write("web/app.component.html", "<app-root/>");

        var files = RepositoryScanner.Scan(t.Root).Files.Select(f => (f.Path, f.Language)).ToList();

        Assert.Equal([("web/App.jsx", "typescript"), ("web/app.component.html", "angular-template")], files);
    }

    [Theory]
    [InlineData("""{"languages":{".jsx":"other"}}""")]
    [InlineData("""{"languages":{".html":"other"}}""")]
    public void Config_cannot_remap_the_jsx_or_html_extensions(string json)
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, json);
        Assert.Equal("CFG006", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Fact]
    public void Jcl_files_get_the_jcl_built_in_language()
    {
        using var t = new Temp();
        t.Write("jobs/BASIC.jcl", "//MYJOB JOB ACCT");

        var files = RepositoryScanner.Scan(t.Root).Files.Select(f => (f.Path, f.Language)).ToList();

        Assert.Equal([("jobs/BASIC.jcl", "jcl")], files);
    }

    [Theory]
    [InlineData("""{"languages":{".vue":"other"}}""")]
    [InlineData("""{"languages":{".mts":"other"}}""")]
    [InlineData("""{"languages":{".cts":"other"}}""")]
    [InlineData("""{"languages":{".jcl":"other"}}""")]
    [InlineData("""{"languages":{".xyz":"jcl"}}""")]
    [InlineData("""{"languages":{".svelte":"vue"}}""")]
    public void Config_cannot_remap_the_new_built_in_extensions_or_use_the_vue_language_name(string json)
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, json);
        Assert.Equal("CFG006", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Fact]
    public void JavaScript_and_TypeScript_files_never_become_project_sources()
    {
        using var t = new Temp();
        t.Write("App/App.csproj", """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup>
              <ItemGroup><Compile Include="web\app.js" /></ItemGroup>
            </Project>
            """);
        t.Write("App/Program.cs", "class P{}");
        t.Write("App/web/app.js", "export const a = 1;");
        t.Write("App/web/y.ts", "export const c = 3;");

        var p = Assert.Single(RepositoryScanner.Scan(t.Root).Projects);

        Assert.Equal(["App/Program.cs"], p.SourceFiles.ToArray());
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-web-lang-").FullName;

        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
