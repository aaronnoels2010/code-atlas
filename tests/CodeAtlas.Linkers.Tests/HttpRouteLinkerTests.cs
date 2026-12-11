using CodeAtlas.Core;
using CodeAtlas.Linkers;

namespace CodeAtlas.Linkers.Tests;

public class HttpRouteLinkerTests
{
    private const string Ex = "link:http-routes";

    private static Dictionary<string, string> F(params (string K, string V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    private static Node Endpoint(string method, string path) =>
        new($"endpoint::{method} {path}", NodeKinds.Endpoint, $"{method} {path}", null, "csharp-roslyn", "0.2.0",
            F(("http.method", method), ("http.path", path)));

    private static SourceSpan Span(int line, int col = 9) => new("web/app.js", line, col, line, col + 10);

    private static Node Call(int line, string method, string path, bool dynamic = false, int col = 9) =>
        new($"callsite::web/app.js#{line}:{col}", NodeKinds.CallSite, $"{method} {(dynamic ? "<dynamic>" : path)}", Span(line, col),
            "js-http-stub", "0.1.0",
            F(("http.method", method), ("http.path", dynamic ? "<dynamic>" : path), ("http.dynamic", dynamic ? "true" : "false")));

    private static Graph G(params Node[] nodes) => new(nodes, [], []);

    private static GraphFragment Run(params Node[] nodes) => new HttpRouteLinker().Link(G(nodes));

    [Fact]
    public void Identity()
    {
        var l = new HttpRouteLinker();
        Assert.Equal("http-routes", l.Id);
        Assert.Equal("0.1.0", l.Version);
    }

    [Fact]
    public void EmptyGraphGivesEmptyFragment()
    {
        var f = Run();
        Assert.Empty(f.Nodes); Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void EndpointsOnlyGiveEmptyFragment()
    {
        var f = Run(Endpoint("GET", "/a"));
        Assert.Empty(f.Nodes); Assert.Empty(f.Edges); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void ExactMatchGivesOneExactEdge()
    {
        var call = Call(6, "GET", "/api/orders");
        var f = Run(Endpoint("GET", "/api/orders"), call);
        var e = Assert.Single(f.Edges);
        Assert.Equal(call.Id, e.From);
        Assert.Equal("endpoint::GET /api/orders", e.To);
        Assert.Equal(EdgeKinds.Consumes, e.Kind);
        Assert.Equal(Confidence.Exact, e.Confidence);
        Assert.Equal(call.Span, e.Span);
        Assert.Equal(Ex, e.Extractor);
        Assert.Equal(F(("http.method", "GET"), ("http.path", "/api/orders")), e.Facets);
        Assert.Empty(f.Nodes); Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void WildcardAgainstSameTextIsExact()
    {
        var f = Run(Endpoint("GET", "/o/{}"), Call(1, "GET", "/o/{}"));
        Assert.Equal(Confidence.Exact, Assert.Single(f.Edges).Confidence);
    }

    [Fact]
    public void HeuristicWhenWildcardMatchesDifferentText()
    {
        var f = Run(Endpoint("GET", "/o/{}"), Call(1, "GET", "/o/5"));
        var e = Assert.Single(f.Edges);
        Assert.Equal(Confidence.Heuristic, e.Confidence);
        Assert.Equal("1", e.Facets["http.candidates"]);
        Assert.Equal("GET", e.Facets["http.method"]);
        Assert.Equal("/o/5", e.Facets["http.path"]);
    }

    [Fact]
    public void LiteralVersusParamAmbiguityGivesTwoHeuristicEdges()
    {
        var f = Run(Endpoint("GET", "/o/{}"), Endpoint("GET", "/o/new"), Call(1, "GET", "/o/new"));
        Assert.Equal(2, f.Edges.Count);
        Assert.All(f.Edges, e => { Assert.Equal(Confidence.Heuristic, e.Confidence); Assert.Equal("2", e.Facets["http.candidates"]); });
        Assert.Equal(["endpoint::GET /o/new", "endpoint::GET /o/{}"], f.Edges.Select(e => e.To).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void MethodMismatchGivesNoEndpoint()
    {
        var f = Run(Endpoint("POST", "/a"), Call(1, "GET", "/a"));
        var e = Assert.Single(f.Edges);
        Assert.Equal("ext::http GET /a", e.To);
        Assert.Equal(Confidence.Unresolved, e.Confidence);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("link.http-no-endpoint", d.Code);
    }

    [Fact]
    public void MethodStarMatchesAnyMethodAsHeuristic()
    {
        var f = Run(Endpoint("GET", "/a"), Call(1, "*", "/a"));
        var e = Assert.Single(f.Edges);
        Assert.Equal(Confidence.Heuristic, e.Confidence);
        Assert.Equal("1", e.Facets["http.candidates"]);
        Assert.Equal("*", e.Facets["http.method"]);
    }

    [Fact]
    public void MethodStarWithTwoMethodsGivesTwoEdges()
    {
        var f = Run(Endpoint("GET", "/a"), Endpoint("POST", "/a"), Call(1, "*", "/a"));
        Assert.Equal(2, f.Edges.Count);
        Assert.All(f.Edges, e => Assert.Equal("2", e.Facets["http.candidates"]));
    }

    [Fact]
    public void DynamicGivesUnresolvedEdgeAndDiagnostic()
    {
        var call = Call(9, "DELETE", "<dynamic>", dynamic: true);
        var f = Run(Endpoint("DELETE", "/a"), call);
        var e = Assert.Single(f.Edges);
        Assert.Equal("ext::http <dynamic>", e.To);
        Assert.Equal(Confidence.Unresolved, e.Confidence);
        Assert.Equal(call.Span, e.Span);
        Assert.Equal(Ex, e.Extractor);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("link.http-dynamic", d.Code);
        Assert.Equal(call.Span, d.Span);
        Assert.Equal(Ex, d.Extractor);
        Assert.DoesNotContain("<dynamic>", d.Message);
        var n = Assert.Single(f.Nodes);
        Assert.Equal("ext::http <dynamic>", n.Id);
        Assert.Equal(NodeKinds.External, n.Kind);
        Assert.Equal("http <dynamic>", n.Name);
        Assert.Null(n.Span);
        Assert.Equal(Ex, n.Extractor);
        Assert.Equal("0.1.0", n.ExtractorVersion);
        Assert.Empty(n.Facets);
    }

    [Fact]
    public void NoMatchGivesUnresolvedEdgeAndDiagnosticWithoutMachineData()
    {
        var f = Run(Endpoint("GET", "/a"), Call(10, "GET", "/api/missing"));
        var e = Assert.Single(f.Edges);
        Assert.Equal("ext::http GET /api/missing", e.To);
        Assert.Equal(Confidence.Unresolved, e.Confidence);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("link.http-no-endpoint", d.Code);
        Assert.DoesNotContain("/api/missing", d.Message);
        Assert.Equal("http GET /api/missing", Assert.Single(f.Nodes).Name);
    }

    [Fact]
    public void ExternalNodeIsCreatedOnce()
    {
        var f = Run(Call(1, "GET", "/x"), Call(2, "GET", "/x"), Call(3, "GET", "<dynamic>", true), Call(4, "GET", "<dynamic>", true));
        Assert.Equal(2, f.Nodes.Count);
        Assert.Equal(4, f.Edges.Count);
    }

    [Fact]
    public void TwoCallSitesToOneEndpoint()
    {
        var f = Run(Endpoint("GET", "/a"), Call(1, "GET", "/a"), Call(2, "GET", "/a"));
        Assert.Equal(2, f.Edges.Count);
        Assert.All(f.Edges, e => Assert.Equal("endpoint::GET /a", e.To));
        Assert.Equal(2, f.Edges.Select(e => e.From).Distinct().Count());
    }

    [Fact]
    public void EndpointWithNoConsumerGivesNothing()
    {
        var f = Run(Endpoint("GET", "/a"), Endpoint("GET", "/b"), Call(1, "GET", "/a"));
        Assert.Single(f.Edges);
        Assert.DoesNotContain(f.Edges, e => e.To.Contains("/b"));
    }

    [Fact]
    public void CancelledTokenThrows()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => new HttpRouteLinker().Link(G(Call(1, "GET", "/a")), cts.Token));
    }

    [Fact]
    public void FixtureWebJsRebuiltByHand()
    {
        Node[] nodes =
        [
            Endpoint("GET", "/api/orders"), Endpoint("GET", "/api/orders/{}"), Endpoint("POST", "/api/orders"),
            Endpoint("DELETE", "/api/orders/{}"), Endpoint("GET", "/api/orders/new"), Endpoint("GET", "/health"),
            Call(6, "GET", "/api/orders"), Call(7, "GET", "/api/orders/{}"), Call(8, "POST", "/api/orders"),
            Call(9, "DELETE", "<dynamic>", true), Call(10, "GET", "/api/missing"), Call(11, "GET", "/api/orders/new"),
            Call(12, "GET", "<dynamic>", true),
        ];
        var f = Run(nodes);
        Assert.Equal(9, f.Edges.Count(e => e.Kind == EdgeKinds.Consumes));
        Assert.Equal(9, f.Edges.Count);
        Assert.Equal(2, f.Diagnostics.Count(d => d.Code == "link.http-dynamic"));
        Assert.Equal(1, f.Diagnostics.Count(d => d.Code == "link.http-no-endpoint"));
        Assert.Equal(3, f.Diagnostics.Count);

        (string, string, Confidence)[] actual = [.. f.Edges.Select(e => (e.From.Split('#')[1], e.To, e.Confidence))
            .OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.To, StringComparer.Ordinal)];
        (string, string, Confidence)[] expected =
        [
            ("10:9", "ext::http GET /api/missing", Confidence.Unresolved),
            ("11:9", "endpoint::GET /api/orders/new", Confidence.Heuristic),
            ("11:9", "endpoint::GET /api/orders/{}", Confidence.Heuristic),
            ("12:9", "ext::http <dynamic>", Confidence.Unresolved),
            ("6:9", "endpoint::GET /api/orders", Confidence.Exact),
            ("7:9", "endpoint::GET /api/orders/new", Confidence.Heuristic),
            ("7:9", "endpoint::GET /api/orders/{}", Confidence.Heuristic),
            ("8:9", "endpoint::POST /api/orders", Confidence.Exact),
            ("9:9", "ext::http <dynamic>", Confidence.Unresolved),
        ];
        Assert.Equal(expected, actual);
        Assert.All(f.Edges.Where(e => e.Confidence == Confidence.Heuristic), e => Assert.Equal("2", e.Facets["http.candidates"]));
        Assert.DoesNotContain(f.Edges, e => e.To is "endpoint::DELETE /api/orders/{}" or "endpoint::GET /health");
        Assert.Equal(["ext::http <dynamic>", "ext::http GET /api/missing"], f.Nodes.Select(n => n.Id).OrderBy(x => x, StringComparer.Ordinal));
    }

    [Fact]
    public void ShuffledNodeOrderGivesIdenticalCanonicalOutput()
    {
        Node[] nodes =
        [
            Endpoint("GET", "/api/orders"), Endpoint("GET", "/api/orders/{}"), Endpoint("POST", "/api/orders"),
            Endpoint("GET", "/api/orders/new"), Call(6, "GET", "/api/orders"), Call(7, "GET", "/api/orders/{}"),
            Call(8, "POST", "/api/orders"), Call(9, "DELETE", "<dynamic>", true), Call(10, "GET", "/api/missing"),
            Call(11, "GET", "/api/orders/new"),
        ];
        static string Canon(GraphFragment f)
        {
            var g = new Graph(f.Nodes, f.Edges, f.Diagnostics);
            static string Fx(IReadOnlyDictionary<string, string> d) => string.Join(",", d.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));
            return string.Join("\n",
                g.Nodes.Select(n => $"N|{n.Id}|{n.Kind}|{n.Name}|{n.Span}|{n.Extractor}|{n.ExtractorVersion}|{Fx(n.Facets)}")
                    .Concat(g.Edges.Select(e => $"E|{e.From}|{e.Kind}|{e.To}|{e.Span}|{e.Extractor}|{e.Confidence}|{Fx(e.Facets)}"))
                    .Concat(g.Diagnostics.Select(d => $"D|{d.Code}|{d.Message}|{d.Span}|{d.Extractor}")));
        }
        var reference = Canon(new HttpRouteLinker().Link(new Graph(nodes, [], [])));
        for (var seed = 0; seed < 5; seed++)
        {
            var rnd = new Random(seed);
            var shuffled = nodes.OrderBy(_ => rnd.Next()).ToArray();
            // Graph sorts its input, so also feed the linker a graph built from the shuffled order.
            Assert.Equal(reference, Canon(new HttpRouteLinker().Link(new Graph(shuffled, [], []))));
        }
    }

    [Fact]
    public void ScaleTwentyThousandCallsAgainstFiveThousandEndpoints()
    {
        var nodes = new List<Node>();
        for (var i = 0; i < 5000; i++) nodes.Add(Endpoint("GET", $"/api/r{i}/items/{{}}"));
        for (var i = 0; i < 20000; i++) nodes.Add(Call(i + 1, "GET", $"/api/r{i % 6000}/items/{i}"));
        var graph = G([.. nodes]);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var f = new HttpRouteLinker().Link(graph);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.Equal(20000, f.Edges.Count);
    }

    [Fact]
    public void ScaleWithSharedPrefixAndWildcardHeavyEndpoints()
    {
        var nodes = new List<Node>();
        for (var i = 0; i < 5000; i++) nodes.Add(Endpoint("GET", $"/api/{{}}/x{i}"));
        for (var i = 0; i < 20000; i++) nodes.Add(Call(i + 1, "GET", $"/api/a{i}/x{i % 5000}"));
        var graph = G([.. nodes]);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var f = new HttpRouteLinker().Link(graph);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.Equal(20000, f.Edges.Count);
    }

    [Fact]
    public void SeventeenCandidatesGiveOneUnresolvedEdgeAndTooManyDiagnostic()
    {
        var nodes = new List<Node>();
        for (var i = 0; i < 17; i++) nodes.Add(Endpoint("GET", $"/p{i}"));
        var call = Call(1, "GET", "/{}");
        nodes.Add(call);
        var f = Run(nodes.ToArray());

        var e = Assert.Single(f.Edges);
        Assert.Equal(call.Id, e.From);
        Assert.Equal("ext::http GET /{}", e.To);
        Assert.Equal(EdgeKinds.Consumes, e.Kind);
        Assert.Equal(Confidence.Unresolved, e.Confidence);
        Assert.Equal(call.Span, e.Span);
        Assert.Equal(Ex, e.Extractor);
        Assert.Equal(F(("http.method", "GET"), ("http.path", "/{}")), e.Facets);
        Assert.False(e.Facets.ContainsKey("http.candidates"));

        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("link.http-too-many-candidates", d.Code);
        Assert.Equal(call.Span, d.Span);
        Assert.Equal(Ex, d.Extractor);
        Assert.DoesNotContain("/{}", d.Message);
        Assert.DoesNotContain("17", d.Message);

        var n = Assert.Single(f.Nodes);
        Assert.Equal("ext::http GET /{}", n.Id);
        Assert.Equal(NodeKinds.External, n.Kind);
        Assert.Equal(Ex, n.Extractor);
    }

    [Fact]
    public void SixteenCandidatesStillGiveSixteenHeuristicEdges()
    {
        var nodes = new List<Node>();
        for (var i = 0; i < 16; i++) nodes.Add(Endpoint("GET", $"/p{i}"));
        nodes.Add(Call(1, "GET", "/{}"));
        var f = Run(nodes.ToArray());

        Assert.Equal(16, f.Edges.Count);
        Assert.All(f.Edges, e =>
        {
            Assert.Equal(Confidence.Heuristic, e.Confidence);
            Assert.Equal("16", e.Facets["http.candidates"]);
        });
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void ScaleTwoThousandEndpointsAgainstThousandWildcardCallSites()
    {
        var nodes = new List<Node>();
        for (var i = 0; i < 2000; i++) nodes.Add(Endpoint("GET", $"/c{i}/x"));
        for (var i = 0; i < 1000; i++) nodes.Add(Call(i + 1, "GET", "/{}/{}"));
        var graph = G([.. nodes]);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var f = new HttpRouteLinker().Link(graph);
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.True(f.Edges.Count <= 1000, $"edges: {f.Edges.Count}");
        Assert.All(f.Edges, e => Assert.Equal(Confidence.Unresolved, e.Confidence));
    }
}
