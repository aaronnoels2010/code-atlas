using System.Text;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class RepoConfigTests
{
    private static RepoConfig Load(Temp t, string json)
    {
        t.Write(RepoConfig.FileName, json);
        return RepoConfig.Load(t.Root)!;
    }

    private static string CodeOf(string json, Action<Temp>? prepare = null)
    {
        using var t = new Temp();
        prepare?.Invoke(t);
        t.Write(RepoConfig.FileName, json);
        return Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code;
    }

    [Fact]
    public void Load_returns_null_when_the_file_does_not_exist()
    {
        using var t = new Temp();
        Assert.Null(RepoConfig.Load(t.Root));
    }

    [Fact]
    public void Load_reads_a_valid_file_and_sorts_and_trims_the_entries()
    {
        using var t = new Temp();
        var c = Load(t, """{ "ignore": [" generated ", "*.min.js", "/docs/api/**", "generated"], "languages": { ".svelte": "svelte", ".java": "java" } }""");

        Assert.Equal(["*.min.js", "/docs/api/**", "generated"], c.Ignore);
        Assert.Equal(new[] { ".java", ".svelte" }, c.Languages.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("svelte", c.Languages[".svelte"]);
        Assert.False(c.IsEmpty);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"ignore":[]}""")]
    [InlineData("""{"languages":{}}""")]
    [InlineData("""{"ignore":[],"languages":{}}""")]
    public void Empty_config_is_empty_and_has_an_empty_canonical_form(string json)
    {
        using var t = new Temp();
        var c = Load(t, json);
        Assert.True(c.IsEmpty);
        Assert.Equal("", c.Canonical());
    }

    [Fact]
    public void Canonical_is_compact_and_the_same_for_reordered_duplicated_and_reformatted_input()
    {
        using var a = new Temp();
        using var b = new Temp();
        var ca = Load(a, """{"ignore":["b","a","b"],"languages":{".svelte":"svelte",".java":"java"}}""");
        var cb = Load(b, "{\n  \"languages\": { \".java\": \"java\",\n \".svelte\": \"svelte\" },\n  \"ignore\": [ \"a\", \" b \" ]\n}\n");

        Assert.Equal("""{"ignore":["a","b"],"languages":{".java":"java",".svelte":"svelte"}}""", ca.Canonical());
        Assert.Equal(ca.Canonical(), cb.Canonical());
    }

    [Fact]
    public void Canonical_omits_an_empty_section()
    {
        using var t = new Temp();
        Assert.Equal("""{"ignore":["x"]}""", Load(t, """{"ignore":["x"],"languages":{}}""").Canonical());
        t.Write(RepoConfig.FileName, """{"languages":{".svelte":"svelte"}}""");
        Assert.Equal("""{"languages":{".svelte":"svelte"}}""", RepoConfig.Load(t.Root)!.Canonical());
    }

    [Fact]
    public void A_file_of_exactly_64_KiB_is_read()
    {
        using var t = new Temp();
        var json = "{}" + new string(' ', 64 * 1024 - 2);
        Assert.True(Load(t, json).IsEmpty);
    }

    // CFG001
    [Fact]
    public void CFG001_for_a_directory_with_the_file_name()
    {
        using var t = new Temp();
        Directory.CreateDirectory(Path.Combine(t.Root, RepoConfig.FileName));
        Assert.Equal("CFG001", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Fact]
    public void CFG001_for_a_symlink()
    {
        if (OperatingSystem.IsWindows()) return;
        using var t = new Temp();
        t.Write("real.json", "{}");
        File.CreateSymbolicLink(Path.Combine(t.Root, RepoConfig.FileName), Path.Combine(t.Root, "real.json"));
        Assert.Equal("CFG001", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    [Fact]
    public void CFG001_for_a_dangling_symlink()
    {
        if (OperatingSystem.IsWindows()) return;
        using var t = new Temp();
        File.CreateSymbolicLink(Path.Combine(t.Root, RepoConfig.FileName), Path.Combine(t.Root, "missing.json"));
        Assert.Equal("CFG001", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    // CFG002
    [Fact]
    public void CFG002_for_a_file_larger_than_64_KiB()
    {
        Assert.Equal("CFG002", CodeOf("{}" + new string(' ', 64 * 1024 - 1)));
    }

    // CFG003
    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("not json")]
    [InlineData("// c\n{}")]
    [InlineData("/* c */{}")]
    [InlineData("""{"ignore":[],}""")]
    [InlineData("""{"ignore":["a",]}""")]
    [InlineData("[]")]
    [InlineData("\"x\"")]
    [InlineData("null")]
    [InlineData("""{"ignore":[],"ignore":[]}""")]
    [InlineData("""{"languages":{".a":"x",".a":"y"}}""")]
    [InlineData("""{"x":[[[[[[[[[[1]]]]]]]]]]}""")]
    public void CFG003_for_invalid_json_a_non_object_root_or_a_duplicate_key(string json)
    {
        Assert.Equal("CFG003", CodeOf(json));
    }

    [Theory]
    [InlineData("""{"ignore":["\ud800"]}""")]
    [InlineData("""{"\ud800":1}""")]
    [InlineData("""{"languages":{".svelte":"\ud800"}}""")]
    [InlineData("""{"languages":{"\ud800":"x"}}""")]
    public void CFG003_for_a_lone_surrogate_escape(string json)
    {
        Assert.Equal("CFG003", CodeOf(json));
    }

    [Fact]
    public void Nesting_to_depth_8_parses_and_depth_9_gives_CFG003()
    {
        Assert.Equal("CFG004", CodeOf("""{"x":[[[[[[[1]]]]]]]}"""));
        Assert.Equal("CFG003", CodeOf("""{"x":[[[[[[[[1]]]]]]]]}"""));
    }

    [Fact]
    public void A_utf8_byte_order_mark_is_accepted()
    {
        using var t = new Temp();
        File.WriteAllBytes(Path.Combine(t.Root, RepoConfig.FileName), [.. Encoding.UTF8.Preamble.ToArray(), .. """{"ignore":["a"]}"""u8.ToArray()]);
        Assert.Equal(["a"], RepoConfig.Load(t.Root)!.Ignore);
    }

    [Fact]
    public void CFG003_for_bytes_that_are_not_utf8()
    {
        using var t = new Temp();
        File.WriteAllBytes(Path.Combine(t.Root, RepoConfig.FileName), [0x7B, 0x22, 0xFF, 0x22, 0x3A, 0x31, 0x7D]);
        Assert.Equal("CFG003", Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root)).Code);
    }

    // CFG004
    [Fact]
    public void CFG004_names_the_unknown_key()
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, """{"ignore":[],"plugins":[]}""");
        var e = Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root));
        Assert.Equal("CFG004", e.Code);
        Assert.Contains("plugins", e.Message);
    }

    [Fact]
    public void CFG004_keys_are_case_sensitive()
    {
        Assert.Equal("CFG004", CodeOf("""{"Ignore":[]}"""));
    }

    [Fact]
    public void CFG004_wins_over_a_bad_section_and_does_not_depend_on_key_order()
    {
        Assert.Equal("CFG004", CodeOf("""{"ignore":"bad","zzz":1}"""));
        Assert.Equal("CFG004", CodeOf("""{"zzz":1,"ignore":"bad"}"""));
    }

    // CFG005
    [Theory]
    [InlineData("""{"ignore":"x"}""")]
    [InlineData("""{"ignore":{}}""")]
    [InlineData("""{"ignore":null}""")]
    [InlineData("""{"ignore":[1]}""")]
    [InlineData("""{"ignore":[null]}""")]
    [InlineData("""{"ignore":[""]}""")]
    [InlineData("""{"ignore":["   "]}""")]
    [InlineData("""{"ignore":["a\\b"]}""")]
    [InlineData("""{"ignore":["a\tb"]}""")]
    [InlineData("""{"ignore":["a\nb"]}""")]
    [InlineData("""{"ignore":["a\u0000b"]}""")]
    [InlineData("""{"ignore":["!keep"]}""")]
    [InlineData("""{"ignore":["# note"]}""")]
    [InlineData("""{"ignore":["ok","  !x"]}""")]
    public void CFG005_for_a_bad_ignore_section(string json)
    {
        Assert.Equal("CFG005", CodeOf(json));
    }

    [Fact]
    public void CFG005_for_an_entry_longer_than_256_chars_but_not_for_256()
    {
        Assert.Equal("CFG005", CodeOf($$"""{"ignore":["{{new string('a', 257)}}"]}"""));
        using var t = new Temp();
        Assert.Single(Load(t, $$"""{"ignore":["{{new string('a', 256)}}"]}""").Ignore);
    }

    [Fact]
    public void CFG005_for_more_than_200_entries_but_not_for_200()
    {
        string Many(int n) => "{\"ignore\":[" + string.Join(",", Enumerable.Range(0, n).Select(i => $"\"r{i}\"")) + "]}";
        Assert.Equal("CFG005", CodeOf(Many(201)));
        using var t = new Temp();
        Assert.Equal(200, Load(t, Many(200)).Ignore.Count);
    }

    // CFG006
    [Theory]
    [InlineData("""{"languages":[]}""")]
    [InlineData("""{"languages":"x"}""")]
    [InlineData("""{"languages":{"svelte":"svelte"}}""")]
    [InlineData("""{"languages":{".":"svelte"}}""")]
    [InlineData("""{"languages":{".Vue":"svelte"}}""")]
    [InlineData("""{"languages":{".v-ue":"svelte"}}""")]
    [InlineData("""{"languages":{".abcdefghijklmnopq":"svelte"}}""")]
    [InlineData("""{"languages":{".svelte":1}}""")]
    [InlineData("""{"languages":{".svelte":null}}""")]
    [InlineData("""{"languages":{".svelte":""}}""")]
    [InlineData("""{"languages":{".svelte":"Vue"}}""")]
    [InlineData("""{"languages":{".svelte":"1vue"}}""")]
    [InlineData("""{"languages":{".svelte":"-vue"}}""")]
    [InlineData("""{"languages":{".svelte":"v_ue"}}""")]
    [InlineData("""{"languages":{".svelte":"abcdefghijklmnopqrstuvwxyzabcdefg"}}""")]
    [InlineData("""{"languages":{".cs":"svelte"}}""")]
    [InlineData("""{"languages":{".csproj":"svelte"}}""")]
    [InlineData("""{"languages":{".cshtml":"svelte"}}""")]
    [InlineData("""{"languages":{".svelte":"csharp"}}""")]
    [InlineData("""{"languages":{".svelte":"webforms-markup"}}""")]
    [InlineData("""{"languages":{".svelte":"unknown"}}""")]
    [InlineData("""{"languages":{".svelte":"msbuild"}}""")]
    public void CFG006_for_a_bad_languages_section(string json)
    {
        Assert.Equal("CFG006", CodeOf(json));
    }

    [Fact]
    public void CFG006_for_more_than_100_entries_but_not_for_100()
    {
        string Many(int n) => "{\"languages\":{" + string.Join(",", Enumerable.Range(0, n).Select(i => $"\".x{i}\":\"lang\"")) + "}}";
        Assert.Equal("CFG006", CodeOf(Many(101)));
        using var t = new Temp();
        Assert.Equal(100, Load(t, Many(100)).Languages.Count);
    }

    [Fact]
    public void Every_built_in_extension_and_language_name_is_rejected()
    {
        foreach (var ext in new[] { ".cs", ".js", ".mjs", ".ts", ".tsx", ".aspx", ".ascx", ".master", ".asax", ".svc", ".razor", ".cshtml", ".xaml", ".csproj" })
            Assert.Equal("CFG006", CodeOf("{\"languages\":{\"" + ext + "\":\"other\"}}"));
        foreach (var lang in new[] { "csharp", "javascript", "typescript", "webforms-markup", "razor", "xaml", "msbuild", "unknown" })
            Assert.Equal("CFG006", CodeOf("{\"languages\":{\".svelte\":\"" + lang + "\"}}"));
    }

    [Fact]
    public void Exception_messages_never_contain_the_repository_path()
    {
        using var t = new Temp();
        t.Write(RepoConfig.FileName, "{");
        var e = Assert.Throws<RepoConfigException>(() => RepoConfig.Load(t.Root));
        Assert.DoesNotContain(t.Root, e.Message);
    }

    // Scan behavior
    [Fact]
    public void Scan_without_a_config_gives_the_same_result_as_before()
    {
        using var t = new Temp();
        t.Write("a/x.cs", "class X{}");
        t.Write("web/app.js", "1;");
        t.Write(".gitignore", "web/\n");
        t.Write("web/ignored.js", "2;");

        var before = RepositoryScanner.Scan(t.Root);
        var viaOptions = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: null));
        var emptyConfig = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: new RepoConfig([], new Dictionary<string, string>())));

        Assert.Equal(before.Files, viaOptions.Files);
        Assert.Equal(before.Diagnostics, viaOptions.Diagnostics);
        Assert.Equal(before.Files, emptyConfig.Files);
        Assert.Equal(before.Diagnostics, emptyConfig.Diagnostics);
    }

    private static RepoConfig Cfg(string[]? ignore = null, Dictionary<string, string>? languages = null) =>
        new(ignore ?? [], languages ?? []);

    private static string[] Paths(Temp t, RepoConfig? c) =>
        RepositoryScanner.Scan(t.Root, new ScanOptions(Config: c)).Files.Select(f => f.Path).ToArray();

    [Fact]
    public void Ignore_by_directory_name_removes_the_directory_at_every_depth()
    {
        using var t = new Temp();
        t.Write("generated/a.cs", "1");
        t.Write("src/generated/b.cs", "1");
        t.Write("src/keep.cs", "1");
        Assert.Equal(["src/keep.cs"], Paths(t, Cfg(["generated"])));
    }

    [Fact]
    public void Ignore_by_name_glob_removes_matching_files()
    {
        using var t = new Temp();
        t.Write("a.min.js", "1");
        t.Write("sub/b.min.js", "1");
        t.Write("sub/b.js", "1");
        Assert.Equal(["sub/b.js"], Paths(t, Cfg(["*.min.js"])));
    }

    [Fact]
    public void Ignore_by_anchored_glob_only_matches_from_the_root()
    {
        using var t = new Temp();
        t.Write("docs/api/a.cs", "1");
        t.Write("docs/api/deep/b.cs", "1");
        t.Write("docs/keep.cs", "1");
        t.Write("x/docs/api/c.cs", "1");
        Assert.Equal(["docs/keep.cs", "x/docs/api/c.cs"], Paths(t, Cfg(["/docs/api/**"])));
    }

    [Fact]
    public void Ignore_by_a_file_path()
    {
        using var t = new Temp();
        t.Write("a/x.cs", "1");
        t.Write("a/y.cs", "1");
        Assert.Equal(["a/y.cs"], Paths(t, Cfg(["a/x.cs"])));
    }

    [Fact]
    public void Config_rules_add_to_the_root_gitignore_rules()
    {
        using var t = new Temp();
        t.Write(".gitignore", "from-git\n");
        t.Write("from-git/a.cs", "1");
        t.Write("from-cfg/a.cs", "1");
        t.Write("keep/a.cs", "1");
        Assert.Equal([".gitignore", "keep/a.cs"], Paths(t, Cfg(["from-cfg"])));
    }

    [Fact]
    public void Languages_map_gives_new_extensions_a_language_and_built_ins_do_not_change()
    {
        using var t = new Temp();
        t.Write("ui/App.svelte", "<template/>");
        t.Write("ui/APP2.SVELTE", "<template/>");
        t.Write("ui/x.cs", "class X{}");
        t.Write("ui/y.txt", "t");
        var files = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: Cfg(languages: new() { [".svelte"] = "svelte" }))).Files
            .ToDictionary(f => f.Path, f => f.Language);

        Assert.Equal("svelte", files["ui/App.svelte"]);
        Assert.Equal("svelte", files["ui/APP2.SVELTE"]);
        Assert.Equal("csharp", files["ui/x.cs"]);
        Assert.Equal("unknown", files["ui/y.txt"]);
    }

    [Fact]
    public void Scan_result_does_not_depend_on_the_order_of_the_config_entries()
    {
        using var t = new Temp();
        for (var i = 0; i < 20; i++) t.Write($"d{i}/f.svelte", "x");
        var rules = Enumerable.Range(0, 20).Select(i => $"d{i}").ToArray();
        var a = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: Cfg(rules, new() { [".svelte"] = "svelte", [".java"] = "java" })));
        var b = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: Cfg(rules.Reverse().ToArray(), new() { [".java"] = "java", [".svelte"] = "svelte" })));
        Assert.Equal(a.Files, b.Files);
        Assert.Equal(a.Diagnostics, b.Diagnostics);
    }

    [Fact]
    public void The_rule_cap_is_shared_between_gitignore_and_config_rules()
    {
        using var t = new Temp();
        t.Write(".gitignore", string.Join("\n", Enumerable.Range(0, GitIgnore.MaxRules - 1).Select(i => $"git{i}")));
        t.Write("cfg-a/x.cs", "1");
        t.Write("cfg-b/x.cs", "1");
        var r = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: Cfg(["cfg-a", "cfg-b"])));

        // Sorted order: cfg-a fits (rule 1000), cfg-b hits the cap.
        Assert.DoesNotContain(r.Files, f => f.Path.StartsWith("cfg-a/"));
        Assert.Contains(r.Files, f => f.Path == "cfg-b/x.cs");
        var d = Assert.Single(r.Diagnostics, d => d.Code == ScannerTexts.CodeGitIgnoreRuleCap);
        Assert.Equal(RepoConfig.FileName, d.Span!.FilePath);
        Assert.Contains(RepoConfig.FileName, d.Message);
        Assert.DoesNotContain(".gitignore", d.Message);
    }

    [Fact]
    public void Gitignore_cap_diagnostic_keeps_its_gitignore_label()
    {
        using var t = new Temp();
        t.Write(".gitignore", string.Join("\n", Enumerable.Range(0, GitIgnore.MaxRules + 5).Select(i => $"git{i}")));
        var d = Assert.Single(RepositoryScanner.Scan(t.Root).Diagnostics, d => d.Code == ScannerTexts.CodeGitIgnoreRuleCap);
        Assert.Equal(".gitignore", d.Span!.FilePath);
        Assert.Equal(ScannerTexts.GitIgnoreRuleCap, d.Message);
    }

    [Fact]
    public void A_config_written_into_a_copy_of_the_web_js_fixture_changes_the_scan()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "fixtures", "web-js"))) dir = dir.Parent;
        Assert.NotNull(dir);
        using var t = new Temp();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(dir.FullName, "fixtures", "web-js"), "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(t.Root, Path.GetRelativePath(Path.Combine(dir.FullName, "fixtures", "web-js"), f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
        var before = RepositoryScanner.Scan(t.Root).Files;
        Assert.Contains(before, f => f.Path.StartsWith("web/"));

        t.Write(RepoConfig.FileName, """{"ignore":["web"],"languages":{".svelte":"svelte"}}""");
        var after = RepositoryScanner.Scan(t.Root, new ScanOptions(Config: RepoConfig.Load(t.Root))).Files;

        Assert.DoesNotContain(after, f => f.Path.StartsWith("web/"));
        Assert.Contains(after, f => f.Path == RepoConfig.FileName);
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-repocfg-").FullName;

        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content, new UTF8Encoding(false));
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
