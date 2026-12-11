using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class WebJsFixtureTests
{
    private static void Copy(string from, string to)
    {
        foreach (var dir in Directory.EnumerateDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));
        Directory.CreateDirectory(to);
        foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, file);
            if (rel.Split(Path.DirectorySeparatorChar).Any(s => s is "bin" or "obj")) continue;
            File.Copy(file, Path.Combine(to, rel));
        }
    }

    [Fact]
    public void FixtureGivesExactlyTheSixEndpointsAndSixExposesEdges()
    {
        using var repo = new TempRepo();
        Copy(FixtureWorkOrder.WebJsRoot, repo.Root);
        var (graph, cs, _) = FixtureWorkOrder.Analyze(FixtureWorkOrder.CreateWebJs(repo.Root));
        string[] endpoints =
        [
            "endpoint::DELETE /api/orders/{}", "endpoint::GET /api/orders", "endpoint::GET /api/orders/new",
            "endpoint::GET /api/orders/{}", "endpoint::GET /health", "endpoint::POST /api/orders",
        ];
        Assert.Equal(endpoints.Order(StringComparer.Ordinal).ToArray(), cs.Nodes.Where(n => n.Kind == NodeKinds.Endpoint).Select(n => n.Id).Order(StringComparer.Ordinal).ToArray());
        var exposes = cs.Edges.Where(e => e.Kind == EdgeKinds.Exposes).ToList();
        Assert.Equal(6, exposes.Count);
        Assert.All(exposes, e => Assert.Equal(Confidence.Exact, e.Confidence));
        var templates = exposes.ToDictionary(e => e.From, e => e.Facets["http.template"]);
        Assert.Equal("api/Orders", templates["cs:Api:Api/Controllers/OrdersController/List()"]);
        Assert.Equal("api/Orders/{id:int}", templates["cs:Api:Api/Controllers/OrdersController/Get(int)"]);
        Assert.Equal("api/Orders/{id}", templates["cs:Api:Api/Controllers/OrdersController/Delete(string)"]);
        Assert.Equal("api/Orders/new", templates["cs:Api:Api/Controllers/OrdersController/New()"]);
        Assert.Equal("health", templates["cs:Api:Api/Controllers/HealthController/Check()"]);
        Assert.Equal("api/Orders", templates["cs:Api:Api/Controllers/OrdersController/Create(string)"]);
        Assert.Contains(graph.Nodes, n => n.Id == "cs:Api:Api/Types/Overloads/Take(A.Foo)");
        Assert.Contains(graph.Nodes, n => n.Id == "cs:Api:Api/Types/Overloads/Take(B.Foo)");
        Assert.DoesNotContain(cs.Diagnostics, d => d.Code == "csharp.id-collision");
        Assert.Empty(SchemaChecks.Issues(cs));
    }
}
