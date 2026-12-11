using System.Text;
using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class SnapshotTests
{
    private static SnapshotId Write(Graph g, SnapshotInputs i, TempDir d) => SnapshotWriter.Write(g, i, d.Path);

    [Fact]
    public void Fragment_order_does_not_change_bytes_or_id()
    {
        using var d1 = new TempDir();
        using var d2 = new TempDir();
        var id1 = Write(Build(Sample1(), Sample2()), Inputs(), d1);
        var id2 = Write(Build(Sample2(), Sample1()), Inputs(), d2);
        Assert.Equal(id1, id2);
        Assert.Equal(File.ReadAllBytes(Path.Combine(d1.Path, "graph.jsonl")), File.ReadAllBytes(Path.Combine(d2.Path, "graph.jsonl")));
    }

    [Fact]
    public void Same_graph_in_two_directories_gives_same_id()
    {
        using var d1 = new TempDir();
        using var d2 = new TempDir();
        Assert.Equal(Write(Build(Sample1()), Inputs(), d1), Write(Build(Sample1()), Inputs(), d2));
    }

    [Fact]
    public void Analyzer_version_changes_id()
    {
        using var d1 = new TempDir();
        using var d2 = new TempDir();
        Assert.NotEqual(Write(Build(Sample1()), Inputs("1.0"), d1), Write(Build(Sample1()), Inputs("1.1"), d2));
    }

    [Fact]
    public void Config_hash_changes_id()
    {
        using var d1 = new TempDir();
        using var d2 = new TempDir();
        Assert.NotEqual(Write(Build(Sample1()), Inputs(config: "a"), d1), Write(Build(Sample1()), Inputs(config: "b"), d2));
    }

    [Fact]
    public void Commit_sha_does_not_change_id()
    {
        using var d1 = new TempDir();
        using var d2 = new TempDir();
        Assert.Equal(Write(Build(Sample1()), Inputs(sha: "aaa"), d1), Write(Build(Sample1()), Inputs(sha: null), d2));
    }

    [Fact]
    public void Graph_jsonl_is_canonical_utf8_lf_without_bom()
    {
        using var d = new TempDir();
        Write(Build(Sample1(), Sample2()), Inputs(), d);
        var bytes = File.ReadAllBytes(Path.Combine(d.Path, "graph.jsonl"));
        Assert.NotEqual(0xEF, bytes[0]);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.DoesNotContain('\r', text);
        Assert.EndsWith("\n", text);
        var lines = text.TrimEnd('\n').Split('\n');
        Assert.Equal(4 + 3 + 1, lines.Length);
        Assert.StartsWith("{\"type\":\"node\"", lines[0]);
        Assert.Contains("\"facets\":{\"a\":\"2\",\"z\":\"1\"}", text);
    }

    [Fact]
    public void Manifest_has_no_timestamp_and_no_absolute_path()
    {
        using var d = new TempDir();
        var id = Write(Build(Sample1()), Inputs(), d);
        var m = File.ReadAllText(Path.Combine(d.Path, "manifest.json"));
        Assert.DoesNotContain(d.Path, m);
        Assert.DoesNotContain("time", m, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("date", m, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ucg/1", m);
        Assert.Contains(id.Value, m);
        Assert.DoesNotMatch(@"""/|[A-Za-z]:\\", m);
    }

    [Fact]
    public void Reader_round_trips()
    {
        using var d = new TempDir();
        var g = Build(Sample1(), Sample2());
        var id = Write(g, Inputs(), d);
        var (g2, m) = SnapshotReader.Read(d.Path);
        Assert.Equal(id, m.Id);
        Assert.Equal("ucg/1", m.Schema);
        Assert.Equal("abc", m.CommitSha);
        Assert.Equal(g.Nodes.Count, m.NodeCount);
        Assert.Equal(g.Edges.Count, m.EdgeCount);
        Assert.Equal("1.0", m.AnalyzerVersions["csharp-roslyn"]);
        using var d2 = new TempDir();
        Assert.Equal(id, Write(g2, Inputs(), d2));
        Assert.Equal(Confidence.Heuristic, g2.Edges.Single(e => e.From == "cs:L:L/B/Baz()").Confidence);
        Assert.Equal(new SourceSpan("a.cs", 1, 2, 1, 5), g2.Edges.Single(e => e.Span != null).Span);
        Assert.Equal("2", g2.Nodes.Single(n => n.Name == "Foo").Facets["a"]);
    }

    [Fact]
    public void Reader_throws_when_one_byte_of_graph_changes()
    {
        using var d = new TempDir();
        Write(Build(Sample1()), Inputs(), d);
        var p = Path.Combine(d.Path, "graph.jsonl");
        var bytes = File.ReadAllBytes(p);
        var i = Array.IndexOf(bytes, (byte)'F');
        bytes[i] = (byte)'G';
        File.WriteAllBytes(p, bytes);
        Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));
    }

    [Fact]
    public void Reader_throws_on_missing_files()
    {
        using var d = new TempDir();
        Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));
    }
}

public class AtomicWriteTests
{
    [Fact]
    public void Failure_before_manifest_move_keeps_old_manifest_and_leaves_no_temp_files()
    {
        using var d = new TempDir();
        var oldId = SnapshotWriter.Write(TestData.Build(TestData.Sample1()), TestData.Inputs(), d.Path);
        var oldManifest = File.ReadAllText(Path.Combine(d.Path, "manifest.json"));

        Assert.Throws<InvalidOperationException>(() =>
            SnapshotWriter.Write(TestData.Build(TestData.Sample2()), TestData.Inputs(), d.Path,
                () => throw new InvalidOperationException("injected")));

        Assert.Equal(oldManifest, File.ReadAllText(Path.Combine(d.Path, "manifest.json")));
        Assert.Contains(oldId.Value, File.ReadAllText(Path.Combine(d.Path, "manifest.json")));
        Assert.Equal(new[] { "graph.jsonl", "manifest.json" }, Directory.GetFiles(d.Path).Select(f => Path.GetFileName(f)!).Order().ToArray());
    }

    [Fact]
    public void Failure_in_fresh_directory_leaves_no_manifest_and_no_temp_files()
    {
        using var d = new TempDir();
        Assert.Throws<InvalidOperationException>(() =>
            SnapshotWriter.Write(TestData.Build(TestData.Sample1()), TestData.Inputs(), d.Path,
                () => throw new InvalidOperationException("injected")));
        Assert.False(File.Exists(Path.Combine(d.Path, "manifest.json")));
        Assert.DoesNotContain(Directory.GetFiles(d.Path), f => f.EndsWith(".tmp"));
        Assert.Equal(new[] { "graph.jsonl" }, Directory.GetFiles(d.Path).Select(f => Path.GetFileName(f)!).ToArray());
    }
}
