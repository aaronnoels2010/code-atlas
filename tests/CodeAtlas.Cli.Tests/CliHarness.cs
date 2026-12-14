using CodeAtlas.Cli;

namespace CodeAtlas.Cli.Tests;

internal sealed record CliResult(int Code, string Out, string Err)
{
    public string[] OutLines => Out.Split('\n', StringSplitOptions.RemoveEmptyEntries);
}

internal static class CliHarness
{
    public static async Task<CliResult> Run(params string[] args)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var code = await CliApp.RunAsync(args, new StringReader(""), o, e, CancellationToken.None);
        return new CliResult(code, o.ToString(), e.ToString());
    }

    public static string FixtureRoot { get; } = Find("fixtures/csharp-mixed");
    public static string WebJsRoot { get; } = Find("fixtures/web-js");

    public static string Fixture(string name) => Find("fixtures/" + name);

    /// <summary>Copies a fixture into a fresh temp directory (never edit the fixture itself).</summary>
    public static string CopyOf(string fixtureRoot, string name)
    {
        var copy = Path.Combine(TempDir(), name);
        CopyDirectory(fixtureRoot, copy);
        return copy;
    }

    private static string Find(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException(relative + " not found above " + AppContext.BaseDirectory);
    }

    public static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "codeatlas-cli-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    public static async Task<(string Id, string Dir)> ScanFixture(string? root = null)
    {
        var dir = Path.Combine(TempDir(), "snap");
        var r = await Run("scan", root ?? FixtureRoot, "--out", dir);
        Assert.Equal(0, r.Code);
        return (r.Out.Trim(), dir);
    }

    public static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.GetFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.GetDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
