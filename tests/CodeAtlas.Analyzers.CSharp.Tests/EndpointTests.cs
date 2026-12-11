using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>CONTRACT section 3: endpoint nodes and exposes edges from ASP.NET attribute routes (attribute names only, no ASP.NET types).</summary>
public sealed class EndpointTests
{
    private const string Attrs = """
        using System;
        public class RouteAttribute : Attribute { public RouteAttribute(string t) { } }
        public class HttpGetAttribute : Attribute { public HttpGetAttribute(string t = "") { } }
        public class HttpPostAttribute : Attribute { public HttpPostAttribute(string t = "") { } }
        public class HttpPutAttribute : Attribute { public HttpPutAttribute(string t = "") { } }
        public class HttpDeleteAttribute : Attribute { public HttpDeleteAttribute(string t = "") { } }
        public class HttpPatchAttribute : Attribute { public HttpPatchAttribute(string t = "") { } }
        public class ApiControllerAttribute : Attribute { }

        """;

    private static GraphFragment Analyze(string code)
    {
        using var repo = new TempRepo().Write("L/C.cs", Attrs + code).Project("L/L.csproj", "L", ["L/C.cs"]);
        return repo.Analyze().CSharp;
    }

    private static List<string> Endpoints(GraphFragment f) =>
        f.Nodes.Where(n => n.Kind == NodeKinds.Endpoint).Select(n => n.Id).Order(StringComparer.Ordinal).ToList();

    [Fact]
    public void MinimalApi_MethodGroupHandlerGivesEndpointAndExactExposes()
    {
        var f = Analyze("""
            public class ParseEndpoint
            {
                public void MapEndpoint(object app)
                {
                    app.MapPost("parse/card-list", Handler);
                }

                private void Handler() { }
            }
            """);
        var node = Assert.Single(f.Nodes, n => n.Kind == NodeKinds.Endpoint);
        Assert.Equal("endpoint::POST /parse/card-list", node.Id);
        Assert.Equal("POST", node.Facets["http.method"]);
        Assert.Equal("/parse/card-list", node.Facets["http.path"]);
        var edge = Assert.Single(Exposes(f));
        Assert.Equal("cs:L:ParseEndpoint/Handler()", edge.From);
        Assert.Equal(Confidence.Exact, edge.Confidence);
    }

    [Fact]
    public void MinimalApi_LambdaHandlerExposesFromEnclosingMethod()
    {
        var f = Analyze("""
            public class GetEndpoint
            {
                public void MapEndpoint(object app)
                {
                    app.MapGet("things", () => 42);
                }
            }
            """);
        var edge = Assert.Single(Exposes(f));
        Assert.Equal("cs:L:GetEndpoint/MapEndpoint(object)", edge.From);
        Assert.Equal("endpoint::GET /things", edge.To);
    }

    [Fact]
    public void MinimalApi_GroupVariablePrefixJoinsPath()
    {
        var f = Analyze("""
            public class GetEndpoint
            {
                public void MapEndpoint(object app)
                {
                    var group = app.MapGroup("v1");
                    group.MapGet("things", Handler);
                }

                private void Handler() { }
            }
            """);
        Assert.Contains("endpoint::GET /v1/things", Endpoints(f));
    }

    [Fact]
    public void MinimalApi_SameGroupNameInTwoMethodsKeepsSeparatePrefixes()
    {
        var f = Analyze("""
            public class AEndpoint
            {
                public void MapEndpoint(object app)
                {
                    var group = app.MapGroup("v1");
                    group.MapGet("a", Handler);
                }

                private void Handler() { }
            }

            public class BEndpoint
            {
                public void MapEndpoint(object app)
                {
                    var group = app.MapGroup("v2");
                    group.MapGet("b", Handler);
                }

                private void Handler() { }
            }
            """);
        Assert.Contains("endpoint::GET /v1/a", Endpoints(f));
        Assert.Contains("endpoint::GET /v2/b", Endpoints(f));
    }

    [Fact]
    public void MinimalApi_LocalFunctionHandlerGetsExposesEdgeToLocalNode()
    {
        var f = Analyze("""
            public class GetEndpoint
            {
                public void MapEndpoint(object app)
                {
                    void Handler() { }
                    app.MapGet("local", Handler);
                }
            }
            """);
        var edge = Assert.Single(Exposes(f));
        Assert.Equal("endpoint::GET /local", edge.To);
        Assert.Contains("Handler", edge.From, StringComparison.Ordinal);
        Assert.Equal(Confidence.Exact, edge.Confidence);
    }

    [Fact]
    public void MinimalApi_NonConstantPathGivesNoEndpoint()
    {
        var f = Analyze("""
            public class GetEndpoint
            {
                public void MapEndpoint(object app, string path)
                {
                    app.MapGet(path, Handler);
                }

                private void Handler() { }
            }
            """);
        Assert.Empty(Endpoints(f));
        Assert.Contains(f.Diagnostics, d => d.Code == "csharp.route-nonliteral");
    }

    private static List<Edge> Exposes(GraphFragment f) => f.Edges.Where(e => e.Kind == EdgeKinds.Exposes).ToList();

    [Fact]
    public void ClassRouteWithTokenAndVerbGivesEndpointNodeAndExposesEdge()
    {
        var f = Analyze("""
            [Route("api/[controller]")]
            public class OrdersController
            {
                [HttpGet]
                public void List() { }
            }
            """);
        var node = Assert.Single(f.Nodes, n => n.Kind == NodeKinds.Endpoint);
        Assert.Equal("endpoint::GET /api/orders", node.Id);
        Assert.Equal("GET /api/orders", node.Name);
        Assert.Null(node.Span);
        Assert.Equal("csharp-roslyn", node.Extractor);
        Assert.Equal(new CSharpAnalyzer().Version, node.ExtractorVersion);
        Assert.Equal("GET", node.Facets["http.method"]);
        Assert.Equal("/api/orders", node.Facets["http.path"]);
        var edge = Assert.Single(Exposes(f));
        Assert.Equal("cs:L:OrdersController/List()", edge.From);
        Assert.Equal(node.Id, edge.To);
        Assert.Equal(Confidence.Exact, edge.Confidence);
        Assert.Equal("api/Orders", edge.Facets["http.template"]);
        Assert.Equal("L/C.cs", edge.Span!.FilePath);
        Assert.Equal(12, edge.Span.StartLine);
        Assert.Equal(6, edge.Span.StartColumn);
    }

    [Theory]
    [InlineData("""[Route("api/[controller]/[action]")]""", "[HttpGet]", "api/Orders/Get", "/api/orders/get")]
    [InlineData("""[Route("api/[controller]")]""", """[HttpGet("{id:int}")]""", "api/Orders/{id:int}", "/api/orders/{}")]
    [InlineData("""[Route("api/[controller]/")]""", """[HttpGet("x")]""", "api/Orders/x", "/api/orders/x")]
    [InlineData("""[Route("api/[controller]")]""", """[HttpGet("/abs/{id}")]""", "/abs/{id}", "/abs/{}")]
    [InlineData("""[Route("api/[controller]")]""", """[HttpGet("~/root")]""", "~/root", "/root")]
    [InlineData("""[Route("api/[controller]")]""", """[HttpGet("[action]-[controller]")]""", "api/Orders/Get-Orders", "/api/orders/get-orders")]
    [InlineData("", """[HttpGet("a/b")]""", "a/b", "/a/b")]
    [InlineData("", "[HttpGet]", "", "/")]
    [InlineData("""[Route("")]""", "[HttpGet]", "", "/")]
    public void RouteCompositionRules(string classRoute, string actionAttr, string template, string path)
    {
        var f = Analyze(classRoute + "\npublic class OrdersController\n{\n" + actionAttr + "\npublic void Get() { }\n}");
        var edge = Assert.Single(Exposes(f));
        Assert.Equal(template, edge.Facets["http.template"]);
        Assert.Equal("endpoint::GET " + path, edge.To);
        Assert.Contains("endpoint::GET " + path, Endpoints(f));
    }

    [Theory]
    [InlineData("HttpGet", "GET")]
    [InlineData("HttpPost", "POST")]
    [InlineData("HttpPut", "PUT")]
    [InlineData("HttpDelete", "DELETE")]
    [InlineData("HttpPatch", "PATCH")]
    public void EveryVerbAttributeGivesItsMethod(string attribute, string method)
    {
        var f = Analyze("public class XController { [" + attribute + "(\"x\")] public void A() { } }");
        Assert.Equal(["endpoint::" + method + " /x"], Endpoints(f));
    }

    [Fact]
    public void ActionRouteWithoutVerbGivesNoEndpointAndNoDiagnostic()
    {
        var f = Analyze("""[Route("api")] public class XController { [Route("x")] public void A() { } }""");
        Assert.Empty(Endpoints(f));
        Assert.Empty(Exposes(f));
        Assert.DoesNotContain(f.Diagnostics, d => d.Code.StartsWith("csharp.route", StringComparison.Ordinal));
    }

    [Fact]
    public void RouteOnActionSuppliesTheTemplateForAVerbWithoutOne()
    {
        var f = Analyze("""[Route("api")] public class XController { [Route("x")] [HttpPost] public void A() { } }""");
        var edge = Assert.Single(Exposes(f));
        Assert.Equal("endpoint::POST /api/x", edge.To);
        Assert.Equal("api/x", edge.Facets["http.template"]);
    }

    [Fact]
    public void VerbTemplateWinsOverRouteTemplateOnTheAction()
    {
        var f = Analyze("""public class XController { [Route("x")] [HttpPut("y")] public void A() { } }""");
        Assert.Equal(["endpoint::PUT /y"], Endpoints(f));
    }

    [Fact]
    public void SeveralVerbAttributesGiveSeveralEndpoints()
    {
        var f = Analyze("""public class XController { [HttpGet("x")] [HttpPost("x")] public void A() { } }""");
        Assert.Equal(["endpoint::GET /x", "endpoint::POST /x"], Endpoints(f));
        Assert.Equal(2, Exposes(f).Count);
    }

    [Theory]
    [InlineData("""[HttpGetAttribute("x")]""", true)]
    [InlineData("""[Microsoft.AspNetCore.Mvc.HttpGet("x")]""", true)]
    [InlineData("""[global::HttpGet("x")]""", true)]
    [InlineData("""[MyHttpGet("x")]""", false)]
    [InlineData("""[httpget("x")]""", false)]
    public void AttributesMatchByClassNameOnly(string attribute, bool expected)
    {
        const string types = "namespace Microsoft.AspNetCore.Mvc { } public class MyHttpGetAttribute : System.Attribute { public MyHttpGetAttribute(string t) { } } public class httpgetAttribute : System.Attribute { public httpgetAttribute(string t) { } }\n";
        var f = Analyze(types + "public class XController { " + attribute + " public void A() { } }");
        Assert.Equal(expected ? 1 : 0, Endpoints(f).Count);
    }

    [Theory]
    [InlineData("public class Orders", false)]
    [InlineData("public class OrdersController", true)]
    [InlineData("[ApiController] public class Orders", true)]
    [InlineData("[ApiControllerAttribute] public class Orders", true)]
    [InlineData("public class ControllerOrders", false)]
    public void ControllerDetection(string header, bool expected)
    {
        var f = Analyze(header + " { [HttpGet(\"x\")] public void A() { } }");
        Assert.Equal(expected ? 1 : 0, Endpoints(f).Count);
    }

    [Fact]
    public void ControllerTokenStripsTheSuffixOnlyFromControllerNames()
    {
        var f = Analyze("""[ApiController] [Route("[controller]")] public class Orders { [HttpGet] public void A() { } }""");
        Assert.Equal(["endpoint::GET /orders"], Endpoints(f));
    }

    [Fact]
    public void OnlyPublicInstanceMethodsAreActions()
    {
        var f = Analyze("""
            public class XController
            {
                [HttpGet("a")] public void Pub() { }
                [HttpGet("b")] private void Priv() { }
                [HttpGet("c")] protected void Prot() { }
                [HttpGet("d")] internal void Int() { }
                [HttpGet("e")] public static void Stat() { }
            }
            """);
        Assert.Equal(["endpoint::GET /a"], Endpoints(f));
    }

    [Fact]
    public void TwoActionsWithTheSameMethodAndPathShareOneNode()
    {
        var f = Analyze("""
            public class AController { [HttpGet("x")] public void One() { } }
            public class BController { [HttpGet("X/")] public void Two() { } }
            """);
        Assert.Equal(["endpoint::GET /x"], Endpoints(f));
        Assert.Equal(2, Exposes(f).Count);
        Assert.Equal(["cs:L:AController/One()", "cs:L:BController/Two()"], Exposes(f).Select(e => e.From).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(["X/", "x"], Exposes(f).Select(e => e.Facets["http.template"]).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void NamedArgumentsBeyondTheTemplateAreIgnored()
    {
        var f = Analyze("""
            public class HttpGetNamedAttribute : System.Attribute { public string Name { get; set; } }
            public class XController { [HttpGet(Name = "n")] public void A() { } }
            """);
        Assert.Equal(["endpoint::GET /"], Endpoints(f));
    }

    [Fact]
    public void HostileAttributeListsStayBounded()
    {
        var attrs = string.Concat(Enumerable.Repeat("[HttpGet(\"x\")]", 5000));
        var routes = string.Concat(Enumerable.Repeat("[Route(\"r\")]", 5000));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var f = Analyze(routes + " public class XController { " + attrs + " public void A() { } }");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(10));
        Assert.True(Exposes(f).Count <= 256);
    }

    // ---------- fix round 1: non-literal templates, abstract/NonAction, backslash ----------

    private const string Consts = "public static class R { public const string ById = \"{id}\"; public const string Base = \"api/[controller]\"; public static readonly string Ro = \"x\"; public static string Fn() => \"x\"; }\npublic class NonActionAttribute : System.Attribute { }\n";

    private static List<string> NonLiteral(GraphFragment f) => f.Diagnostics.Where(d => d.Code == "csharp.route-nonliteral").Select(d => d.Code).ToList();

    [Theory]
    [InlineData("""[HttpGet(R.ById)]""", "endpoint::GET /api/mid/{}")]
    [InlineData("""[HttpGet("a" + "b")]""", "endpoint::GET /api/mid/ab")]
    [InlineData("""[HttpGet(template: R.ById)]""", "endpoint::GET /api/mid/{}")]
    [InlineData("""[HttpGet("x" + R.ById)]""", "endpoint::GET /api/mid/x{}")]
    public void ConstantTemplatesResolveWithTheSemanticModel(string attribute, string endpoint)
    {
        var f = Analyze(Consts + "[Route(\"api/[controller]\")] public class MidController { " + attribute + " public void A() { } }");
        Assert.Equal([endpoint], Endpoints(f));
        Assert.Empty(NonLiteral(f));
    }

    [Theory]
    [InlineData("""[HttpGet(R.Ro)]""")]
    [InlineData("""[HttpGet(R.Fn())]""")]
    public void NonConstantActionTemplateGivesNoEndpointAndADiagnostic(string attribute)
    {
        var f = Analyze(Consts + "[Route(\"api/[controller]\")] public class MidController { " + attribute + " public void A() { } [HttpGet(\"ok\")] public void B() { } }");
        Assert.Equal(["endpoint::GET /api/mid/ok"], Endpoints(f));
        var d = Assert.Single(f.Diagnostics, x => x.Code == "csharp.route-nonliteral");
        Assert.NotNull(d.Span);
    }

    [Fact]
    public void ConstantClassRouteResolves()
    {
        var f = Analyze(Consts + "[Route(R.Base)] public class MidController { [HttpGet] public void A() { } }");
        Assert.Equal(["endpoint::GET /api/mid"], Endpoints(f));
    }

    [Fact]
    public void UnresolvedClassRouteGivesNoEndpointForTheClassAndOneDiagnostic()
    {
        var f = Analyze(Consts + "[Route(R.Ro)] public class MidController { [HttpGet] public void A() { } [HttpGet(\"b\")] public void B() { } }\n"
            + "public class OkController { [HttpGet(\"z\")] public void C() { } }");
        Assert.Equal(["endpoint::GET /z"], Endpoints(f));
        Assert.Single(NonLiteral(f));
    }

    [Fact]
    public void AbstractControllersAndNonActionGiveNoEndpoints()
    {
        var f = Analyze(Consts + """
            public abstract class BaseController { [HttpGet("a")] public void A() { } }
            public class XController { [HttpGet("b")] public void B() { } [NonAction] [HttpGet("c")] public void C() { } [NonActionAttribute] [HttpGet("d")] public void D() { } }
            """);
        Assert.Equal(["endpoint::GET /b"], Endpoints(f));
    }

    [Theory]
    [InlineData("a\\\\b")]
    [InlineData("/a\\\\b")]
    [InlineData("~/a\\\\b")]
    public void BackslashAnywhereGivesRouteInvalidAndNoEndpoint(string template)
    {
        var f = Analyze("public class XController { [HttpGet(\"" + template + "\")] public void A() { } }");
        Assert.Empty(Endpoints(f));
        Assert.Single(f.Diagnostics, d => d.Code == "csharp.route-invalid");
    }

    [Fact]
    public void BackslashInClassRouteGivesRouteInvalid()
    {
        var f = Analyze("[Route(\"a\\\\b\")] public class XController { [HttpGet(\"c\")] public void A() { } }");
        Assert.Empty(Endpoints(f));
        Assert.Single(f.Diagnostics, d => d.Code == "csharp.route-invalid");
    }
}
