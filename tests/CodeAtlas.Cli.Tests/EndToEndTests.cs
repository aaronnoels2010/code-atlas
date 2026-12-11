namespace CodeAtlas.Cli.Tests;

public class EndToEndTests
{
    internal static readonly string[] ExpectedCallers =
    [
        "cs:ConsoleApp:Program/<Main>$(string[])",
        "cs:CoreWeb:CoreWeb/Controllers/CalcController/Add(int,int)",
        "cs:Lib:Lib/Calculator/Twice(int)",
        "cs:WebFormsApp:WebFormsApp/_Default/SubmitButton_Click(object,System.EventArgs)",
    ];

    [Fact]
    public async Task Scanning_twice_gives_the_same_id()
    {
        var a = await CliHarness.ScanFixture();
        var b = await CliHarness.ScanFixture();
        Assert.NotEqual(a.Dir, b.Dir);
        Assert.Equal(a.Id, b.Id);
    }

    [Fact]
    public async Task Scanning_a_copy_in_another_path_gives_the_same_id()
    {
        var original = await CliHarness.ScanFixture();
        var copyRoot = Path.Combine(CliHarness.TempDir(), "elsewhere", "csharp-mixed-copy");
        CliHarness.CopyDirectory(CliHarness.FixtureRoot, copyRoot);
        var copy = await CliHarness.ScanFixture(copyRoot);
        Assert.Equal(original.Id, copy.Id);
    }

    [Fact]
    public async Task Callers_of_Calculator_Add_are_exactly_the_four_expected_symbols()
    {
        var (_, dir) = await CliHarness.ScanFixture();
        var r = await CliHarness.Run("callers", "Lib.Calculator.Add", "--snapshot", dir);
        Assert.Equal(0, r.Code);
        var rows = r.OutLines.Select(l => l.Split('\t')).ToList();
        Assert.Equal(4, rows.Count);
        Assert.Equal(ExpectedCallers, rows.Select(c => c[1]).ToArray());
        Assert.Equal("Heuristic", rows.Single(c => c[1].Contains("CalcController"))[0]);
        Assert.Equal("Exact", rows.Single(c => c[1].Contains("Twice"))[0]);
    }
}
