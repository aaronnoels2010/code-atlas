namespace CodeAtlas.Cli.Tests;

public class CliCommandTests
{
    private const string AddId = "cs:Lib:Lib/Calculator/Add(int,int)";

    [Fact]
    public async Task Scan_prints_only_the_snapshot_id_on_one_line()
    {
        var r = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"));
        Assert.Equal(0, r.Code);
        Assert.Matches("^[0-9a-f]{64}\n$", r.Out);
    }

    [Fact]
    public async Task Callers_prints_tab_separated_lines_with_confidence_symbol_and_location()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("callers", "Lib.Calculator.Add", "--snapshot", dir);
        Assert.Equal(0, r.Code);
        Assert.All(r.OutLines, l => Assert.Matches(@"^(Exact|Heuristic|Unresolved)\t[^\t]+\t[^\t:]+:\d+$", l));
    }

    [Fact]
    public async Task Callees_lists_the_callees_of_a_symbol()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("callees", "Lib.Calculator.Twice", "--snapshot", dir);
        Assert.Equal(0, r.Code);
        Assert.Contains(r.OutLines, l => l.Split('\t')[1] == AddId);
    }

    [Fact]
    public async Task Search_prints_matching_symbol_ids()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("search", "Twice", "--snapshot", dir);
        Assert.Equal(0, r.Code);
        Assert.Contains("cs:Lib:Lib/Calculator/Twice(int)", r.OutLines);
    }

    [Fact]
    public async Task Search_without_match_exits_1()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("search", "NoSuchThingAnywhere", "--snapshot", dir);
        Assert.Equal(1, r.Code);
    }

    [Fact]
    public async Task Callers_of_unknown_symbol_exits_1()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("callers", "Nope.Missing", "--snapshot", dir);
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.NotEqual("", r.Err);
    }

    [Fact]
    public async Task Callers_with_ambiguous_name_prints_candidates_and_exits_2()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("callers", "Add", "--snapshot", dir);
        Assert.Equal(2, r.Code);
        Assert.Contains(AddId, r.Out);
        Assert.Contains("cs:CoreWeb:CoreWeb/Controllers/CalcController/Add(int,int)", r.Out);
    }

    [Fact]
    public async Task Missing_arguments_exit_2()
    {
        Assert.Equal(2, (await CliHarness.Run()).Code);
        Assert.Equal(2, (await CliHarness.Run("scan")).Code);
        Assert.Equal(2, (await CliHarness.Run("scan", "somewhere")).Code);
        Assert.Equal(2, (await CliHarness.Run("callers", "X")).Code);
        Assert.Equal(2, (await CliHarness.Run("search", "--snapshot", "d")).Code);
        Assert.Equal(2, (await CliHarness.Run("mcp")).Code);
        Assert.Equal(2, (await CliHarness.Run("scan", "a", "--out")).Code);
    }

    [Fact]
    public async Task Unknown_command_exits_2_and_writes_usage_to_stderr()
    {
        var r = await CliHarness.Run("frobnicate");
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
        Assert.Contains("frobnicate", r.Err);
    }

    [Fact]
    public async Task Bad_snapshot_directory_exits_1()
    {
        var r = await CliHarness.Run("callers", "X", "--snapshot", Path.Combine(CliHarness.TempDir(), "missing"));
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public async Task Scan_of_missing_repository_exits_1()
    {
        var r = await CliHarness.Run("scan", Path.Combine(CliHarness.TempDir(), "nope"), "--out", CliHarness.TempDir());
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public async Task Scan_without_out_writes_into_the_snapshots_root_under_the_repository_folder_name()
    {
        var root = CliHarness.TempDir();
        var env = new Dictionary<string, string?> { ["CODEATLAS_SNAPSHOTS"] = root };
        var o = new StringWriter { NewLine = "\n" };
        var code = await CliApp.RunAsync(["scan", CliHarness.FixtureRoot], new StringReader(""), o, new StringWriter(), CancellationToken.None, env);
        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(root, "csharp-mixed", "manifest.json")));

        var missingRoot = new Dictionary<string, string?>();
        Assert.Equal(2, await CliApp.RunAsync(["scan", CliHarness.FixtureRoot], new StringReader(""), new StringWriter(), new StringWriter(), CancellationToken.None, missingRoot));
    }

    [Fact]
    public async Task Mcp_command_serves_in_process_and_returns_0_when_input_ends()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var o = new StringWriter { NewLine = "\n" };
        var input = new StringReader("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"tools/list\"}\n");
        var code = await CliApp.RunAsync(["mcp", "--snapshot", dir], input, o, new StringWriter(), CancellationToken.None);
        Assert.Equal(0, code);
        var lines = o.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Single(lines);
        Assert.Contains("search_symbols", lines[0]);
    }
}
