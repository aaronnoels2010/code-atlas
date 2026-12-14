namespace CodeAtlas.Cli.Tests;

public class GraphCommandTests
{
    [Fact]
    public async Task Graph_writes_a_dashboard_file_and_prints_its_path()
    {
        var (id, dir) = await CliHarness.ScanFixture();
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");
        var r = await CliHarness.Run("graph", dir, "--out", outFile);
        Assert.Equal(0, r.Code);
        Assert.Equal(outFile, r.Out.Trim());
        Assert.True(File.Exists(outFile));
        var html = File.ReadAllText(outFile);
        Assert.StartsWith("<!doctype html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(id, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Graph_creates_the_output_directory()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var outFile = Path.Combine(CliHarness.TempDir(), "nested", "deeper", "graph.html");
        var r = await CliHarness.Run("graph", dir, "--out", outFile);
        Assert.Equal(0, r.Code);
        Assert.True(File.Exists(outFile));
    }

    [Fact]
    public async Task Graph_of_missing_snapshot_exits_1_and_writes_nothing()
    {
        var outFile = Path.Combine(CliHarness.TempDir(), "graph.html");
        var r = await CliHarness.Run("graph", Path.Combine(CliHarness.TempDir(), "missing"), "--out", outFile);
        Assert.Equal(1, r.Code);
        Assert.Equal("", r.Out);
        Assert.NotEqual("", r.Err);
        Assert.False(File.Exists(outFile));
    }

    [Fact]
    public async Task Graph_without_out_exits_2()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("graph", dir);
        Assert.Equal(2, r.Code);
        Assert.Contains("--out", r.Err, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Graph_with_an_unwritable_out_exits_1()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var outDir = CliHarness.TempDir();
        var r = await CliHarness.Run("graph", dir, "--out", outDir);
        Assert.Equal(1, r.Code);
        Assert.Contains(outDir, r.Err, StringComparison.Ordinal);
    }
}
