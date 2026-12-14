using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation.Tests;

public class WorkerProtocolTests
{
    [Fact]
    public void Order_round_trips()
    {
        var order = Samples.Order();
        var json = WorkerProtocol.WriteOrder(order);
        var back = WorkerProtocol.ReadOrder(new MemoryStream(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(order.RepoRoot, back.RepoRoot);
        Assert.Equal(order.Files, back.Files);
        Assert.Equal(order.Projects[0].SourceFiles, back.Projects[0].SourceFiles);
        Assert.Equal(order.Projects[0].Facets, back.Projects[0].Facets);
        Assert.Equal(order.DiskPaths, back.DiskPaths);
        Assert.Equal(json, WorkerProtocol.WriteOrder(back));
    }

    [Fact]
    public void Order_roots_round_trip_and_are_absent_when_null()
    {
        var order = Samples.Order() with { Roots = new Dictionary<string, string> { ["share"] = "/srv/share" } };
        var json = WorkerProtocol.WriteOrder(order);
        Assert.Equal("/srv/share", Read(json).Roots!["share"]);
        Assert.DoesNotContain("roots", WorkerProtocol.WriteOrder(Samples.Order()), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Order_without_disk_paths_round_trips_null()
    {
        var order = Samples.Order() with { DiskPaths = null };
        var back = WorkerProtocol.ReadOrder(new MemoryStream(Encoding.UTF8.GetBytes(WorkerProtocol.WriteOrder(order))));
        Assert.Null(back.DiskPaths);
    }

    private static readonly Dictionary<string, string> Settings = new() { ["cobol"] = "{\"dialect\":\"gnucobol\",\"t\":\"\u00c4\\\"q\"}", ["other"] = "{}" };

    private static WorkOrder Read(string json) => WorkerProtocol.ReadOrder(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Order_settings_round_trip()
    {
        var order = Samples.Order() with { Settings = Settings };
        var json = WorkerProtocol.WriteOrder(order);
        var back = Read(json);
        Assert.Equal(Settings.OrderBy(kv => kv.Key), back.Settings!.OrderBy(kv => kv.Key));
        Assert.Equal(json, WorkerProtocol.WriteOrder(back));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Settings_are_absent_in_the_message_when_null_or_empty(bool empty)
    {
        var order = Samples.Order() with { Settings = empty ? new Dictionary<string, string>() : null };
        var json = WorkerProtocol.WriteOrder(order);
        Assert.DoesNotContain("settings", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(WorkerProtocol.WriteOrder(Samples.Order()), json);
        Assert.Null(Read(json).Settings);
    }

    [Fact]
    public void An_old_message_without_settings_still_parses()
    {
        var old = "{\"repoRoot\":\"/r\",\"files\":[],\"projects\":[]}";
        var order = Read(old);
        Assert.Equal("/r", order.RepoRoot);
        Assert.Null(order.Settings);
        Assert.Null(order.DiskPaths);
    }

    [Theory]
    [InlineData("\"settings\":[]")]
    [InlineData("\"settings\":\"x\"")]
    [InlineData("\"settings\":{\"a\":1}")]
    [InlineData("\"settings\":{\"a\":null}")]
    public void A_bad_settings_value_is_a_protocol_exception(string field) =>
        Assert.Throws<WorkerProtocolException>(() => Read("{\"repoRoot\":\"/r\",\"files\":[],\"projects\":[]," + field + "}"));

    [Theory]
    [InlineData("")]
    [InlineData("{not json")]
    [InlineData("null")]
    [InlineData("{\"repoRoot\":1}")]
    public void Order_rejects_bad_input(string json) =>
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadOrder(new MemoryStream(Encoding.UTF8.GetBytes(json))));

    [Fact]
    public void Fragment_round_trips()
    {
        var f = Samples.Fragment();
        var text = Samples.Written(f);
        var back = WorkerProtocol.ReadFragment(new StringReader(text), 1 << 20);
        Assert.Equal(f.Nodes.Count, back.Nodes.Count);
        Assert.Equal(f.Edges.Count, back.Edges.Count);
        Assert.Equal(f.Diagnostics, back.Diagnostics);
        Assert.Equal(f.Nodes[0].Span, back.Nodes[0].Span);
        Assert.Equal(f.Nodes[0].Facets, back.Nodes[0].Facets);
        Assert.Equal(f.Edges[0].Confidence, back.Edges[0].Confidence);
        Assert.Equal(text, Samples.Written(back));
    }

    [Fact]
    public void Fragment_ends_with_done_line_and_uses_lf()
    {
        var lines = Samples.Written(Samples.Fragment()).Split('\n');
        Assert.Equal("", lines[^1]);
        Assert.Equal("{\"done\":true,\"nodes\":2,\"edges\":1,\"diagnostics\":1}", lines[^2]);
        Assert.StartsWith("{\"type\":\"node\",\"id\":\"n:a\"", lines[0]);
    }

    [Fact]
    public void Fragment_lines_equal_the_snapshot_canonical_lines()
    {
        var f = Samples.Fragment();
        var graph = new Graph(f.Nodes, f.Edges, f.Diagnostics);
        var dir = Path.Combine(Path.GetTempPath(), "ca-iso-" + Guid.NewGuid().ToString("N"));
        try
        {
            SnapshotWriter.Write(graph, new SnapshotInputs(new Dictionary<string, string>(), "c", null), dir);
            var snapshot = File.ReadAllText(Path.Combine(dir, "graph.jsonl"));
            var wire = string.Join('\n', Samples.Written(new GraphFragment(graph.Nodes, graph.Edges, graph.Diagnostics)).Split('\n').SkipLast(2)) + "\n";
            Assert.Equal(snapshot, wire);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Empty_fragment_round_trips()
    {
        var back = WorkerProtocol.ReadFragment(new StringReader(Samples.Written(new GraphFragment([], [], []))), 1024);
        Assert.Empty(back.Nodes);
        Assert.Empty(back.Edges);
        Assert.Empty(back.Diagnostics);
    }

    [Fact]
    public void Truncated_answer_throws()
    {
        var text = Samples.Written(Samples.Fragment());
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(text[..(text.Length / 2)]), 1 << 20));
    }

    [Fact]
    public void Missing_done_line_throws()
    {
        var lines = Samples.Written(Samples.Fragment()).Split('\n').SkipLast(2);
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(string.Join('\n', lines) + "\n"), 1 << 20));
    }

    [Fact]
    public void Count_mismatch_throws()
    {
        var text = Samples.Written(Samples.Fragment()).Replace("\"nodes\":2", "\"nodes\":3");
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(text), 1 << 20));
    }

    [Fact]
    public void Lines_after_done_throw()
    {
        var text = Samples.Written(Samples.Fragment()) + "{\"type\":\"diagnostic\"}\n";
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(text), 1 << 20));
    }

    [Fact]
    public void Oversize_answer_throws()
    {
        var text = Samples.Written(Samples.Fragment());
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(text), text.Length - 1));
        // exactly at the limit is accepted
        WorkerProtocol.ReadFragment(new StringReader(text), Encoding.UTF8.GetByteCount(text));
    }

    [Fact]
    public void One_endless_line_throws_without_reading_it_all()
    {
        var reader = new EndlessReader();
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(reader, 100_000));
        Assert.True(reader.CharsServed < 10_000_000);
    }

    [Theory]
    [InlineData("garbage\n")]
    [InlineData("{\"type\":\"node\"}\n{\"done\":true,\"nodes\":1,\"edges\":0,\"diagnostics\":0}\n")]
    [InlineData("{\"type\":\"weird\"}\n{\"done\":true,\"nodes\":0,\"edges\":0,\"diagnostics\":0}\n")]
    [InlineData("{\"done\":true,\"nodes\":\"x\",\"edges\":0,\"diagnostics\":0}\n")]
    [InlineData("\u0000\u0001binary\n")]
    [InlineData("")]
    public void Bad_json_throws(string text) =>
        Assert.Throws<WorkerProtocolException>(() => WorkerProtocol.ReadFragment(new StringReader(text), 1 << 20));

    private sealed class EndlessReader : TextReader
    {
        public long CharsServed;
        public override int Read(char[] buffer, int index, int count) { Array.Fill(buffer, 'x', index, count); CharsServed += count; return count; }
        public override int Read(Span<char> buffer) { buffer.Fill('x'); CharsServed += buffer.Length; return buffer.Length; }
        public override int Read() { CharsServed++; return 'x'; }
    }
}
