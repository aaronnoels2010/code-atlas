using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class GraphRepairTests
{
    private static readonly SourceSpan Ok = new("a/b.cs", 1, 1, 2, 3);

    private static Node Nd(string id = "a", string kind = NodeKinds.Callable, string name = "n", SourceSpan? span = null,
        string extractor = "t", params (string, string)[] facets) =>
        new(id, kind, name, span, extractor, "1", facets.ToDictionary(f => f.Item1, f => f.Item2));

    private static Edge Ed(string from = "a", string to = "b", string kind = EdgeKinds.Calls, SourceSpan? span = null,
        Confidence c = Confidence.Exact, string extractor = "t", params (string, string)[] facets) =>
        new(from, to, kind, span, extractor, c, facets.ToDictionary(f => f.Item1, f => f.Item2));

    private static Graph G(IEnumerable<Node>? n = null, IEnumerable<Edge>? e = null, IEnumerable<Diagnostic>? d = null) =>
        new(n ?? [], e ?? [], d ?? []);

    private static (Graph Graph, IReadOnlyList<RepairNote> Notes) R(Graph g)
    {
        var r = GraphRepair.Repair(g);
        Assert.Empty(SchemaValidator.Validate(r.Graph));
        return r;
    }

    [Fact]
    public void Valid_graph_is_unchanged_without_notes()
    {
        var g = G([Nd("a", span: Ok, facets: ("core.x", "1")), Nd("b")], [Ed(span: Ok)], [new Diagnostic("X", "m", Ok, "t")]);
        var (r, notes) = R(g);
        Assert.Empty(notes);
        Assert.Same(g, r);
    }

    [Theory]
    [InlineData("", "n", "t", NodeKinds.Callable, "UCG008")]
    [InlineData("a", "  ", "t", NodeKinds.Callable, "UCG008")]
    [InlineData("a", "n", "", NodeKinds.Callable, "UCG008")]
    [InlineData("a", "n", "t", "", "UCG008")]
    [InlineData("a", "n", "t", "Callable", "UCG003")]
    [InlineData("file::/abs.cs", "n", "t", NodeKinds.File, "UCG005")]
    [InlineData("proj::a/../b.csproj", "n", "t", NodeKinds.Project, "UCG005")]
    public void Node_with_a_fatal_defect_is_dropped(string id, string name, string extractor, string kind, string code)
    {
        var (g, notes) = R(G([Nd(id, kind, name, extractor: extractor), Nd("keep")]));
        Assert.Equal(["keep"], g.Nodes.Select(x => x.Id));
        var n = Assert.Single(notes);
        Assert.Equal(("element-dropped", code, id), (n.Kind, n.Code, n.Subject));
    }

    [Fact]
    public void Edge_with_a_fatal_defect_is_dropped()
    {
        var nodes = new[] { Nd("a"), Nd("b") };
        foreach (var (edge, code) in new[]
        {
            (Ed(kind: "uses"), "UCG004"), (Ed(kind: ""), "UCG008"), (Ed(extractor: " "), "UCG008"), (Ed(c: (Confidence)7), "UCG009"),
        })
        {
            var (g, notes) = R(G(nodes, [edge, Ed()]));
            Assert.Single(g.Edges);
            var n = Assert.Single(notes);
            Assert.Equal(("element-dropped", code), (n.Kind, n.Code));
        }
    }

    [Fact]
    public void Dangling_edge_is_dropped_with_one_note()
    {
        var (g, notes) = R(G([Nd("a")], [Ed("a", "missing"), Ed("gone", "alsogone")]));
        Assert.Empty(g.Edges);
        Assert.Equal(2, notes.Count);
        Assert.All(notes, n => Assert.Equal(("dangling-edge", "UCG002"), (n.Kind, n.Code)));
    }

    [Fact]
    public void Edge_of_a_dropped_node_is_dangling()
    {
        var (g, notes) = R(G([Nd("a"), Nd("b", kind: "bogus")], [Ed("a", "b")]));
        Assert.Empty(g.Edges);
        Assert.Equal([("dangling-edge", "UCG002"), ("element-dropped", "UCG003")], notes.Select(n => (n.Kind, n.Code)).OrderBy(x => x.Item1).ToArray());
    }

    [Fact]
    public void Duplicate_node_id_keeps_one_node()
    {
        var (g, notes) = R(G([Nd("a", name: "one"), Nd("a", name: "two")]));
        Assert.Single(g.Nodes);
        var n = Assert.Single(notes);
        Assert.Equal("UCG001", n.Code);
    }

    public static IEnumerable<object[]> BadSpans() =>
    [
        [new SourceSpan("/abs.cs", 1, 1, 1, 2), "UCG005"],
        [new SourceSpan("a/../b.cs", 1, 1, 1, 2), "UCG005"],
        [new SourceSpan("a.cs", 0, 1, 1, 2), "UCG006"],
        [new SourceSpan("a.cs", 3, 1, 2, 2), "UCG006"],
        [new SourceSpan("a.cs", 2, 5, 2, 2), "UCG006"],
    ];

    [Theory, MemberData(nameof(BadSpans))]
    public void Bad_span_is_nulled_on_node_edge_and_diagnostic(SourceSpan span, string code)
    {
        var (g, notes) = R(G([Nd("a", span: span), Nd("b")], [Ed(span: span)], [new Diagnostic("X", "m", span, "t")]));
        Assert.Null(Assert.Single(g.Nodes, x => x.Id == "a").Span);
        Assert.Null(Assert.Single(g.Edges).Span);
        Assert.Null(Assert.Single(g.Diagnostics).Span);
        Assert.Equal(3, notes.Count);
        Assert.All(notes, n => Assert.Equal(("element-repaired", code), (n.Kind, n.Code)));
    }

    [Fact]
    public void Bad_facet_key_is_removed_and_good_facets_stay()
    {
        var (g, notes) = R(G([Nd("a", facets: [("core.ok", "1"), ("bad", "2")]), Nd("b")], [Ed(facets: [("x.y", "1"), ("Bad.k", "2")])]));
        Assert.Equal(["core.ok"], g.Nodes.Single(x => x.Id == "a").Facets.Keys);
        Assert.Equal(["x.y"], g.Edges.Single().Facets.Keys);
        Assert.Equal(2, notes.Count);
        Assert.All(notes, n => Assert.Equal(("element-repaired", "UCG007"), (n.Kind, n.Code)));
    }

    [Theory]
    [InlineData("", "m", "t")]
    [InlineData("X", "", "t")]
    [InlineData("X", "m", " ")]
    public void Diagnostic_with_an_empty_field_is_dropped(string code, string message, string extractor)
    {
        var (g, notes) = R(G(d: [new Diagnostic(code, message, null, extractor), new Diagnostic("Y", "m", null, "t")]));
        Assert.Equal(["Y"], g.Diagnostics.Select(d => d.Code));
        var n = Assert.Single(notes);
        Assert.Equal(("element-dropped", "UCG008"), (n.Kind, n.Code));
    }

    [Theory]
    [InlineData("", "m", "t")]
    [InlineData(" ", "m", "t")]
    [InlineData("X", "", "t")]
    [InlineData("X", "  ", "t")]
    public void Validator_reports_UCG008_for_a_diagnostic_with_empty_code_or_message_and_repair_drops_it(string code, string message, string extractor)
    {
        var g = G(d: [new Diagnostic(code, message, null, extractor)]);
        Assert.Equal(["UCG008"], SchemaValidator.Validate(g).Select(i => i.Code));
        var (r, notes) = R(g);
        Assert.Empty(r.Diagnostics);
        Assert.Equal("UCG008", Assert.Single(notes).Code);
    }

    [Fact]
    public void Two_problems_on_one_element_give_two_notes()
    {
        var (g, notes) = R(G([Nd("a", span: new SourceSpan("/x", 0, 1, 1, 1), facets: [("bad", "1")])]));
        Assert.Null(g.Nodes[0].Span);
        Assert.Empty(g.Nodes[0].Facets);
        Assert.Equal(["UCG005", "UCG006", "UCG007"], notes.Select(n => n.Code).Order().ToArray());
        Assert.All(notes, n => Assert.Equal("element-repaired", n.Kind));
    }

    [Fact]
    public void Notes_are_sorted_by_kind_code_subject_message()
    {
        var (_, notes) = R(G([Nd("b", kind: "zz"), Nd("a", kind: "zz"), Nd("c", facets: [("bad", "1")]), Nd("d", extractor: "")],
            [Ed("c", "gone")]));
        var keys = notes.Select(n => (n.Kind, n.Code, n.Subject, n.Message)).ToArray();
        Assert.Equal(keys.OrderBy(k => k.Kind, StringComparer.Ordinal).ThenBy(k => k.Code, StringComparer.Ordinal)
            .ThenBy(k => k.Subject, StringComparer.Ordinal).ThenBy(k => k.Message, StringComparer.Ordinal).ToArray(), keys);
        Assert.Equal(5, keys.Length);
        Assert.Equal("dangling-edge", keys[0].Kind);
    }

    // ---- randomized

    private static readonly string[] Ids = ["a", "b", "c", "d", "e", "file::x/y.cs", "file::/abs", "proj::a/./b.csproj", "proj::p/q.csproj", ""];
    private static readonly string[] NodeKindPool = [..NodeKinds.All, "bogus", "", " "];
    private static readonly string[] EdgeKindPool = [..EdgeKinds.All, "bogus", ""];
    private static readonly string[] Strs = ["x", "x", "x", "", " "];
    private static readonly SourceSpan?[] Spans = [null, null, new("a.cs", 1, 1, 1, 1), new("/a.cs", 1, 1, 1, 1), new("a.cs", 0, 1, 1, 1), new("a.cs", 5, 1, 2, 1), new("a.cs", 1, 4, 1, 2), new("a\\b.cs", 1, 1, 1, 1), new("", 1, 1, 1, 1)];
    private static readonly string[] FacetKeys = ["core.a", "x.y-z", "bad", "Core.a", "a.", ""];

    private static T Pick<T>(Random r, T[] a) => a[r.Next(a.Length)];
    private static Dictionary<string, string> Facets(Random r)
    {
        var d = new Dictionary<string, string>();
        for (var i = r.Next(3); i > 0; i--) d[Pick(r, FacetKeys)] = "v";
        return d;
    }

    private static Graph Random(Random r)
    {
        var nodes = Enumerable.Range(0, r.Next(0, 12)).Select(_ =>
            new Node(Pick(r, Ids), Pick(r, NodeKindPool), Pick(r, Strs), Pick(r, Spans), Pick(r, Strs), "1", Facets(r))).ToList();
        var edges = Enumerable.Range(0, r.Next(0, 16)).Select(_ =>
            new Edge(Pick(r, Ids), Pick(r, Ids), Pick(r, EdgeKindPool), Pick(r, Spans), Pick(r, Strs), (Confidence)r.Next(-1, 5), Facets(r))).ToList();
        var diags = Enumerable.Range(0, r.Next(0, 6)).Select(_ => new Diagnostic(Pick(r, Strs), Pick(r, Strs), Pick(r, Spans), Pick(r, Strs))).ToList();
        return new Graph(nodes, edges, diags);
    }

    private static string Bytes(Graph g) => string.Concat(g.Nodes.Select(Canonical.Line)) + "|" + string.Concat(g.Edges.Select(Canonical.Line)) + "|" + string.Concat(g.Diagnostics.Select(Canonical.Line));

    [Fact]
    public void Random_graphs_repair_to_valid_deterministic_idempotent_results()
    {
        var rnd = new Random(20261208);
        var invalidSeen = 0;
        for (var i = 0; i < 3000; i++)
        {
            var g = Random(rnd);
            var invalid = SchemaValidator.Validate(g).Count > 0;
            var (r1, n1) = GraphRepair.Repair(g);
            var (r2, n2) = GraphRepair.Repair(g);
            Assert.Empty(SchemaValidator.Validate(r1));
            Assert.Equal(Bytes(r1), Bytes(r2));
            Assert.Equal(n1, n2);
            var (r3, n3) = GraphRepair.Repair(r1);
            Assert.Empty(n3);
            Assert.Equal(Bytes(r1), Bytes(r3));
            if (!invalid) { Assert.Empty(n1); Assert.Equal(Bytes(g), Bytes(r1)); }
            else { invalidSeen++; Assert.NotEmpty(n1); }
        }
        Assert.True(invalidSeen > 2500);
    }

    [Fact]
    public void Random_valid_graphs_come_back_unchanged()
    {
        var rnd = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var ids = Enumerable.Range(0, rnd.Next(1, 10)).Select(k => $"n{k}").ToArray();
            var good = Spans.Where(s => s is null || (s.FilePath.Length > 0 && SchemaValidator.IsValidRepoPath(s.FilePath) && s.StartLine == 1 && s.EndLine >= 1 && s.EndColumn >= s.StartColumn)).ToArray();
            var nodes = ids.Select(id => Nd(id, Pick(rnd, NodeKinds.All.ToArray()), span: Pick(rnd, good), facets: [("core.a", "1")]));
            var edges = Enumerable.Range(0, rnd.Next(0, 12)).Select(_ => Ed(Pick(rnd, ids), Pick(rnd, ids), Pick(rnd, EdgeKinds.All.ToArray()), Pick(rnd, good), (Confidence)rnd.Next(0, 3)));
            var g = new Graph(nodes, edges.DistinctBy(Canonical.Line), [new Diagnostic("X", "m", Pick(rnd, good), "t")]);
            Assert.Empty(SchemaValidator.Validate(g));
            var (r, notes) = GraphRepair.Repair(g);
            Assert.Empty(notes);
            Assert.Equal(Bytes(g), Bytes(r));
        }
    }

    [Fact]
    public void Scale_100k_nodes_and_edges_with_one_percent_defects_repair_under_2s()
    {
        var nodes = Enumerable.Range(0, 100_000).Select(i => Nd($"n{i}", kind: i % 100 == 0 ? "bogus" : NodeKinds.Callable)).ToList();
        var edges = Enumerable.Range(0, 100_000).Select(i => Ed($"n{i}", $"n{(i + 1) % 100_000}", kind: i % 100 == 1 ? "bogus" : EdgeKinds.Calls)).ToList();
        var g = new Graph(nodes, edges, []);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var (r, notes) = GraphRepair.Repair(g);
        sw.Stop();
        Assert.Empty(SchemaValidator.Validate(r));
        Assert.NotEmpty(notes);
        Assert.True(sw.ElapsedMilliseconds < 2000, $"took {sw.ElapsedMilliseconds} ms");
    }
}
