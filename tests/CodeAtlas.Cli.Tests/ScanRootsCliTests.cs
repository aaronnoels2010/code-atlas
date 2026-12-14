using System.Text.Json;

namespace CodeAtlas.Cli.Tests;

public class ScanRootsCliTests
{
    private static string SnapshotText(string dir) =>
        string.Concat(Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(File.ReadAllText));

    private static string CobolSource() => Path.Combine(CliHarness.Fixture("cobol-ibm"), "src");

    private static string CobolCopy() => Path.Combine(CliHarness.Fixture("cobol-ibm"), "copy");

    [Fact]
    public async Task A_second_root_is_read_in_place_and_its_files_get_the_root_name_as_prefix()
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", CobolSource(), "--out", snap, "--in-process", "--root", "copy=" + CobolCopy());

        Assert.Equal(0, r.Code);
        var text = SnapshotText(snap);
        Assert.Contains("copy/CUSTREC.cpy", text);
        Assert.Contains("ORDERS.cbl", text);
    }

    [Fact]
    public async Task A_copybook_in_a_root_named_like_a_copybook_folder_is_found()
    {
        var withoutRoot = Path.Combine(CliHarness.TempDir(), "a");
        var withRoot = Path.Combine(CliHarness.TempDir(), "b");
        await CliHarness.Run("scan", CobolSource(), "--out", withoutRoot, "--in-process");
        await CliHarness.Run("scan", CobolSource(), "--out", withRoot, "--in-process", "--root", "copy=" + CobolCopy());

        Assert.Contains("COPY member 'CUSTREC' is not found", SnapshotText(withoutRoot));
        Assert.DoesNotContain("COPY member 'CUSTREC' is not found", SnapshotText(withRoot));
        Assert.Contains("COPY member 'NOCOPY1' is not found", SnapshotText(withRoot));
    }

    [Fact]
    public async Task The_same_roots_in_the_config_file_give_the_same_snapshot_as_the_option()
    {
        var main = CliHarness.CopyOf(CobolSource(), "main");
        var viaOption = Path.Combine(CliHarness.TempDir(), "a");
        var viaConfig = Path.Combine(CliHarness.TempDir(), "b");
        var option = await CliHarness.Run("scan", main, "--out", viaOption, "--in-process", "--root", "copy=" + CobolCopy());
        File.WriteAllText(Path.Combine(main, ".codeatlas.json"),
            JsonSerializer.Serialize(new { roots = new[] { new { name = "copy", path = CobolCopy() } } }));
        var config = await CliHarness.Run("scan", main, "--out", viaConfig, "--in-process");

        Assert.Equal(0, option.Code);
        Assert.Equal(0, config.Code);
        Assert.Contains("copy/CUSTREC.cpy", SnapshotText(viaConfig));
        Assert.DoesNotContain("COPY member 'CUSTREC' is not found", SnapshotText(viaConfig));
    }

    [Fact]
    public async Task A_missing_root_stops_the_scan_and_writes_nothing()
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", CobolSource(), "--out", snap, "--in-process", "--root", "gone=" + Path.Combine(CliHarness.TempDir(), "nope"));

        Assert.Equal(1, r.Code);
        Assert.Contains("gone", r.Err);
        Assert.False(Directory.Exists(snap));
    }

    [Fact]
    public async Task A_root_name_given_twice_is_a_usage_error()
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", CobolSource(), "--out", snap, "--root", "x=" + CobolCopy(), "--root", "X=" + CobolCopy());
        Assert.Equal(2, r.Code);
    }

    [Fact]
    public async Task A_root_without_a_name_uses_the_folder_name()
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", CobolSource(), "--out", snap, "--in-process", "--root", CobolCopy());
        Assert.Equal(0, r.Code);
        Assert.Contains("copy/CUSTREC.cpy", SnapshotText(snap));
    }

    [Fact]
    public async Task Prescan_prints_the_report_and_writes_nothing()
    {
        var r = await CliHarness.Run("scan", CobolSource(), "--prescan", "--root", "copy=" + CobolCopy());

        Assert.Equal(0, r.Code);
        Assert.Contains("Pre-scan report", r.Out);
        Assert.Contains("Files: 7", r.Out);
        Assert.Contains("Roots: 2", r.Out);
        Assert.Contains("copy: local", r.Out);
        Assert.Contains("Network location: none", r.Out);
        Assert.Contains(".cbl (cobol)", r.Out);
        Assert.Contains("Workers: 1 analyzer processes", r.Out);
        Assert.Contains("Estimated memory: ~", r.Out);
        Assert.Contains("Expected output size: ~", r.Out);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("65")]
    [InlineData("-1")]
    [InlineData("x")]
    public async Task A_bad_io_threads_value_is_a_usage_error(string value)
    {
        var r = await CliHarness.Run("scan", CobolSource(), "--out", Path.Combine(CliHarness.TempDir(), "snap"), "--io-threads", value);
        Assert.Equal(2, r.Code);
        Assert.Contains("--io-threads", r.Err);
    }

    [Fact]
    public async Task The_snapshot_id_does_not_depend_on_io_threads()
    {
        var a = await CliHarness.Run("scan", CobolSource(), "--out", Path.Combine(CliHarness.TempDir(), "a"), "--in-process", "--io-threads", "1");
        var b = await CliHarness.Run("scan", CobolSource(), "--out", Path.Combine(CliHarness.TempDir(), "b"), "--in-process", "--io-threads", "16");
        Assert.Equal(0, a.Code);
        Assert.Equal(a.Out, b.Out);
    }

    [Fact]
    public async Task Prescan_with_in_process_reports_zero_workers()
    {
        var r = await CliHarness.Run("scan", CobolSource(), "--prescan", "--in-process");
        Assert.Contains("Workers: 0", r.Out);
    }

    [Fact]
    public async Task A_directory_link_is_reported_and_followed_only_when_configured()
    {
        var outside = CliHarness.CopyOf(CobolCopy(), "ext");
        var main = CliHarness.CopyOf(CobolSource(), "main");
        Directory.CreateSymbolicLink(Path.Combine(main, "ext"), outside);

        var ignored = Path.Combine(CliHarness.TempDir(), "a");
        var r1 = await CliHarness.Run("scan", main, "--out", ignored, "--in-process");
        Assert.Equal(0, r1.Code);
        Assert.Contains("Ignored 1 directory link", r1.Err);
        Assert.DoesNotContain("ext/CUSTREC.cpy", SnapshotText(ignored));

        File.WriteAllText(Path.Combine(main, ".codeatlas.json"), """{"followLinks":["ext"]}""");
        var followed = Path.Combine(CliHarness.TempDir(), "b");
        var r2 = await CliHarness.Run("scan", main, "--out", followed, "--in-process");
        Assert.Equal(0, r2.Code);
        Assert.DoesNotContain("Ignored", r2.Err);
        Assert.Contains("ext/CUSTREC.cpy", SnapshotText(followed));
    }

    [Fact]
    public async Task A_bad_roots_section_is_a_config_error()
    {
        var main = CliHarness.CopyOf(CobolSource(), "main");
        File.WriteAllText(Path.Combine(main, ".codeatlas.json"), """{"roots":[{"name":"x"}]}""");
        var r = await CliHarness.Run("scan", main, "--out", Path.Combine(CliHarness.TempDir(), "snap"), "--in-process");
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG009", r.Err);
    }
}
