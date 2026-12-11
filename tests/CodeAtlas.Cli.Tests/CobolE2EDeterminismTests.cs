namespace CodeAtlas.Cli.Tests;

/// <summary>The snapshot ID of a COBOL repo is the same on two runs, from a copy in another directory, isolated and `--in-process`.</summary>
public class CobolE2EDeterminismTests
{
    [Theory]
    [InlineData("cobol-ibm")]
    [InlineData("cobol-free")]
    public async Task The_snapshot_id_is_stable(string fixture)
    {
        var root = CobolE2ESupport.Fixture(fixture);
        var first = await CobolE2ESupport.Scan(root);
        var second = await CobolE2ESupport.Scan(root);
        var copy = await CobolE2ESupport.Scan(CliHarness.CopyOf(root, "elsewhere-" + fixture));
        var inProcess = await CobolE2ESupport.Scan(root, inProcess: true);
        var copyInProcess = await CobolE2ESupport.Scan(CliHarness.CopyOf(root, "elsewhere2-" + fixture), inProcess: true);
        Assert.All(new[] { first, second, copy, inProcess, copyInProcess }, s => Assert.True(s.Code == 0, s.Err));
        Assert.Matches("^[0-9a-f]{64}$", first.Id);
        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Id, copy.Id);
        Assert.Equal(first.Id, inProcess.Id);
        Assert.Equal(first.Id, copyInProcess.Id);
        // Same graph bytes, not only the same ID.
        Assert.Equal(File.ReadAllText(Path.Combine(first.SnapshotDir, "graph.jsonl")), File.ReadAllText(Path.Combine(inProcess.SnapshotDir, "graph.jsonl")));
    }

    [Fact]
    public async Task A_child_process_cli_gives_the_same_id_as_the_test_host_scan()
    {
        var root = CobolE2ESupport.Fixture("cobol-free");
        var inHost = await CobolE2ESupport.Scan(root);
        var child = await E2ESupport.RunChild(["scan", root, "--out", Path.Combine(CliHarness.TempDir(), "snap")]);
        Assert.Equal(0, child.Code);
        Assert.Equal(inHost.Id, child.Out.Trim());
    }
}
