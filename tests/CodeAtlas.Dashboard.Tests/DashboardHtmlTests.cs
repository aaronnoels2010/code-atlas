using System.Text.Json;
using System.Text.RegularExpressions;
using CodeAtlas.Core;
using CodeAtlas.Dashboard;

namespace CodeAtlas.Dashboard.Tests;

public partial class DashboardHtmlTests
{
    private const string SnapshotId = "42b851b7c0ffee1234567890abcdef00112233445566778899aabbccddeeffec59";

    [GeneratedRegex("""<script type="application/json" id="snapshot-data">(.*?)</script>""", RegexOptions.Singleline)]
    private static partial Regex PayloadElement();

    private static Graph SampleGraph() => new(
        [
            new Node("cs:Lib:Lib/Calculator/Add(int,int)", NodeKinds.Callable, "Add(int, int)",
                new SourceSpan("src/Calculator.cs", 12, 5, 12, 30), "csharp-roslyn", "1.0.0",
                new Dictionary<string, string> { ["dotnet.kind"] = "method", ["core.test"] = "false" }),
            new Node("file:src/Calculator.cs", NodeKinds.File, "Calculator.cs",
                new SourceSpan("src/Calculator.cs", 1, 1, 40, 2), "csharp-roslyn", "1.0.0", new Dictionary<string, string>()),
        ],
        [
            new Edge("cs:Lib:Lib/Calculator/Add(int,int)", "file:src/Calculator.cs", EdgeKinds.Calls,
                new SourceSpan("src/Calculator.cs", 15, 9, 15, 22), "csharp-roslyn", Confidence.Heuristic,
                new Dictionary<string, string> { ["http.route"] = "/api/add" }),
        ],
        [
            new Diagnostic("csharp.parse-timeout", "The file took too long.", new SourceSpan("src/Calculator.cs", 3, 1, 3, 2), "csharp-roslyn"),
        ]);

    private static SnapshotManifest SampleManifest(int nodes = 2, int edges = 1) => new(
        new SnapshotId(SnapshotId), "ucg/1",
        new SortedDictionary<string, string>(StringComparer.Ordinal) { ["csharp-roslyn"] = "1.0.0" },
        "config-hash", null, nodes, edges);

    private static JsonElement Payload(string html)
    {
        var match = PayloadElement().Match(html);
        Assert.True(match.Success, "the payload script element is missing");
        using var doc = JsonDocument.Parse(match.Groups[1].Value);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Render_writes_one_self_contained_page_with_the_payload()
    {
        var html = DashboardHtml.Render(SampleGraph(), SampleManifest());
        Assert.StartsWith("<!doctype html>", html, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("</html>", html, StringComparison.Ordinal);
        Assert.DoesNotContain(DashboardHtml.DataToken, html, StringComparison.Ordinal);
        Assert.Contains("""<script type="application/json" id="snapshot-data">""", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Payload_carries_the_manifest_and_the_counts()
    {
        var p = Payload(DashboardHtml.Render(SampleGraph(), SampleManifest()));
        Assert.Equal(SnapshotId, p.GetProperty("snapshotId").GetString());
        Assert.Equal("ucg/1", p.GetProperty("schema").GetString());
        Assert.Equal(JsonValueKind.Null, p.GetProperty("commit").ValueKind);
        Assert.Equal(2, p.GetProperty("nodeCount").GetInt32());
        Assert.Equal(1, p.GetProperty("edgeCount").GetInt32());
        Assert.Equal(1, p.GetProperty("diagnosticCount").GetInt32());
        Assert.Equal(2, p.GetProperty("nodes").GetArrayLength());
        Assert.Equal(1, p.GetProperty("edges").GetArrayLength());
        Assert.Equal(1, p.GetProperty("diagnostics").GetArrayLength());
    }

    [Fact]
    public void Nodes_carry_kind_name_span_extractor_and_sorted_facets()
    {
        var p = Payload(DashboardHtml.Render(SampleGraph(), SampleManifest()));
        var node = p.GetProperty("nodes")[0];
        Assert.Equal("cs:Lib:Lib/Calculator/Add(int,int)", node.GetProperty("id").GetString());
        Assert.Equal("callable", node.GetProperty("kind").GetString());
        Assert.Equal("Add(int, int)", node.GetProperty("name").GetString());
        Assert.Equal("src/Calculator.cs", node.GetProperty("span").GetProperty("file").GetString());
        Assert.Equal(12, node.GetProperty("span").GetProperty("line").GetInt32());
        Assert.Equal("csharp-roslyn", node.GetProperty("extractor").GetString());
        var facets = node.GetProperty("facets").EnumerateObject().Select(x => x.Name).ToList();
        Assert.Equal(new[] { "core.test", "dotnet.kind" }, facets); // ordinal order
    }

    [Fact]
    public void Edges_carry_a_lowercase_confidence_and_facets()
    {
        var p = Payload(DashboardHtml.Render(SampleGraph(), SampleManifest()));
        var edge = p.GetProperty("edges")[0];
        Assert.Equal("cs:Lib:Lib/Calculator/Add(int,int)", edge.GetProperty("from").GetString());
        Assert.Equal("file:src/Calculator.cs", edge.GetProperty("to").GetString());
        Assert.Equal("calls", edge.GetProperty("kind").GetString());
        Assert.Equal("heuristic", edge.GetProperty("confidence").GetString());
        Assert.Equal("/api/add", edge.GetProperty("facets").GetProperty("http.route").GetString());
    }

    [Fact]
    public void Diagnostics_carry_code_message_span_and_extractor()
    {
        var p = Payload(DashboardHtml.Render(SampleGraph(), SampleManifest()));
        var d = p.GetProperty("diagnostics")[0];
        Assert.Equal("csharp.parse-timeout", d.GetProperty("code").GetString());
        Assert.Equal("The file took too long.", d.GetProperty("message").GetString());
        Assert.Equal(3, d.GetProperty("span").GetProperty("line").GetInt32());
        Assert.Equal("csharp-roslyn", d.GetProperty("extractor").GetString());
    }

    [Fact]
    public void Repo_text_cannot_close_the_payload_element()
    {
        var hostile = "</script><script>alert(1)</script>";
        var graph = new Graph(
            [new Node("x", NodeKinds.Callable, hostile, null, "a", "1", new Dictionary<string, string>())], [], []);
        var html = DashboardHtml.Render(graph, SampleManifest(1, 0));
        Assert.DoesNotContain(hostile, html, StringComparison.Ordinal);
        Assert.DoesNotContain("</script><script>alert(1)", html, StringComparison.Ordinal);
        Assert.Contains("\\u003C/script", html, StringComparison.Ordinal);
        Assert.Equal(hostile, Payload(html).GetProperty("nodes")[0].GetProperty("name").GetString());
    }

    [Fact]
    public void Render_is_deterministic()
    {
        var graph = SampleGraph();
        var manifest = SampleManifest();
        Assert.Equal(DashboardHtml.Render(graph, manifest), DashboardHtml.Render(graph, manifest));
    }

    [Fact]
    public void Entry_points_come_from_the_core_flow_rule()
    {
        var endpoint = new Node("endpoint:GET /api/add", NodeKinds.Endpoint, "GET /api/add", null, "csharp-roslyn", "1", new Dictionary<string, string>());
        var handler = new Node("cs:Lib:Add(int,int)", NodeKinds.Callable, "Add(int, int)", null, "csharp-roslyn", "1", new Dictionary<string, string>());
        var graph = new Graph([endpoint, handler],
            [new Edge(handler.Id, endpoint.Id, EdgeKinds.Exposes, null, "csharp-roslyn", Confidence.Exact, new Dictionary<string, string>())], []);
        var p = Payload(DashboardHtml.Render(graph, SampleManifest(2, 1)));
        Assert.Equal(new[] { endpoint.Id }, p.GetProperty("entryPoints").EnumerateArray().Select(x => x.GetString()).ToArray());
    }

    [Fact]
    public void Empty_graph_renders()
    {
        var p = Payload(DashboardHtml.Render(new Graph([], [], []), SampleManifest(0, 0)));
        Assert.Equal(0, p.GetProperty("nodes").GetArrayLength());
        Assert.Equal(0, p.GetProperty("edges").GetArrayLength());
        Assert.Equal(0, p.GetProperty("diagnostics").GetArrayLength());
    }
}
