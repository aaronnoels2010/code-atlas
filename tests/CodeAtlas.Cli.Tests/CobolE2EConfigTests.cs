using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>`.codeatlas.json` errors for `analyzers.cobol` and for the `analyzers` shape, through the real CLI: exit 2, the key named, nothing written.</summary>
public class CobolE2EConfigTests
{
    private const string Program = "       IDENTIFICATION DIVISION.\n       PROGRAM-ID. P1.\n       PROCEDURE DIVISION.\n       A-PARA.\n           GOBACK.\n";

    private static async Task<(int Code, string Out, string Err, string Snap)> ScanConfig(string config)
    {
        var repo = CobolE2ESupport.Repo(config, ("p1.cbl", Program), ("other.txt", "x"));
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run("scan", repo, "--out", snap);
        return (r.Code, r.Out, r.Err, snap);
    }

    [Theory]
    [InlineData("""{"analyzers":{"cobol":{"bogusKey":1}}}""", "bogusKey")]
    [InlineData("""{"analyzers":{"cobol":{"tabStop":"eight"}}}""", "tabStop")]
    [InlineData("""{"analyzers":{"cobol":{"sourceFormat":7}}}""", "sourceFormat")]
    [InlineData("""{"analyzers":{"cobol":{"extensions":"cbl"}}}""", "extensions")]
    [InlineData("""{"analyzers":{"cobol":{"dialect":"cobol-99"}}}""", "dialect")]
    [InlineData("""{"analyzers":{"cobol":{"fixed":{"indicatorColumn":12,"areaAEnd":11}}}}""", "indicatorColumn")]
    [InlineData("""{"analyzers":{"cobol":{"fixed":{"sequenceArea":9,"indicatorColumn":7}}}}""", "sequenceArea")]
    [InlineData("""{"analyzers":{"cobol":{"tabStop":99}}}""", "tabStop")]
    [InlineData("""{"analyzers":{"cobol":{"overrides":[{"paths":[""],"sourceFormat":"fixed"}]}}}""", "overrides")]
    [InlineData("""{"analyzers":{"cobol":{"overrides":[{"paths":["/"],"sourceFormat":"fixed"}]}}}""", "overrides")]
    [InlineData("""{"analyzers":{"cobol":{"overrides":[{"sourceFormat":"fixed"}]}}}""", "paths")]
    public async Task A_bad_cobol_section_is_CFG008_exit_2_naming_the_key_and_writes_nothing(string config, string key)
    {
        var r = await ScanConfig(config);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG008", r.Err);
        Assert.Contains("analyzers.cobol", r.Err);
        Assert.Contains(key, r.Err);
        Assert.DoesNotContain("CFG007", r.Err);
        Assert.Equal("", r.Out);
        Assert.False(Directory.Exists(r.Snap), "a snapshot was written");
        Assert.DoesNotContain(Path.GetTempPath(), r.Err);   // no absolute path in the message
    }

    [Theory]
    [InlineData("""{"analyzers":["cobol"]}""")]
    [InlineData("""{"analyzers":{"Cobol":{}}}""")]
    [InlineData("""{"analyzers":{"cobol":[1]}}""")]
    [InlineData("""{"analyzers":{"cobol":"fixed"}}""")]
    public async Task A_bad_analyzers_shape_is_CFG007_exit_2_and_writes_nothing(string config)
    {
        var r = await ScanConfig(config);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG007", r.Err);
        Assert.DoesNotContain("CFG008", r.Err);
        Assert.Equal("", r.Out);
        Assert.False(Directory.Exists(r.Snap));
    }

    [Fact]
    public async Task A_good_section_scans_with_exit_0()
    {
        var r = await ScanConfig("""{"analyzers":{"cobol":{"dialect":"gnucobol","tabStop":4,"fixed":{"textEnd":80}}}}""");
        Assert.Equal(0, r.Code);
        Assert.True(Directory.Exists(r.Snap));
    }

    [Fact]
    public async Task A_cobol_section_without_any_cobol_file_exits_0_changes_the_id_and_is_not_unknown()
    {
        var none = CobolE2ESupport.Repo(null, ("a.txt", "x"), ("b.md", "# y"));
        var with = CobolE2ESupport.Repo("""{"analyzers":{"cobol":{"tabStop":4}}}""", ("a.txt", "x"), ("b.md", "# y"));
        var other = CobolE2ESupport.Repo("""{"analyzers":{"cobol":{"tabStop":2}}}""", ("a.txt", "x"), ("b.md", "# y"));
        var a = await CobolE2ESupport.Scan(none);
        var b = await CobolE2ESupport.Scan(with);
        var c = await CobolE2ESupport.Scan(other);
        Assert.Equal(0, a.Code);
        Assert.Equal(0, b.Code);
        Assert.Equal(0, c.Code);
        Assert.NotEqual(a.Id, b.Id);      // the section is in the config hash
        Assert.NotEqual(b.Id, c.Id);
        Assert.DoesNotContain(b.Graph.Diagnostics, d => d.Code == "scan.config-unknown-analyzer");
        Assert.Empty(b.Graph.Diagnostics);
        Assert.False(b.Manifest.AnalyzerVersions.ContainsKey("cobol"));   // CanAnalyze is false: the analyzer version is not in the manifest
        Assert.DoesNotContain(b.Graph.Nodes, n => n.Extractor == "cobol");
    }

    [Fact]
    public async Task An_unknown_analyzer_id_still_gets_the_unknown_diagnostic_next_to_the_cobol_section()
    {
        var repo = CobolE2ESupport.Repo("""{"analyzers":{"cobol":{},"no-such":{}}}""", ("a.txt", "x"));
        var s = await CobolE2ESupport.Scan(repo);
        Assert.Equal(0, s.Code);
        var d = Assert.Single(s.Graph.Diagnostics, x => x.Code == "scan.config-unknown-analyzer");
        Assert.Contains("no-such", d.Message);
    }

    [Fact]
    public async Task A_cobol_repo_without_any_config_scans_with_defaults()
    {
        var s = await CobolE2ESupport.Scan(CobolE2ESupport.Repo(null, ("p1.cbl", Program)));
        Assert.Equal(0, s.Code);
        Assert.Contains(s.Graph.Nodes, n => n.Id == "cobol::p1.cbl#P1");
        Assert.Empty(SchemaValidator.Validate(s.Graph));
    }
}
