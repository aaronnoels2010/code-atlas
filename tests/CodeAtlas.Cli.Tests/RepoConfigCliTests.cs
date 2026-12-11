namespace CodeAtlas.Cli.Tests;

public class RepoConfigCliTests
{
    private const string WebJsAnchor = "38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198";

    private static async Task<(CliResult Result, string Out)> Scan(string? config, params string[] extra)
    {
        var repo = CliHarness.CopyOf(CliHarness.WebJsRoot, "repo");
        if (config is not null) File.WriteAllText(Path.Combine(repo, ".codeatlas.json"), config);
        var outDir = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run(["scan", repo, "--out", outDir, .. extra]);
        return (r, outDir);
    }

    [Fact]
    public async Task No_config_file_gives_the_anchor()
    {
        var (r, _) = await Scan(null, "--in-process");
        Assert.Equal(0, r.Code);
        Assert.Equal(WebJsAnchor, r.Out.Trim());
    }

    [Fact]
    public async Task Empty_config_gives_the_anchor()
    {
        var (r, _) = await Scan("{}", "--in-process");
        Assert.Equal(0, r.Code);
        Assert.Equal(WebJsAnchor, r.Out.Trim());
    }

    [Fact]
    public async Task Empty_sections_give_the_anchor()
    {
        var (r, _) = await Scan("""{"ignore": [], "languages": {}}""", "--in-process");
        Assert.Equal(WebJsAnchor, r.Out.Trim());
    }

    [Theory]
    [InlineData("""{"analyzers": {}}""")]
    [InlineData("""{"ignore": [], "languages": {}, "analyzers": {}}""")]
    public async Task Empty_analyzers_section_gives_the_anchor(string config)
    {
        var (r, _) = await Scan(config, "--in-process");
        Assert.Equal(0, r.Code);
        Assert.Equal(WebJsAnchor, r.Out.Trim());
    }

    [Fact]
    public async Task Ignore_of_web_removes_the_js_call_sites_and_changes_the_id()
    {
        var (r, dir) = await Scan("""{"ignore": ["web"]}""", "--in-process");
        Assert.Equal(0, r.Code);
        Assert.NotEqual(WebJsAnchor, r.Out.Trim());
        var text = string.Concat(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Select(File.ReadAllText));
        Assert.DoesNotContain("web/app.js", text);
    }

    [Fact]
    public async Task Reordered_and_reformatted_config_gives_the_same_id()
    {
        var (a, _) = await Scan("""{"ignore": ["web", "zzz"], "languages": {".svelte": "svelte", ".java": "java"}}""", "--in-process");
        var (b, _) = await Scan("{\n  \"languages\": {\".java\":\"java\",\n \".svelte\":\"svelte\"},\n  \"ignore\": [\"zzz\", \"web\", \"web\"]\n}\n", "--in-process");
        Assert.Equal(0, a.Code);
        Assert.Equal(a.Out, b.Out);
    }

    [Fact]
    public async Task A_different_rule_set_gives_a_different_id()
    {
        var (a, _) = await Scan("""{"ignore": ["web"]}""", "--in-process");
        var (b, _) = await Scan("""{"ignore": ["nothing-here"]}""", "--in-process");
        Assert.Equal(0, b.Code);
        Assert.NotEqual(a.Out, b.Out);
        Assert.NotEqual(WebJsAnchor, b.Out.Trim());
    }

    [Theory]
    [InlineData("--in-process")]
    [InlineData("isolated")]
    public async Task Bad_config_gives_exit_2_the_code_and_no_snapshot(string mode)
    {
        var (r, dir) = mode == "isolated" ? await Scan("""{"bogus": 1}""") : await Scan("""{"bogus": 1}""", mode);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG004", r.Err);
        Assert.Equal("", r.Out);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public async Task A_directory_named_codeatlas_json_gives_cfg001()
    {
        var repo = CliHarness.CopyOf(CliHarness.WebJsRoot, "repo");
        Directory.CreateDirectory(Path.Combine(repo, ".codeatlas.json"));
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", repo, "--out", dir, "--in-process");
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG001", r.Err);
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public async Task Isolated_and_in_process_scans_give_the_same_id_for_a_config_with_a_new_extension()
    {
        var repo = CliHarness.CopyOf(CliHarness.WebJsRoot, "repo");
        File.WriteAllText(Path.Combine(repo, ".codeatlas.json"), """{"languages": {".svelte": "svelte"}, "ignore": ["web"]}""");
        File.WriteAllText(Path.Combine(repo, "Api", "a.svelte"), "<template/>");
        var isolated = await CliHarness.Run("scan", repo, "--out", Path.Combine(CliHarness.TempDir(), "a"));
        var inProcess = await CliHarness.Run("scan", repo, "--out", Path.Combine(CliHarness.TempDir(), "b"), "--in-process");
        Assert.Equal(0, isolated.Code);
        Assert.Equal(0, inProcess.Code);
        Assert.Equal(isolated.Out, inProcess.Out);
        Assert.NotEqual(WebJsAnchor, isolated.Out.Trim());

        // The `languages` section must change the snapshot on its own (the ignore rule alone gives another ID).
        File.WriteAllText(Path.Combine(repo, ".codeatlas.json"), """{"ignore": ["web"]}""");
        var ignoreOnly = await CliHarness.Run("scan", repo, "--out", Path.Combine(CliHarness.TempDir(), "c"));
        Assert.NotEqual(ignoreOnly.Out, isolated.Out);
    }
}
