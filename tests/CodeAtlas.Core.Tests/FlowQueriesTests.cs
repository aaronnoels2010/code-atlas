using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public sealed class FlowQueriesTests
{
    [Fact]
    public void EntryPoints_ReturnsEndpointsJobsAndCobolProgramsOnly()
    {
        var graph = TestData.Build(TestData.F(
            [
                TestData.N("endpoint::GET /api/orders", "GET /api/orders", NodeKinds.Endpoint),
                TestData.N("jcl::job", "JOB1", NodeKinds.Callable, ("jcl.kind", "job")),
                TestData.N("cobol::prog", "PROG1", NodeKinds.Callable, ("cobol.kind", "program")),
                TestData.N("cs::plain", "Plain"),
            ],
            []));
        var q = new InMemoryGraphQuery(graph);

        var points = FlowQueries.EntryPoints(q);

        Assert.Equal(
            ["cobol::prog", "endpoint::GET /api/orders", "jcl::job"],
            points.Select(p => p.Id));
    }

    [Fact]
    public void EntryPoints_IncludesHttpHandlerMethodsButNotOtherCallables()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                TestData.N("cs::H/ProcessRequest", "ProcessRequest", NodeKinds.Callable, ("dotnet.httpHandler", "true")),
                TestData.N("cs::H/Helper", "Helper", NodeKinds.Callable, ("dotnet.methodKind", "ordinary")),
            ],
            [])));

        Assert.Equal(["cs::H/ProcessRequest"], FlowQueries.EntryPoints(q).Select(p => p.Id));
    }

    private static Node FrontendNode(string id, string kind = NodeKinds.Callable, Dictionary<string, string>? facets = null) =>
        new(id, kind, id[(id.LastIndexOf('#') + 1)..], null, "frontend-ts", "1", facets ?? TestData.NoFacets);

    [Fact]
    public void EntryPoints_SkipsTestAndGeneratedFacetCandidatesOfAnyKind()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                new Node("endpoint::GET /real", NodeKinds.Endpoint, "GET /real", null, "csharp-roslyn", "1", TestData.NoFacets),
                new Node("endpoint::GET /test", NodeKinds.Endpoint, "GET /test", null, "csharp-roslyn", "1",
                    new Dictionary<string, string> { [CoreFacets.Test] = "true" }),
                FrontendNode("ts::src/App.tsx#App", facets: new Dictionary<string, string> { [CoreFacets.Generated] = "true" }),
                FrontendNode("ts::src/App.tsx#RealApp"),
                TestData.N("cs::leaf"),
            ],
            [
                TestData.E("ts::src/App.tsx#App", "cs::leaf"),
                TestData.E("ts::src/App.tsx#RealApp", "cs::leaf"),
            ])));

        var points = FlowQueries.EntryPoints(q);

        Assert.Contains(points, p => p.Id == "endpoint::GET /real");
        Assert.Contains(points, p => p.Id == "ts::src/App.tsx#RealApp");
        Assert.DoesNotContain(points, p => p.Id == "endpoint::GET /test");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/App.tsx#App");
    }

    [Fact]
    public void EntryPoints_FrontendCallableNeedsComponentShape()
    {
        var jsxEdge = new Edge("ts::src/lower.tsx#lower", "cs::leaf", EdgeKinds.Calls, null, "frontend-ts",
            Confidence.Exact, new Dictionary<string, string> { ["react.jsx"] = "true" });
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                FrontendNode("ts::src/lower.tsx#lower"),
                FrontendNode("ts::src/util.ts#helperFn"),
                FrontendNode("ts::src/C.tsx#Widget.method", facets: new Dictionary<string, string> { ["ts.kind"] = "method" }),
                FrontendNode("ts::src/plain.ts#PlainType", NodeKinds.Type),
                FrontendNode("vue::src/App.vue", NodeKinds.Type, new Dictionary<string, string> { ["vue.component"] = "true" }),
                TestData.N("cs::leaf"),
            ],
            [
                jsxEdge,
                TestData.E("ts::src/util.ts#helperFn", "cs::leaf"),
                TestData.E("ts::src/C.tsx#Widget.method", "cs::leaf"),
                TestData.E("ts::src/plain.ts#PlainType", "cs::leaf", EdgeKinds.References),
                TestData.E("vue::src/App.vue", "cs::leaf", EdgeKinds.References),
            ])));

        var points = FlowQueries.EntryPoints(q);

        Assert.Contains(points, p => p.Id == "ts::src/lower.tsx#lower");
        Assert.Contains(points, p => p.Id == "vue::src/App.vue");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/util.ts#helperFn");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/C.tsx#Widget.method");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/plain.ts#PlainType");
    }

    [Fact]
    public void EntryPoints_FrontendRootQualifiesUsedChildLeafAndPlainDoNot()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                FrontendNode("ts::src/App.tsx#App"),
                FrontendNode("ts::src/components/Child.tsx#Child"),
                FrontendNode("ts::src/util.ts#leaf"),
                TestData.N("cs::plain"),
            ],
            [
                TestData.E("ts::src/App.tsx#App", "ts::src/components/Child.tsx#Child"),
                TestData.E("cs::plain", "ts::src/components/Child.tsx#Child"),
            ])));

        var points = FlowQueries.EntryPoints(q);

        Assert.Contains(points, p => p.Id == "ts::src/App.tsx#App");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/components/Child.tsx#Child");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/util.ts#leaf");
        Assert.DoesNotContain(points, p => p.Id == "cs::plain");
    }

    [Fact]
    public void EntryPoints_FrontendTypeWithOnlyDeclaresIncomingQualifies()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                FrontendNode("ts::src/app.component.ts#AppComponent", NodeKinds.Type,
                    new Dictionary<string, string> { ["angular.component"] = "true" }),
                TestData.N("file::src/app.component.ts", "app.component.ts", NodeKinds.File),
                TestData.N("ts::x#Child", "Child", NodeKinds.Type),
            ],
            [
                TestData.E("file::src/app.component.ts", "ts::src/app.component.ts#AppComponent", EdgeKinds.Declares),
                TestData.E("ts::src/app.component.ts#AppComponent", "ts::x#Child", EdgeKinds.References),
            ])));

        var points = FlowQueries.EntryPoints(q);

        Assert.Contains(points, p => p.Id == "ts::src/app.component.ts#AppComponent");
    }

    [Fact]
    public void EntryPoints_FrontendNodeWithIncomingReferencesIsNotRoot()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                FrontendNode("ts::src/app.component.ts#AppComponent", NodeKinds.Type),
                FrontendNode("ts::src/child.ts#ChildComponent", NodeKinds.Type),
                TestData.N("ts::src/app.component.ts#AppComponent.onX"),
            ],
            [
                TestData.E("ts::src/app.component.ts#AppComponent", "ts::src/child.ts#ChildComponent", EdgeKinds.References),
                TestData.E("ts::src/child.ts#ChildComponent", "ts::src/app.component.ts#AppComponent.onX"),
            ])));

        Assert.DoesNotContain(FlowQueries.EntryPoints(q), p => p.Id == "ts::src/child.ts#ChildComponent");
    }

    [Fact]
    public void EntryPoints_FrontendRootWithDependsOnOnlyOutgoingQualifies()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                FrontendNode("ts::src/app.component.ts#AppComponent", NodeKinds.Type,
                    new Dictionary<string, string> { ["angular.component"] = "true" }),
                TestData.N("file::src/app.component.html", "app.component.html", NodeKinds.File),
            ],
            [TestData.E("ts::src/app.component.ts#AppComponent", "file::src/app.component.html", EdgeKinds.DependsOn)])));

        Assert.Contains(FlowQueries.EntryPoints(q), p => p.Id == "ts::src/app.component.ts#AppComponent");
    }

    private static InMemoryGraphQuery EndpointGraph() => new(TestData.Build(TestData.F(
        [
            TestData.N("endpoint::POST /api/orders", "POST /api/orders", NodeKinds.Endpoint),
            TestData.N("cs::Orders.Post", "Post"),
            TestData.N("cs::Orders.Save", "Save"),
            TestData.N("ext::db:ORDERS", "ORDERS", NodeKinds.External),
        ],
        [
            TestData.E("cs::Orders.Post", "endpoint::POST /api/orders", EdgeKinds.Exposes),
            TestData.E("cs::Orders.Post", "cs::Orders.Save"),
            TestData.E("cs::Orders.Save", "ext::db:ORDERS", EdgeKinds.References, c: Confidence.Unresolved),
        ])));

    [Fact]
    public void TraceFlow_FromEndpoint_ReachesHandlerThenCallees()
    {
        var result = FlowQueries.TraceFlow(EndpointGraph(), "endpoint::POST /api/orders", maxDepth: 4, maxSteps: 100);

        Assert.Equal(
            ["endpoint::POST /api/orders", "cs::Orders.Post", "cs::Orders.Save", "ext::db:ORDERS"],
            result.Steps.Select(s => s.NodeId));
        Assert.Equal([0, 1, 2, 3], result.Steps.Select(s => s.Depth));
        Assert.Equal(EdgeKinds.Exposes, result.Steps[1].ViaEdge?.Kind);
        Assert.False(result.TruncatedBySteps);
        Assert.False(result.ReachedDepthLimit);
        Assert.Contains(result.UnresolvedEdges, e => e.To == "ext::db:ORDERS");
        Assert.Equal(["ext::db:ORDERS"], result.ExternalLeaves);
    }

    [Fact]
    public void TraceFlow_FromJclJob_ReachesStepAndExternalProgram()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                TestData.N("jcl::job", "JOB1", NodeKinds.Callable, ("jcl.kind", "job")),
                TestData.N("jcl::step", "S1", NodeKinds.Callable, ("jcl.kind", "step")),
                TestData.N("ext::jcl:program:COBPROG", "COBPROG", NodeKinds.External),
            ],
            [
                TestData.E("jcl::job", "jcl::step", EdgeKinds.Contains),
                TestData.E("jcl::step", "ext::jcl:program:COBPROG"),
            ])));

        var result = FlowQueries.TraceFlow(q, "jcl::job", maxDepth: 4, maxSteps: 100);

        Assert.Equal(
            ["jcl::job", "jcl::step", "ext::jcl:program:COBPROG"],
            result.Steps.Select(s => s.NodeId));
    }

    [Fact]
    public void TraceFlow_MaxSteps_TruncatesAndReportsCap()
    {
        var result = FlowQueries.TraceFlow(EndpointGraph(), "endpoint::POST /api/orders", maxDepth: 4, maxSteps: 1);

        Assert.True(result.TruncatedBySteps);
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public void FindPath_CallSiteToEndpoint_IsDirectConsumesEdge()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                TestData.N("callsite::app.js#8:9", "fetch POST", NodeKinds.CallSite),
                TestData.N("endpoint::POST /api/orders", "POST /api/orders", NodeKinds.Endpoint),
            ],
            [TestData.E("callsite::app.js#8:9", "endpoint::POST /api/orders", EdgeKinds.Consumes)])));

        var path = FlowQueries.FindPath(q, "callsite::app.js#8:9", "endpoint::POST /api/orders", maxDepth: 4);

        Assert.True(path.Found);
        Assert.Single(path.Steps);
        Assert.Equal(EdgeKinds.Consumes, path.Steps[0].Edge.Kind);
        Assert.False(path.Steps[0].Reversed);
    }

    [Fact]
    public void FindPath_EndpointToCallee_GoesThroughHandlerInReverse()
    {
        var path = FlowQueries.FindPath(EndpointGraph(), "endpoint::POST /api/orders", "cs::Orders.Save", maxDepth: 4);

        Assert.True(path.Found);
        Assert.Equal(["cs::Orders.Post", "cs::Orders.Save"], path.Steps.Select(s => s.NodeId));
        Assert.True(path.Steps[0].Reversed);
        Assert.Equal(EdgeKinds.Exposes, path.Steps[0].Edge.Kind);
        Assert.False(path.Steps[1].Reversed);
    }

    [Fact]
    public void TraceFlow_ExposesHandlerComesBeforeAlphabeticallyEarlierOutgoingNeighbor()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [
                TestData.N("endpoint::GET /x", "GET /x", NodeKinds.Endpoint),
                TestData.N("cs::ZHandler", "Handler"),
                TestData.N("cs::AaaLeaf", "Leaf"),
            ],
            [
                TestData.E("cs::ZHandler", "endpoint::GET /x", EdgeKinds.Exposes),
                TestData.E("endpoint::GET /x", "cs::AaaLeaf", EdgeKinds.References),
            ])));

        var result = FlowQueries.TraceFlow(q, "endpoint::GET /x", maxDepth: 2, maxSteps: 100);

        Assert.Equal("cs::ZHandler", result.Steps[1].NodeId);
    }

    [Fact]
    public void TraceFlow_Cycle_TerminatesAndListsParallelUnresolvedEdge()
    {
        var q = new InMemoryGraphQuery(TestData.Build(TestData.F(
            [TestData.N("cs::A"), TestData.N("cs::B"), TestData.N("ext::x", "x", NodeKinds.External)],
            [
                TestData.E("cs::A", "cs::B"),
                TestData.E("cs::B", "cs::A"),
                TestData.E("cs::B", "ext::x", EdgeKinds.References),
                TestData.E("cs::B", "ext::x", EdgeKinds.References, c: Confidence.Unresolved),
            ])));

        var result = FlowQueries.TraceFlow(q, "cs::A", maxDepth: 5, maxSteps: 100);

        Assert.Equal(["cs::A", "cs::B", "ext::x"], result.Steps.Select(s => s.NodeId));
        Assert.Contains(result.UnresolvedEdges, e => e.To == "ext::x" && e.Confidence == Confidence.Unresolved);
    }

    [Fact]
    public void TraceFlow_MissingSeed_ReportsSeedNotFound()
    {
        var result = FlowQueries.TraceFlow(EndpointGraph(), "cs::Missing", maxDepth: 2, maxSteps: 10);

        Assert.False(result.SeedFound);
        Assert.Empty(result.Steps);
    }

    [Fact]
    public void TraceFlow_DepthLimit_IsReportedIndependently()
    {
        var result = FlowQueries.TraceFlow(EndpointGraph(), "endpoint::POST /api/orders", maxDepth: 2, maxSteps: 100);

        Assert.True(result.ReachedDepthLimit);
        Assert.False(result.TruncatedBySteps);
        Assert.Equal(3, result.Steps.Count);
    }

    [Fact]
    public void FindPath_DepthLimit_IsReportedWhenNoPathWithinDepth()
    {
        var path = FlowQueries.FindPath(EndpointGraph(), "endpoint::POST /api/orders", "ext::db:ORDERS", maxDepth: 2);

        Assert.False(path.Found);
        Assert.True(path.ReachedDepthLimit);
    }

    [Fact]
    public void FindPath_NoRoute_ReturnsNotFound()
    {
        var path = FlowQueries.FindPath(EndpointGraph(), "cs::Orders.Save", "endpoint::POST /api/orders", maxDepth: 4);

        Assert.False(path.Found);
        Assert.Empty(path.Steps);
    }
}
