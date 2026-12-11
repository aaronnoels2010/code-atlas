using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class SchemaVersionTests
{
    [Fact]
    public void Kind_sets_contain_every_kind()
    {
        foreach (var k in new[] { "repository", "project", "file", "namespace", "type", "callable", "field", "property", "external", "endpoint", "callsite" })
            Assert.Contains(k, NodeKinds.All);
        foreach (var k in new[] { "contains", "declares", "inherits", "implements", "calls", "references", "depends_on", "code_behind", "handles_event", "exposes", "consumes" })
            Assert.Contains(k, EdgeKinds.All);
        Assert.Equal(11, NodeKinds.All.Count);
        Assert.Equal(11, EdgeKinds.All.Count);
        Assert.DoesNotContain("Callable", NodeKinds.All);
    }

    [Fact]
    public void Reader_rejects_ucg0_and_names_both_versions()
    {
        using var d = new TempDir();
        SnapshotWriter.Write(Build(Sample1()), Inputs(), d.Path);
        var mp = Path.Combine(d.Path, "manifest.json");
        File.WriteAllText(mp, File.ReadAllText(mp).Replace("\"ucg/1\"", "\"ucg/0\""));
        var e = Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));
        Assert.Contains("ucg/0", e.Message);
        Assert.Contains("ucg/1", e.Message);
    }

    [Fact]
    public void Reader_names_both_versions_for_old_manifest_without_diagnosticCount()
    {
        using var d = new TempDir();
        File.WriteAllText(Path.Combine(d.Path, "manifest.json"), "{\"snapshotId\":\"x\",\"schema\":\"ucg/0\"}");
        File.WriteAllText(Path.Combine(d.Path, "graph.jsonl"), "");
        var e = Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));
        Assert.Equal("Unsupported snapshot schema 'ucg/0'. Expected 'ucg/1'.", e.Message);
    }

    [Fact]
    public void Reader_checks_schema_before_other_manifest_fields()
    {
        using var d = new TempDir();
        File.WriteAllText(Path.Combine(d.Path, "manifest.json"), "{\"schema\":\"ucg/9\"}");
        File.WriteAllText(Path.Combine(d.Path, "graph.jsonl"), "");
        var e = Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));
        Assert.Equal("Unsupported snapshot schema 'ucg/9'. Expected 'ucg/1'.", e.Message);
    }
}
