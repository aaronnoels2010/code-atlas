using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>Real Node and the real toolchain: the scan of fixtures/vue-ts equals the README oracle.</summary>
public class E2EFixtureTests
{
    private const string CSharpAnchor = "ffdbc7311e57512702a97bd7d80d4aa1c37967c922586f8ac0e7041e166c4ea4";
    private const string WebJsAnchor = "38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198";
    private const string Fe = "frontend-ts";

    private static readonly string[] Files =
    [
        "src/main.ts", "src/types.ts", "src/util/format.ts", "src/api/orders.ts",
        "src/App.vue", "src/components/OrderList.vue", "src/components/OrderRow.vue", "src/components/OrderDetail.vue",
    ];

    private static readonly (string Id, string Name, bool Setup)[] Components =
    [
        ("vue::src/App.vue", "App", true),
        ("vue::src/components/OrderList.vue", "OrderList", true),
        ("vue::src/components/OrderRow.vue", "OrderRowItem", false),
        ("vue::src/components/OrderDetail.vue", "OrderDetail", true),
    ];

    private static readonly string[] Declarations =
    [
        "ts::src/types.ts#Order", "ts::src/types.ts#Order.id", "ts::src/types.ts#Order.total", "ts::src/types.ts#OrderId", "ts::src/types.ts#Status",
        "ts::src/util/format.ts#formatOrder", "ts::src/util/format.ts#formatTotal",
        "ts::src/api/orders.ts#IOrdersApi", "ts::src/api/orders.ts#IOrdersApi.list", "ts::src/api/orders.ts#IOrdersApi.get",
        "ts::src/api/orders.ts#OrdersApi", "ts::src/api/orders.ts#OrdersApi.list", "ts::src/api/orders.ts#OrdersApi.get",
        "ts::src/api/orders.ts#OrdersApi.create", "ts::src/api/orders.ts#OrdersApi.remove", "ts::src/api/orders.ts#OrdersApi.base",
        "ts::src/api/orders.ts#listOrders",
        "ts::src/components/OrderList.vue#reload", "ts::src/components/OrderDetail.vue#load",
    ];

    private static string F(string p) => "file::" + p;
    private const string Orders = "ts::src/api/orders.ts#";

    private static readonly (string From, string Kind, string To, Confidence C)[] FrontendEdges =
    [
        // declares
        (F("src/types.ts"), "declares", "ts::src/types.ts#Order", Confidence.Exact),
        (F("src/types.ts"), "declares", "ts::src/types.ts#OrderId", Confidence.Exact),
        (F("src/types.ts"), "declares", "ts::src/types.ts#Status", Confidence.Exact),
        (F("src/util/format.ts"), "declares", "ts::src/util/format.ts#formatOrder", Confidence.Exact),
        (F("src/util/format.ts"), "declares", "ts::src/util/format.ts#formatTotal", Confidence.Exact),
        (F("src/api/orders.ts"), "declares", Orders + "IOrdersApi", Confidence.Exact),
        (F("src/api/orders.ts"), "declares", Orders + "OrdersApi", Confidence.Exact),
        (F("src/api/orders.ts"), "declares", Orders + "listOrders", Confidence.Exact),
        (F("src/App.vue"), "declares", "vue::src/App.vue", Confidence.Exact),
        (F("src/components/OrderList.vue"), "declares", "vue::src/components/OrderList.vue", Confidence.Exact),
        (F("src/components/OrderRow.vue"), "declares", "vue::src/components/OrderRow.vue", Confidence.Exact),
        (F("src/components/OrderDetail.vue"), "declares", "vue::src/components/OrderDetail.vue", Confidence.Exact),
        ("ts::src/types.ts#Order", "declares", "ts::src/types.ts#Order.id", Confidence.Exact),
        ("ts::src/types.ts#Order", "declares", "ts::src/types.ts#Order.total", Confidence.Exact),
        (Orders + "IOrdersApi", "declares", Orders + "IOrdersApi.list", Confidence.Exact),
        (Orders + "IOrdersApi", "declares", Orders + "IOrdersApi.get", Confidence.Exact),
        (Orders + "OrdersApi", "declares", Orders + "OrdersApi.list", Confidence.Exact),
        (Orders + "OrdersApi", "declares", Orders + "OrdersApi.get", Confidence.Exact),
        (Orders + "OrdersApi", "declares", Orders + "OrdersApi.create", Confidence.Exact),
        (Orders + "OrdersApi", "declares", Orders + "OrdersApi.remove", Confidence.Exact),
        (Orders + "OrdersApi", "declares", Orders + "OrdersApi.base", Confidence.Exact),
        ("vue::src/components/OrderList.vue", "declares", "ts::src/components/OrderList.vue#reload", Confidence.Exact),
        ("vue::src/components/OrderDetail.vue", "declares", "ts::src/components/OrderDetail.vue#load", Confidence.Exact),
        // depends_on
        (F("src/main.ts"), "depends_on", "ext::npm:vue", Confidence.Exact),
        (F("src/main.ts"), "depends_on", F("src/App.vue"), Confidence.Exact),
        (F("src/App.vue"), "depends_on", F("src/components/OrderList.vue"), Confidence.Exact),
        (F("src/App.vue"), "depends_on", F("src/components/OrderDetail.vue"), Confidence.Exact),
        (F("src/components/OrderList.vue"), "depends_on", F("src/api/orders.ts"), Confidence.Exact),
        (F("src/components/OrderList.vue"), "depends_on", F("src/components/OrderRow.vue"), Confidence.Exact),
        (F("src/components/OrderRow.vue"), "depends_on", "ext::npm:vue", Confidence.Exact),
        (F("src/components/OrderRow.vue"), "depends_on", F("src/util/format.ts"), Confidence.Exact),
        (F("src/components/OrderDetail.vue"), "depends_on", F("src/api/orders.ts"), Confidence.Exact),
        (F("src/api/orders.ts"), "depends_on", "ext::npm:axios", Confidence.Exact),
        (F("src/util/format.ts"), "depends_on", F("src/types.ts"), Confidence.Exact),
        // calls
        (Orders + "listOrders", "calls", Orders + "OrdersApi.list", Confidence.Exact),
        ("ts::src/components/OrderList.vue#reload", "calls", Orders + "listOrders", Confidence.Exact),
        ("ts::src/components/OrderDetail.vue#load", "calls", Orders + "OrdersApi.get", Confidence.Exact),
        // references
        (Orders + "listOrders", "references", Orders + "OrdersApi", Confidence.Exact),
        ("vue::src/App.vue", "references", "vue::src/components/OrderList.vue", Confidence.Exact),
        ("vue::src/App.vue", "references", "vue::src/components/OrderDetail.vue", Confidence.Exact),
        ("vue::src/components/OrderList.vue", "references", "vue::src/components/OrderRow.vue", Confidence.Exact),
        // implements
        (Orders + "OrdersApi", "implements", Orders + "IOrdersApi", Confidence.Exact),
    ];

    private static readonly string[] Structural = ["declares", "depends_on", "calls", "references", "implements"];

    private static readonly (string Id, string Name)[] CallSites =
    [
        ("callsite::src/api/orders.ts#12:12", "GET /api/orders"),
        ("callsite::src/api/orders.ts#15:12", "GET /api/orders/{}"),
        ("callsite::src/api/orders.ts#18:12", "POST /api/orders"),
        ("callsite::src/api/orders.ts#21:12", "DELETE <dynamic>"),
        ("callsite::src/api/orders.ts#24:11", "GET /api/missing"),
        ("callsite::src/api/orders.ts#25:11", "GET /api/orders/new"),
        ("callsite::src/api/orders.ts#26:11", "GET <dynamic>"),
    ];

    private static readonly (string From, string To, Confidence C)[] Consumes =
    [
        ("callsite::src/api/orders.ts#12:12", "endpoint::GET /api/orders", Confidence.Exact),
        ("callsite::src/api/orders.ts#15:12", "endpoint::GET /api/orders/{}", Confidence.Heuristic),
        ("callsite::src/api/orders.ts#15:12", "endpoint::GET /api/orders/new", Confidence.Heuristic),
        ("callsite::src/api/orders.ts#18:12", "endpoint::POST /api/orders", Confidence.Exact),
        ("callsite::src/api/orders.ts#21:12", "ext::http <dynamic>", Confidence.Unresolved),
        ("callsite::src/api/orders.ts#24:11", "ext::http GET /api/missing", Confidence.Unresolved),
        ("callsite::src/api/orders.ts#25:11", "endpoint::GET /api/orders/new", Confidence.Heuristic),
        ("callsite::src/api/orders.ts#25:11", "endpoint::GET /api/orders/{}", Confidence.Heuristic),
        ("callsite::src/api/orders.ts#26:11", "ext::http <dynamic>", Confidence.Unresolved),
    ];

    private static async Task<(string Id, Graph Graph)> Scan(params string[] flags)
    {
        ToolchainSetup.Require();
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await CliHarness.Run(["scan", repo, "--out", snap, .. flags]);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        return (r.Out.Trim(), E2ESupport.ReadGraph(snap));
    }

    private static string Show(IEnumerable<string> items) => string.Join("\n", items.Order(StringComparer.Ordinal));

    [Fact]
    public async Task Scan_of_vue_ts_gives_the_same_snapshot_isolated_and_in_process()
    {
        var isolated = await Scan();
        var inProcess = await Scan("--in-process");
        Assert.Matches("^[0-9a-f]{64}$", isolated.Id);
        Assert.Equal(isolated.Id, inProcess.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Frontend_nodes_equal_the_readme(bool inProcess)
    {
        var g = (await Scan(inProcess ? ["--in-process"] : [])).Graph;
        var mine = g.Nodes.Where(n => n.Extractor == Fe && n.Kind != "callsite").ToList();

        var expected = Files.Select(F).Concat(Components.Select(c => c.Id)).Concat(Declarations).Concat(["ext::npm:vue", "ext::npm:axios"]);
        Assert.Equal(Show(expected), Show(mine.Select(n => n.Id)));

        foreach (var f in Files)
            Assert.Equal(f.EndsWith(".vue") ? "vue" : "typescript", mine.Single(n => n.Id == F(f)).Facets["core.language"]);
        foreach (var (id, name, setup) in Components)
        {
            var n = mine.Single(x => x.Id == id);
            Assert.Equal("type", n.Kind);
            Assert.Equal(name, n.Name);
            Assert.Equal("true", n.Facets["vue.component"]);
            Assert.Equal(setup ? "true" : "false", n.Facets["vue.setup"]);
            Assert.Equal("vue", n.Facets["core.language"]);
        }
        Assert.Equal(4, mine.Count(n => n.Facets.GetValueOrDefault("vue.component") == "true"));
        Assert.DoesNotContain(g.Nodes, n => n.Id.Contains("types.d.ts"));
        Assert.DoesNotContain(g.Nodes, n => n.Id.StartsWith("ext::module:"));
    }

    [Fact]
    public async Task Frontend_edges_equal_the_readme()
    {
        var g = (await Scan()).Graph;
        string Key((string From, string Kind, string To, Confidence C) e) => $"{e.From} {e.Kind} {e.To} {e.C}";
        var actual = g.Edges.Where(e => e.Extractor == Fe && Structural.Contains(e.Kind)).Select(e => $"{e.From} {e.Kind} {e.To} {e.Confidence}");
        Assert.Equal(Show(FrontendEdges.Select(Key)), Show(actual));

        Assert.DoesNotContain(g.Edges, e => e.From == F("src/components/OrderList.vue") && e.To.EndsWith("#reload"));
        Assert.DoesNotContain(g.Edges, e => e.Extractor == Fe && (e.To.Contains("RouterView") || e.To.Contains("el-button")));
        Assert.DoesNotContain(g.Edges, e => e.Extractor == Fe && e.Kind == "inherits");
    }

    [Fact]
    public async Task Call_sites_and_linker_result_equal_the_readme()
    {
        var g = (await Scan()).Graph;
        var sites = g.Nodes.Where(n => n.Kind == "callsite").ToList();
        Assert.Equal(Show(CallSites.Select(c => c.Id + " " + c.Name)), Show(sites.Select(n => n.Id + " " + n.Name)));
        var contains = g.Edges.Where(e => e.Kind == "contains" && e.To.StartsWith("callsite::")).ToList();
        Assert.Equal(7, contains.Count);
        Assert.All(contains, e => Assert.Equal(F("src/api/orders.ts"), e.From));
        Assert.Equal("true", sites.Single(n => n.Id.EndsWith("#21:12")).Facets["http.dynamic"]);
        Assert.Equal("POST", sites.Single(n => n.Id.EndsWith("#18:12")).Facets["http.method"]);

        var consumes = g.Edges.Where(e => e.Kind == "consumes").ToList();
        Assert.Equal(9, consumes.Count);
        Assert.Equal(Show(Consumes.Select(c => $"{c.From} {c.To} {c.C}")), Show(consumes.Select(e => $"{e.From} {e.To} {e.Confidence}")));

        Assert.Equal(2, g.Diagnostics.Count(d => d.Code == "link.http-dynamic"));
        Assert.Equal(1, g.Diagnostics.Count(d => d.Code == "link.http-no-endpoint"));

        var endpoints = g.Nodes.Where(n => n.Kind == "endpoint").Select(n => n.Id).ToList();
        Assert.Equal(Show(["endpoint::GET /api/orders", "endpoint::GET /api/orders/{}", "endpoint::POST /api/orders", "endpoint::DELETE /api/orders/{}", "endpoint::GET /api/orders/new", "endpoint::GET /health"]), Show(endpoints));
        var consumed = consumes.Select(e => e.To).ToHashSet();
        Assert.Equal(["endpoint::DELETE /api/orders/{}", "endpoint::GET /health"], endpoints.Where(e => !consumed.Contains(e)).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public async Task Snapshot_is_schema_valid_and_has_no_repair_or_frontend_diagnostics()
    {
        var g = (await Scan()).Graph;
        Assert.Empty(SchemaValidator.Validate(g));
        Assert.DoesNotContain(g.Diagnostics, d => d.Code.StartsWith("scan."));
        Assert.DoesNotContain(g.Diagnostics, d => d.Code.StartsWith("frontend.") || d.Code.StartsWith("isolation."));
    }

    [Fact]
    public async Task Anchors_of_csharp_mixed_and_web_js_stay_and_hold_no_frontend_file()
    {
        foreach (var root in new[] { CliHarness.FixtureRoot, CliHarness.WebJsRoot })
            Assert.DoesNotContain(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories),
                f => new[] { ".ts", ".tsx", ".mts", ".cts", ".vue" }.Contains(Path.GetExtension(f).ToLowerInvariant()));

        var a = await CliHarness.Run("scan", CliHarness.FixtureRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"));
        var b = await CliHarness.Run("scan", CliHarness.WebJsRoot, "--out", Path.Combine(CliHarness.TempDir(), "s"));
        Assert.Equal(0, a.Code);
        Assert.Equal(CSharpAnchor, a.Out.Trim());
        Assert.Equal(0, b.Code);
        Assert.Equal(WebJsAnchor, b.Out.Trim());
    }
}
