using CodeAtlas.Core;
using static CodeAtlas.Core.Tests.TestData;

namespace CodeAtlas.Core.Tests;

public class SchemaValidatorTests
{
    private static readonly SourceSpan Ok = new("a/b.cs", 1, 1, 2, 3);

    private static Node Nd(string id = "cs:L:x", string kind = NodeKinds.Callable, string name = "n", SourceSpan? span = null,
        string extractor = "t", params (string, string)[] facets) =>
        new(id, kind, name, span, extractor, "1", facets.ToDictionary(f => f.Item1, f => f.Item2));

    private static Edge Ed(string from = "a", string to = "b", string kind = EdgeKinds.Calls, SourceSpan? span = null,
        Confidence c = Confidence.Exact, string extractor = "t", params (string, string)[] facets) =>
        new(from, to, kind, span, extractor, c, facets.ToDictionary(f => f.Item1, f => f.Item2));

    private static IReadOnlyList<SchemaIssue> V(IEnumerable<Node>? nodes = null, IEnumerable<Edge>? edges = null, IEnumerable<Diagnostic>? diags = null) =>
        SchemaValidator.Validate(F(nodes, edges, diags));

    private static string[] Codes(IReadOnlyList<SchemaIssue> i) => i.Select(x => x.Code).ToArray();

    [Fact]
    public void Valid_graph_has_no_issue()
    {
        var g = Build(F([Nd("a", span: Ok, facets: ("core.language", "csharp")), Nd("b"), Nd("file::src/A.cs", kind: NodeKinds.File), Nd("proj::src/A.csproj", kind: NodeKinds.Project)],
            [Ed("a", "b", span: Ok, facets: ("dotnet.dispatch", "static"))], [new Diagnostic("X1", "m", Ok, "t")]));
        Assert.Empty(SchemaValidator.Validate(g));
        Assert.Empty(SchemaValidator.Validate(F([Nd("a")], [Ed("a", "zzz")])));
    }

    [Fact]
    public void UCG001_duplicate_node_id()
    {
        var i = V([Nd("a"), Nd("a", name: "other")]);
        var x = Assert.Single(i);
        Assert.Equal("UCG001", x.Code);
        Assert.Equal("a", x.Subject);
    }

    [Fact]
    public void UCG002_dangling_edge_only_for_graph()
    {
        var g = new Graph([Nd("a")], [Ed("a", "missing"), Ed("gone", "a")], []);
        var i = SchemaValidator.Validate(g);
        Assert.Equal(["UCG002", "UCG002"], Codes(i));
        Assert.Empty(V([Nd("a")], [Ed("a", "missing")]));
    }

    [Fact]
    public void UCG003_unknown_node_kind() =>
        Assert.Equal(["UCG003"], Codes(V([Nd("a", kind: "Callable")])));

    [Fact]
    public void UCG004_unknown_edge_kind() =>
        Assert.Equal(["UCG004"], Codes(V(edges: [Ed(kind: "uses")])));

    [Theory]
    [InlineData("/abs/x.cs")]
    [InlineData("C:/x.cs")]
    [InlineData("a\\b.cs")]
    [InlineData("a/./b.cs")]
    [InlineData("a/../b.cs")]
    [InlineData("")]
    [InlineData("e\u0301.cs")]
    public void UCG005_bad_span_paths_on_node_edge_and_diagnostic(string path)
    {
        var s = new SourceSpan(path, 1, 1, 1, 2);
        Assert.Equal(["UCG005"], Codes(V([Nd("a", span: s)])));
        Assert.Equal(["UCG005"], Codes(V(edges: [Ed(span: s)])));
        Assert.Equal(["UCG005"], Codes(V(diags: [new Diagnostic("X", "m", s, "t")])));
    }

    [Theory]
    [InlineData("file::/abs/x.cs")]
    [InlineData("file::a\\b.cs")]
    [InlineData("proj::../x.csproj")]
    [InlineData("proj::")]
    public void UCG005_bad_path_in_file_and_proj_ids(string id) =>
        Assert.Equal(["UCG005"], Codes(V([Nd(id, kind: NodeKinds.File)])));

    [Fact]
    public void UCG006_invalid_spans()
    {
        Assert.Equal(["UCG006"], Codes(V([Nd("a", span: new SourceSpan("a.cs", 0, 1, 1, 1))])));
        Assert.Equal(["UCG006"], Codes(V([Nd("a", span: new SourceSpan("a.cs", 1, 0, 1, 1))])));
        Assert.Equal(["UCG006"], Codes(V([Nd("a", span: new SourceSpan("a.cs", 3, 1, 2, 5))])));
        Assert.Equal(["UCG006"], Codes(V([Nd("a", span: new SourceSpan("a.cs", 2, 5, 2, 4))])));
        Assert.Equal(["UCG006"], Codes(V(edges: [Ed(span: new SourceSpan("a.cs", 1, 1, 1, 0))])));
        Assert.Equal(["UCG006"], Codes(V(diags: [new Diagnostic("X", "m", new SourceSpan("a.cs", 1, 1, 0, 1), "t")])));
    }

    [Theory]
    [InlineData("language")]
    [InlineData("Core.x")]
    [InlineData("core.")]
    [InlineData("core.1x")]
    [InlineData("1a.b")]
    public void UCG007_bad_facet_key(string key)
    {
        Assert.Equal(["UCG007"], Codes(V([Nd("a", facets: (key, "v"))])));
        Assert.Equal(["UCG007"], Codes(V(edges: [Ed(facets: (key, "v"))])));
    }

    [Fact]
    public void UCG007_accepts_valid_keys() =>
        Assert.Empty(V([Nd("a", facets: [("dotnet.projectKind", "x"), ("http.a-b_c.d", "y")])]));

    [Fact]
    public void UCG008_empty_fields()
    {
        Assert.Equal(["UCG008"], Codes(V([Nd(" ")])));
        Assert.Equal(["UCG008"], Codes(V([Nd("a", name: "")])));
        Assert.Equal(["UCG008"], Codes(V([Nd("a", extractor: " ")])));
        Assert.Equal(["UCG008"], Codes(V(edges: [Ed(kind: "")])));
        Assert.Equal(["UCG008"], Codes(V(edges: [Ed(extractor: "")])));
        Assert.Equal(["UCG008"], Codes(V(diags: [new Diagnostic("X", "m", null, " ")])));
    }

    [Fact]
    public void UCG009_undefined_confidence() =>
        Assert.Equal(["UCG009"], Codes(V(edges: [Ed(c: (Confidence)7)])));

    [Fact]
    public void Issues_are_sorted_by_code_subject_message()
    {
        var i = V([Nd("b", kind: "zz"), Nd("a", kind: "zz"), Nd("c", name: "")], [Ed(kind: "k")]);
        Assert.Equal(["UCG003", "UCG003", "UCG004", "UCG008"], Codes(i));
        Assert.Equal(["a", "b"], i.Take(2).Select(x => x.Subject));
        var keys = i.Select(x => (x.Code, x.Subject, x.Message)).ToList();
        Assert.Equal(keys.OrderBy(k => k.Code, StringComparer.Ordinal).ThenBy(k => k.Subject, StringComparer.Ordinal).ThenBy(k => k.Message, StringComparer.Ordinal), keys);
    }

    [Fact]
    public void Large_graph_validates_fast()
    {
        var nodes = Enumerable.Range(0, 50_000).Select(n => Nd("n" + n, span: Ok, facets: ("core.language", "x"))).ToList();
        var edges = Enumerable.Range(1, 49_999).Select(n => Ed("n" + (n - 1), "n" + n)).ToList();
        var g = new Graph(nodes, edges, []);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Assert.Empty(SchemaValidator.Validate(g));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
    }
}
