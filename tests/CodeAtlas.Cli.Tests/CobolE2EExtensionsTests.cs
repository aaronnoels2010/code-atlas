using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>The `extensions` setting of `analyzers.cobol` decides which files the analyzer is asked for, also when the repo has no built-in COBOL file.</summary>
public class CobolE2EExtensionsTests
{
    private const string Program = "       IDENTIFICATION DIVISION.\n       PROGRAM-ID. H2.\n       PROCEDURE DIVISION.\n       A-PARA.\n           GOBACK.\n";
    private const string Custom = """{"analyzers":{"cobol":{"sourceFormat":"fixed","extensions":[".xyz"]}}}""";

    [Fact]
    public async Task A_repo_with_only_a_custom_extension_file_gets_its_cobol_facts_isolated_and_in_process()
    {
        var repo = CobolE2ESupport.Repo(Custom, ("prog.xyz", Program));
        var run = await CobolE2ESupport.Scan(repo);
        var inproc = await CobolE2ESupport.Scan(repo, inProcess: true);
        Assert.Equal(0, run.Code);
        Assert.Equal(0, inproc.Code);
        Assert.Contains(run.CobolNodes, n => n.Id == "cobol::prog.xyz#H2");
        Assert.Contains(run.CobolNodes, n => n.Id == "cobol::prog.xyz#H2/P:A-PARA");
        Assert.Equal(run.Id, inproc.Id);
        Assert.Equal("0.1.0", run.Manifest.AnalyzerVersions["cobol"]);
    }

    [Fact]
    public async Task The_same_repo_without_the_config_gives_no_cobol_facts_and_no_analyzer_version()
    {
        var repo = CobolE2ESupport.Repo(null, ("prog.xyz", Program));
        var run = await CobolE2ESupport.Scan(repo);
        Assert.Equal(0, run.Code);
        Assert.Empty(run.CobolNodes);
        Assert.Empty(run.CobolEdges);
        Assert.False(run.Manifest.AnalyzerVersions.ContainsKey("cobol"));
    }

    [Fact]
    public async Task An_extensions_list_without_cbl_makes_a_cbl_file_be_ignored()
    {
        var repo = CobolE2ESupport.Repo(Custom, ("prog.cbl", Program));
        var run = await CobolE2ESupport.Scan(repo);
        Assert.Equal(0, run.Code);
        Assert.Empty(run.CobolNodes);
        Assert.False(run.Manifest.AnalyzerVersions.ContainsKey("cobol"));
    }
}
