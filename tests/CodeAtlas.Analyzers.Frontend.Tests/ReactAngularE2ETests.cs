using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

/// <summary>Real Node and the real toolchain over the read-only oracle fixtures (run 20261211-react-angular-support).</summary>
public class ReactAngularE2ETests
{
    private static string FixtureRoot(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", name);
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("fixtures/" + name + " not found above " + AppContext.BaseDirectory);
    }

    private static string ModulesDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "CodeAtlas.Analyzers.Frontend", "node", "node_modules");
            if (File.Exists(Path.Combine(candidate, "typescript", "package.json"))) return candidate;
        }
        throw new DirectoryNotFoundException("Run: npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node");
    }

    private static string NodeOnPath() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "node.exe" : "node")).FirstOrDefault(File.Exists)
        ?? throw new InvalidOperationException("Node.js was not found on PATH.");

    private static GraphFragment AnalyzeFixture(string name, params (string Path, string Language)[] files)
    {
        var root = FixtureRoot(name);
        var analyzer = new FrontendAnalyzer(new FrontendOptions(NodeOnPath(), ModulesDir(), Path.Combine(AppContext.BaseDirectory, "node", "analyze.mjs")));
        var order = new WorkOrder(root,
            files.Select(f => new ScannedFile(f.Path, f.Language, "h", new FileInfo(Path.Combine(root, f.Path.Replace('/', Path.DirectorySeparatorChar))).Length)).ToList(), []);
        return analyzer.Analyze(order);
    }

    private static Edge? Find(GraphFragment f, string from, string kind, string to) =>
        f.Edges.FirstOrDefault(e => e.From == from && e.Kind == kind && e.To == to);

    [Fact]
    public void React_fixture_gives_jsx_calls_edges()
    {
        var f = AnalyzeFixture("react-tsx",
            ("src/main.tsx", "typescript"), ("src/App.tsx", "typescript"),
            ("src/components/Greeting.tsx", "typescript"), ("src/components/UserBadge.jsx", "typescript"));
        const string app = "ts::src/App.tsx#App";
        Assert.Contains(f.Nodes, n => n.Id == app);
        var greeting = Find(f, app, "calls", "ts::src/components/Greeting.tsx#Greeting");
        Assert.NotNull(greeting);
        Assert.Equal("true", greeting!.Facets["react.jsx"]);
        var badge = Find(f, app, "calls", "ts::src/components/UserBadge.jsx#UserBadge");
        Assert.NotNull(badge);
        Assert.Equal("true", badge!.Facets["react.jsx"]);
        Assert.NotNull(Find(f, "file::src/components/Greeting.tsx", "depends_on", "ext::npm:react"));
    }

    [Fact]
    public void Angular_fixture_gives_component_facts_and_edges()
    {
        var f = AnalyzeFixture("angular-ts",
            ("src/app/app.component.ts", "typescript"), ("src/app/child/child.component.ts", "typescript"),
            ("src/app/app.component.html", "angular-template"));
        const string app = "ts::src/app/app.component.ts#AppComponent";
        const string child = "ts::src/app/child/child.component.ts#ChildComponent";
        var appNode = f.Nodes.Single(n => n.Id == app);
        Assert.Equal("true", appNode.Facets["angular.component"]);
        Assert.Equal("app-root", appNode.Facets["angular.selector"]);
        Assert.Equal("true", appNode.Facets["angular.standalone"]);
        var childNode = f.Nodes.Single(n => n.Id == child);
        Assert.Equal("true", childNode.Facets["angular.component"]);
        Assert.Equal("app-child", childNode.Facets["angular.selector"]);

        Assert.NotNull(Find(f, app, "depends_on", "file::src/app/app.component.html"));
        Assert.NotNull(Find(f, app, "references", child));
        var picked = Find(f, app, "calls", "ts::src/app/app.component.ts#AppComponent.onChildPicked");
        Assert.NotNull(picked);
        Assert.Equal("click", picked!.Facets["angular.event"]);
        var select = Find(f, child, "calls", "ts::src/app/child/child.component.ts#ChildComponent.select");
        Assert.NotNull(select);
        Assert.Equal("click", select!.Facets["angular.event"]);
    }

    [Fact]
    public void React_router_fixture_gives_route_endpoints_and_references()
    {
        var f = AnalyzeFixture("react-router",
            ("src/main.tsx", "typescript"), ("src/App.tsx", "typescript"),
            ("src/pages/Home.tsx", "typescript"), ("src/components/Layout.tsx", "typescript"));
        var home = f.Nodes.Single(n => n.Id == "route::/@src/App.tsx");
        Assert.Equal(NodeKinds.Endpoint, home.Kind);
        Assert.Equal("/", home.Facets["ui.route"]);
        Assert.Equal("react-router", home.Facets["ui.framework"]);
        var homeEdge = Find(f, "route::/@src/App.tsx", EdgeKinds.References, "ts::src/pages/Home.tsx#Home");
        Assert.NotNull(homeEdge);
        Assert.Equal("/", homeEdge!.Facets["ui.route"]);
        Assert.NotNull(Find(f, "route::/app@src/App.tsx", EdgeKinds.References, "ts::src/components/Layout.tsx#Layout"));

        var builder = new GraphBuilder();
        builder.Add(f);
        var points = FlowQueries.EntryPoints(new InMemoryGraphQuery(builder.Build()));
        Assert.Contains(points, p => p.Id == "route::/@src/App.tsx");
        Assert.Contains(points, p => p.Id == "route::/app@src/App.tsx");
    }

    [Fact]
    public void Router_objects_fixture_gives_route_endpoints()
    {
        var f = AnalyzeFixture("router-objects",
            ("src/main.tsx", "typescript"), ("src/router.ts", "typescript"),
            ("src/shared/constants/routes.ts", "typescript"),
            ("src/pages/Home.tsx", "typescript"), ("src/pages/UserPage.tsx", "typescript"));
        var users = f.Nodes.Single(n => n.Id == "route::/users/:id@src/router.ts");
        Assert.Equal(NodeKinds.Endpoint, users.Kind);
        Assert.Equal("/users/:id", users.Facets["ui.route"]);
        Assert.Equal("react-router", users.Facets["ui.framework"]);
        Assert.NotNull(Find(f, "route::/users/:id@src/router.ts", EdgeKinds.References, "ts::src/pages/UserPage.tsx#UserPage"));
        Assert.NotNull(Find(f, "route::(layout)#1@src/router.ts", EdgeKinds.References, "ts::src/router.ts#Root"));
        Assert.NotNull(Find(f, "route::(index)#1@src/router.ts", EdgeKinds.References, "ts::src/pages/Home.tsx#Home"));
        Assert.NotNull(Find(f, "route::*@src/router.ts", EdgeKinds.References, "ts::src/router.ts#NotFound"));

        var builder = new GraphBuilder();
        builder.Add(f);
        var points = FlowQueries.EntryPoints(new InMemoryGraphQuery(builder.Build()));
        Assert.Contains(points, p => p.Id == "route::/users/:id@src/router.ts");
        Assert.Contains(points, p => p.Id == "route::(layout)#1@src/router.ts");
        Assert.DoesNotContain(points, p => p.Id == "ts::src/pages/Home.tsx#Home");
    }

    [Fact]
    public void Html_only_order_does_not_trigger_the_analyzer()
    {
        var a = new FrontendAnalyzer();
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [new ScannedFile("a.html", "angular-template", "h", 1)], [])));
        Assert.True(a.CanAnalyze(new WorkOrder("/r",
            [new ScannedFile("a.html", "angular-template", "h", 1), new ScannedFile("a.ts", "typescript", "h", 1)], [])));
    }
}
