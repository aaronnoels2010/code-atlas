using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

internal static class TestData
{
    public static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    public static Node N(string id, string name = "n", string kind = NodeKinds.Callable, params (string, string)[] facets) =>
        new(id, kind, name, null, "t", "1", facets.ToDictionary(f => f.Item1, f => f.Item2));

    public static Edge E(string from, string to, string kind = EdgeKinds.Calls, SourceSpan? span = null,
        Confidence c = Confidence.Exact) =>
        new(from, to, kind, span, "t", c, NoFacets);

    public static GraphFragment F(IEnumerable<Node>? nodes = null, IEnumerable<Edge>? edges = null,
        IEnumerable<Diagnostic>? diags = null) =>
        new((nodes ?? []).ToList(), (edges ?? []).ToList(), (diags ?? []).ToList());

    public static SnapshotInputs Inputs(string version = "1.0", string config = "cfg", string? sha = "abc") =>
        new(new Dictionary<string, string> { ["csharp-roslyn"] = version, ["webforms-markup"] = "2" }, config, sha);

    public static GraphFragment Sample1() => F(
        [N("cs:L:L/A/Foo()", "Foo", facets: [("z", "1"), ("a", "2")]), N("cs:L:L/A/Bar()", "Bar")],
        [E("cs:L:L/A/Foo()", "cs:L:L/A/Bar()", span: new SourceSpan("a.cs", 1, 2, 1, 5))]);

    public static GraphFragment Sample2() => F(
        [N("cs:L:L/B/Baz()", "Baz"), N("file::a.cs", "a.cs", NodeKinds.File)],
        [E("cs:L:L/B/Baz()", "cs:L:L/A/Foo()", c: Confidence.Heuristic), E("file::a.cs", "cs:L:L/A/Foo()", EdgeKinds.Declares)],
        [new Diagnostic("CA001", "msg", null, "t")]);

    public static Graph Build(params GraphFragment[] fragments)
    {
        var b = new GraphBuilder();
        foreach (var f in fragments) b.Add(f);
        return b.Build();
    }
}

internal sealed class TempDir : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ca-" + Guid.NewGuid().ToString("N"));
    public TempDir() => Directory.CreateDirectory(Path);
    public void Dispose() { try { Directory.Delete(Path, true); } catch (IOException) { } }
}
