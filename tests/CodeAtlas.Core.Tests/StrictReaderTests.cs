using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class StrictReaderTests
{
    private const string Tail = "\nanalyzers:csharp-roslyn=1.0;webforms-markup=2\nconfig:cfg";

    /// <summary>Writes a valid snapshot, edits graph.jsonl and manifest.json, and re-hashes so the ID check passes.</summary>
    private static void Tamper(TempDir d, Func<string, string> graph, Func<string, string>? manifest = null)
    {
        var gp = Path.Combine(d.Path, "graph.jsonl");
        var mp = Path.Combine(d.Path, "manifest.json");
        var oldGraph = File.ReadAllText(gp);
        var newGraph = graph(oldGraph);
        File.WriteAllBytes(gp, new UTF8Encoding(false).GetBytes(newGraph));
        var id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(newGraph + Tail)));
        var m = File.ReadAllText(mp);
        var oldId = System.Text.RegularExpressions.Regex.Match(m, "\"snapshotId\": \"([0-9a-f]+)\"").Groups[1].Value;
        m = m.Replace(oldId, id);
        File.WriteAllText(mp, manifest is null ? m : manifest(m));
    }

    private static TempDir Fresh()
    {
        var d = new TempDir();
        SnapshotWriter.Write(Build(Sample1(), Sample2()), Inputs(), d.Path);
        return d;
    }

    private static void AssertCorrupt(TempDir d) => Assert.Throws<SnapshotCorruptException>(() => SnapshotReader.Read(d.Path));

    [Fact]
    public void Untouched_snapshot_still_reads()
    {
        using var d = Fresh();
        Tamper(d, g => g);
        SnapshotReader.Read(d.Path);
    }

    [Fact]
    public void Numeric_confidence_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g.Replace("\"confidence\":\"Heuristic\"", "\"confidence\":\"1\""));
        AssertCorrupt(d);
    }

    [Fact]
    public void Unknown_confidence_name_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g.Replace("\"confidence\":\"Heuristic\"", "\"confidence\":\"Bogus\""));
        AssertCorrupt(d);
    }

    [Fact]
    public void Duplicate_facet_key_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g.Replace("\"facets\":{\"a\":\"2\",\"z\":\"1\"}", "\"facets\":{\"a\":\"2\",\"a\":\"3\"}"));
        AssertCorrupt(d);
    }

    [Fact]
    public void Null_id_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g.Replace("\"id\":\"cs:L:L/A/Foo()\"", "\"id\":null"));
        AssertCorrupt(d);
    }

    [Fact]
    public void Wrong_schema_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g, m => m.Replace("\"ucg/1\"", "\"ucg/9\""));
        AssertCorrupt(d);
    }

    [Fact]
    public void Duplicate_node_id_is_rejected()
    {
        using var d = Fresh();
        Tamper(d,
            g => g.Replace("\"id\":\"cs:L:L/B/Baz()\",\"kind\":\"callable\",\"name\":\"Baz\"", "\"id\":\"cs:L:L/A/Foo()\",\"kind\":\"callable\",\"name\":\"Baz\""),
            m => m);
        AssertCorrupt(d);
    }

    [Fact]
    public void Wrong_diagnostic_count_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g, m => m.Replace("\"diagnosticCount\": 1", "\"diagnosticCount\": 2"));
        AssertCorrupt(d);
    }

    [Fact]
    public void Wrong_node_count_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g, m => m.Replace("\"nodeCount\": 4", "\"nodeCount\": 5"));
        AssertCorrupt(d);
    }

    [Fact]
    public void Non_json_line_is_rejected()
    {
        using var d = Fresh();
        Tamper(d, g => g + "not json\n");
        AssertCorrupt(d);
    }
}
