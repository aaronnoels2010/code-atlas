namespace CodeAtlas.Cli.Tests;

public class ChildProcessDiffTests
{
    [Fact]
    public async Task Child_process_scan_web_js_then_diff_gives_exit_codes_0_and_1()
    {
        var a = Path.Combine(CliHarness.TempDir(), "a");
        var b = Path.Combine(CliHarness.TempDir(), "b");
        var c = Path.Combine(CliHarness.TempDir(), "c");
        var root = CliHarness.CopyOf(CliHarness.WebJsRoot, "w");
        Assert.Equal(0, (await ChildProcess.Run("scan", CliHarness.WebJsRoot, "--out", a)).Code);
        Assert.Equal(0, (await ChildProcess.Run("scan", root, "--out", b)).Code);
        var same = await ChildProcess.Run("diff", a, b);
        Assert.Equal(0, same.Code);
        Assert.Equal("", same.Out);

        var file = Path.Combine(root, "web", "app.js");
        File.WriteAllText(file, File.ReadAllText(file).Replace("fetch(\"/api/missing\")", "fetch(\"/health\")"));
        Assert.Equal(0, (await ChildProcess.Run("scan", root, "--out", c)).Code);
        var changed = await ChildProcess.Run("diff", a, c);
        Assert.Equal(1, changed.Code);
        Assert.Contains("consumes endpoint::GET /health", changed.Out);
        Assert.Equal(2, (await ChildProcess.Run("diff", a)).Code);
    }
}
