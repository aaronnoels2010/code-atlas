using CodeAtlas.Core;
using static CodeAtlas.Analyzers.Web.Tests.Harness;

namespace CodeAtlas.Analyzers.Web.Tests;

public class JsHttpAnalyzerTests
{
    private static string One(string source)
    {
        var s = Summary(Run(source));
        Assert.Single(s);
        return s[0];
    }

    [Fact]
    public void Identity()
    {
        var a = new JsHttpAnalyzer();
        Assert.Equal("js-http-stub", a.Id);
        Assert.Equal("0.1.0", a.Version);
    }

    [Fact]
    public void CanAnalyze_needs_a_javascript_file()
    {
        var a = new JsHttpAnalyzer();
        var js = new ScannedFile("a.js", "javascript", "h", 1);
        var ts = new ScannedFile("a.ts", "typescript", "h", 1);
        Assert.True(a.CanAnalyze(new WorkOrder("/r", [js], [])));
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [ts], [])));
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [], [])));
    }

    [Theory]
    [InlineData("fetch(\"/api/x\")", "GET /api/x @1:1")]
    [InlineData("fetch('/api/x')", "GET /api/x @1:1")]
    [InlineData("fetch(`/api/x`)", "GET /api/x @1:1")]
    [InlineData("fetch(`/api/${id}/y`)", "GET /api/{}/y @1:1")]
    [InlineData("fetch (  \"/api/x\"  )", "GET /api/x @1:1")]
    [InlineData("axios.get('/a')", "GET /a @1:1")]
    [InlineData("axios.post('/a')", "POST /a @1:1")]
    [InlineData("axios.put('/a')", "PUT /a @1:1")]
    [InlineData("axios.delete('/a')", "DELETE /a @1:1")]
    [InlineData("axios.patch('/a')", "PATCH /a @1:1")]
    [InlineData("axios.post('/a', { x: 1 })", "POST /a @1:1")]
    [InlineData("axios . get ( '/A/B/' )", "GET /a/b @1:1")]
    [InlineData("fetch(\"api/x\")", "GET /api/x @1:1")]
    public void Recognised_patterns(string source, string expected) => Assert.Equal(expected, One(source));

    [Theory]
    [InlineData("axios.head('/a')")]
    [InlineData("axios('/a')")]
    [InlineData("foo.fetch('/a')")]
    [InlineData("myfetch('/a')")]
    [InlineData("fetch2('/a')")]
    [InlineData("xaxios.get('/a')")]
    [InlineData("fetch")]
    [InlineData("fetch;")]
    [InlineData("axios.get;")]
    [InlineData("fetch(")]
    [InlineData("fetch(  ")]
    [InlineData("fetch(\"/a\"")]
    public void Not_recognised_or_incomplete(string source) => Assert.Empty(Sites(Run(source)));

    [Fact]
    public void Line_and_column_of_each_call_site()
    {
        var src = "x();\n  fetch('/a');\r\n\tfoo(axios.get('/b'), fetch('/c'));\n";
        Assert.Equal(["GET /a @2:3", "GET /b @3:6", "GET /c @3:23"], Summary(Run(src)));
    }

    [Fact]
    public void Span_covers_the_call_expression()
    {
        var f = Run("  fetch('/a',\n  { method: 'POST' });");
        var span = Assert.Single(Sites(f)).Span!;
        Assert.Equal(new SourceSpan("web/app.js", 1, 3, 2, 22), span);
    }

    [Fact]
    public void Node_and_edge_shape()
    {
        var f = Run("fetch('/Api/Orders/${id}');".Replace("'", "`"), "web/sub/app.js");
        var file = Assert.Single(f.Nodes, n => n.Kind == NodeKinds.File);
        Assert.Equal("file::web/sub/app.js", file.Id);
        Assert.Equal("app.js", file.Name);
        Assert.Null(file.Span);
        Assert.Equal("javascript", file.Facets["core.language"]);
        Assert.Equal("js-http-stub", file.Extractor);
        Assert.Equal("0.1.0", file.ExtractorVersion);

        var site = Assert.Single(Sites(f));
        Assert.Equal("callsite::web/sub/app.js#1:1", site.Id);
        Assert.Equal("GET /api/orders/{}", site.Name);
        Assert.Equal("GET", site.Facets["http.method"]);
        Assert.Equal("/api/orders/{}", site.Facets["http.path"]);
        Assert.Equal("false", site.Facets["http.dynamic"]);
        Assert.Equal("javascript", site.Facets["core.language"]);
        Assert.Equal("web/sub/app.js", site.Span!.FilePath);

        var edge = Assert.Single(f.Edges);
        Assert.Equal(("file::web/sub/app.js", site.Id, EdgeKinds.Contains, Confidence.Exact), (edge.From, edge.To, edge.Kind, edge.Confidence));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void File_without_calls_still_has_a_file_node()
    {
        var f = Run("const a = 1;");
        Assert.Single(f.Nodes);
        Assert.Empty(f.Edges);
    }

    [Fact]
    public void Only_js_and_mjs_files_are_read()
    {
        var f = RunFiles(("a.mjs", "fetch('/m')"), ("b.js", "fetch('/j')"), ("c.ts", "fetch('/t')"), ("d.txt", "fetch('/x')"));
        Assert.Equal(["callsite::a.mjs#1:1", "callsite::b.js#1:1"], Sites(f).Select(n => n.Id));
        Assert.Equal(2, f.Nodes.Count(n => n.Kind == NodeKinds.File));
    }

    // ---- dynamic ----

    [Theory]
    [InlineData("fetch(url)", "GET <dynamic> @1:1")]
    [InlineData("fetch(base + '/x')", "GET <dynamic> @1:1")]
    [InlineData("fetch('/api/orders/' + id)", "GET <dynamic> @1:1")]
    [InlineData("fetch('/api/orders/'+id)", "GET <dynamic> @1:1")]
    [InlineData("fetch(\"/a\" /* c */ + x)", "GET <dynamic> @1:1")]
    [InlineData("fetch(`/a` + x)", "GET <dynamic> @1:1")]
    [InlineData("fetch('/a'.concat(x))", "GET <dynamic> @1:1")]
    [InlineData("fetch('/a' ? 1 : 2)", "GET <dynamic> @1:1")]
    [InlineData("fetch(`${base}/x`)", "GET <dynamic> @1:1")]
    [InlineData("fetch('')", "GET <dynamic> @1:1")]
    [InlineData("fetch(/*c*/ 'a' + b)", "GET <dynamic> @1:1")]
    [InlineData("axios.delete('/api/orders/' + id)", "DELETE <dynamic> @1:1")]
    [InlineData("axios.post(url, data)", "POST <dynamic> @1:1")]
    [InlineData("fetch(a / b)", "GET <dynamic> @1:1")]
    public void Dynamic_call_sites(string source, string expected)
    {
        var f = Run(source);
        Assert.Equal(expected, Summary(f).Single());
        var site = Sites(f).Single();
        Assert.Equal("true", site.Facets["http.dynamic"]);
        Assert.Equal("<dynamic>", site.Facets["http.path"]);
    }

    [Fact]
    public void Literal_followed_by_comma_or_comment_then_paren_is_not_dynamic()
    {
        Assert.Equal("GET /a @1:1", One("fetch('/a' /* c */ )"));
        Assert.Equal("GET /a @1:1", One("fetch('/a' // c\n)"));
        Assert.Equal("GET /a @1:1", One("fetch(/* c */ '/a')"));
    }

    // ---- absolute urls ----

    [Theory]
    [InlineData("fetch('https://host.example/api/Orders?x=1')", "GET /api/orders @1:1")]
    [InlineData("fetch('http://host:8080/a/b#frag')", "GET /a/b @1:1")]
    [InlineData("fetch('HTTPS://host/a')", "GET /a @1:1")]
    [InlineData("fetch('https://host')", "GET / @1:1")]
    [InlineData("fetch('https://host?q=1')", "GET / @1:1")]
    [InlineData("fetch('https://host/')", "GET / @1:1")]
    [InlineData("fetch(`https://host/api/${id}`)", "GET /api/{} @1:1")]
    [InlineData("axios.get('https://h/x/y')", "GET /x/y @1:1")]
    public void Absolute_urls_use_their_path(string source, string expected) => Assert.Equal(expected, One(source));

    // ---- method option ----

    [Theory]
    [InlineData("fetch('/a', { method: 'POST' })", "POST /a")]
    [InlineData("fetch('/a', { method: \"Put\" })", "PUT /a")]
    [InlineData("fetch('/a', { method: `delete` })", "DELETE /a")]
    [InlineData("fetch('/a', {method:'patch'})", "PATCH /a")]
    [InlineData("fetch('/a', { 'method': 'POST' })", "POST /a")]
    [InlineData("fetch('/a', { \"method\" : \"POST\" })", "POST /a")]
    [InlineData("fetch('/a', { headers: {}, method: 'POST', body: x })", "POST /a")]
    [InlineData("fetch('/a', { method: m })", "* /a")]
    [InlineData("fetch('/a', { method: getMethod() })", "* /a")]
    [InlineData("fetch('/a', { method })", "* /a")]
    [InlineData("fetch('/a', { method: `x${y}` })", "* /a")]
    [InlineData("fetch('/a', { method: '' })", "GET /a")]
    [InlineData("fetch('/a', {})", "GET /a")]
    [InlineData("fetch('/a', opts)", "* /a")]
    [InlineData("fetch('/a', getOptions())", "* /a")]
    [InlineData("fetch('/a', (opts))", "* /a")]
    [InlineData("fetch('/a', undefinedOptions)", "* /a")]
    [InlineData("fetch('/a', cond ? { method: 'PUT' } : {})", "* /a")]
    [InlineData("fetch('/a', `{}`)", "* /a")]
    [InlineData("fetch('/a', undefined)", "GET /a")]
    [InlineData("fetch('/a', null)", "GET /a")]
    [InlineData("fetch('/a', )", "GET /a")]
    [InlineData("fetch('/a', {...o})", "GET /a")]
    [InlineData("fetch('/a', { headers: { method: 'POST' } })", "GET /a")]
    [InlineData("fetch('/a', { x: method })", "GET /a")]
    [InlineData("fetch('/a', { submethod: 'POST' })", "GET /a")]
    [InlineData("fetch('/a', { /* method: 'POST' */ })", "GET /a")]
    [InlineData("fetch('/a', { body: 'method: \"POST\"' })", "GET /a")]
    [InlineData("fetch('/a', { x: 1 }, { method: 'POST' })", "GET /a")]
    [InlineData("axios.get('/a', { method: 'POST' })", "GET /a")]
    [InlineData("fetch(\"/api/list\", {[\"method\"]: 'POST'})", "* /api/list")]
    [InlineData("fetch(\"/a\", {[k]: 1, method: 'POST'})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', [k]: 1})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', ...rest})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', a: 1, ...rest})", "* /a")]
    [InlineData("fetch(\"/a\", {...rest, method: 'GET'})", "GET /a")]
    [InlineData("fetch(\"/a\", {...rest, method: 'PUT', b: 2})", "PUT /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', a: 1})", "POST /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', headers: {...h}})", "POST /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', body: {[k]: 1}})", "POST /a")]
    [InlineData("fetch(\"/a\", {headers: {method: 'X'}})", "GET /a")]
    [InlineData("fetch(\"/a\", {headers: {...h}, method: 'PUT'})", "PUT /a")]
    [InlineData("fetch(\"/a\", {method: 'POST' + x})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'PO' + 'ST'})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST'.toLowerCase()})", "* /a")]
    [InlineData("fetch(\"/a\", {method: c ? 'A' : 'B'})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST' /* x */})", "POST /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', method})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', method: 'PUT'})", "PUT /a")]
    [InlineData("fetch(\"/a\", {method: 'PUT', method: m})", "* /a")]
    [InlineData("fetch(\"/a\", {method: m, method: 'PUT'})", "PUT /a")]
    [InlineData("fetch(\"/a\", {method: 'PUT', method: 'POST' + x})", "* /a")]
    [InlineData("fetch(\"/a\", {method: 'POST', ...rest, method: 'PUT'})", "PUT /a")]
    [InlineData("fetch(\"/a\", {...method})", "GET /a")]
    public void Method_option(string source, string expected)
    {
        var f = Run(source);
        var site = Assert.Single(Sites(f));
        Assert.Equal(expected, site.Name);
        Assert.Equal(expected.Split(' ')[0], site.Facets["http.method"]);
    }

    [Fact]
    public void Method_option_search_is_bounded()
    {
        var far = "fetch('/a', { " + new string(' ', 5000) + "method: 'POST' })";
        Assert.Equal("GET /a @1:1", One(far));
    }

    [Theory]
    [InlineData("fetch(\"/a\", // note\n { method: \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\", /* note */ { method: \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\" /* x */, { method: \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\" // x\n, /* y */ // z\n { method: \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\", { // note\n method: \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\", { /* x */ method: \"PUT\", // y\n body: 1 })", "PUT /a")]
    [InlineData("fetch(\"/a\", { method: /* x */ \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\", { method /* x */ : \"PUT\" })", "PUT /a")]
    [InlineData("fetch(\"/a\", { a: 1, // c\n b: 2 })", "GET /a")]
    [InlineData("fetch(\"/a\", // note\n opts)", "* /a")]
    [InlineData("fetch(\"/a\", /* c */ undefined)", "GET /a")]
    [InlineData("fetch(\"/a\", /* c */ null)", "GET /a")]
    public void Comments_between_arguments_and_properties_are_skipped(string source, string expected)
    {
        var site = Assert.Single(Sites(Run(source)));
        Assert.Equal(expected, site.Name);
        Assert.Equal(expected.Split(' ')[0], site.Facets["http.method"]);
    }

    [Fact]
    public void Method_option_search_is_bounded_when_comments_fill_the_window()
    {
        var far = "fetch('/a', /*" + new string(' ', 5000) + "*/ { method: 'POST' })";
        Assert.Equal("GET /a @1:1", One(far));
    }

    // ---- comments and strings ----

    [Fact]
    public void Calls_in_comments_and_strings_are_ignored()
    {
        var src = """
            // fetch("/a")
            /* fetch("/b")
               axios.get("/c") */
            const s1 = 'fetch("/d")';
            const s2 = "axios.post('/e')";
            const s3 = `fetch("/f") ${ "fetch('/g')" } axios.get('/h')`;
            fetch("/real");
            """;
        Assert.Equal(["GET /real @7:1"], Summary(Run(src)));
    }

    [Fact]
    public void Escaped_quotes_do_not_end_strings()
    {
        var src = "const s = 'it\\'s fetch(\"/a\")'; const t = \"a\\\"fetch('/b')\"; fetch('/c');";
        Assert.Equal(["GET /c @1:" + (src.IndexOf("fetch('/c')", StringComparison.Ordinal) + 1)], Summary(Run(src)));
    }

    [Fact]
    public void Line_comment_ends_at_newline_and_carriage_return()
    {
        Assert.Equal(["GET /a @2:1"], Summary(Run("// x\nfetch('/a')")));
        Assert.Equal(["GET /a @1:6"], Summary(Run("// x\rfetch('/a')")));
    }

    [Fact]
    public void Division_is_not_a_comment()
    {
        Assert.Equal(["GET /a @1:8"], Summary(Run("a/b/c; fetch('/a')")));
    }

    [Fact]
    public void Regex_literals_are_not_parsed_two_character_rule()
    {
        // A regex that holds a quote character starts a string for this scanner: the call after it is lost.
        // This documents the known limit: '/' starts a comment only as '//' or '/*'.
        Assert.Empty(Sites(Run("const r = /\"/; fetch('/a'); \n")));
        // A regex without quotes or comment starts does not hide the call.
        Assert.Equal(["GET /a @1:18"], Summary(Run("const r = /ab+/; fetch('/a');")));
    }

    [Fact]
    public void Calls_inside_template_expression_are_found()
    {
        var src = "const s = `x ${ fetch('/in') } y`;";
        Assert.Equal(["GET /in @1:17"], Summary(Run(src)));
    }

    [Fact]
    public void Nested_template_literal()
    {
        Assert.Equal("GET /a/{}/b @1:1", One("fetch(`/a/${ `${x}` }/b`)"));
        Assert.Equal("GET /a/{}/b @1:1", One("fetch(`/a/${ { k: `${x}` }.k }/b`)"));
        Assert.Equal("GET /a/{} @1:1", One("fetch(`/a/${ x ? '}' : \"}\" }`)"));
    }

    [Fact]
    public void Template_nesting_depth_cap_is_16()
    {
        static string Nest(int n)
        {
            var inner = "x";
            for (var i = 0; i < n; i++) inner = "`${" + inner + "}`";
            return $"fetch(`/a/${{{inner}}}`)";
        }
        // Nest(n) wraps n templates inside the outer one: n + 1 template levels.
        Assert.Equal("GET /a/{} @1:1", One(Nest(15)));
        Assert.Equal("GET <dynamic> @1:1", One(Nest(16)));
        Assert.Equal("GET <dynamic> @1:1", One(Nest(200)));
    }

    // ---- unterminated input ----

    [Theory]
    [InlineData("fetch('/a")]
    [InlineData("fetch(\"/a")]
    [InlineData("fetch('/a\nfoo()")]
    [InlineData("fetch(`/a")]
    [InlineData("fetch(`/a${x")]
    [InlineData("fetch(`/a${ `b")]
    [InlineData("fetch(`/a${x}")]
    [InlineData("/* fetch('/a')")]
    [InlineData("// fetch('/a')")]
    [InlineData("const s = 'fetch(\"/a\")")]
    [InlineData("const s = `fetch('/a')")]
    [InlineData("fetch('/a'")]
    [InlineData("fetch('/a' /* c")]
    [InlineData("fetch(")]
    [InlineData("fetch(/* c")]
    [InlineData("axios.get(")]
    [InlineData("'a\\")]
    public void Unterminated_input_gives_no_call_site_and_no_throw(string source)
    {
        var f = Run(source);
        Assert.Empty(Sites(f));
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public void Unterminated_string_ends_at_newline_and_scanning_continues()
    {
        Assert.Equal(["GET /b @2:1"], Summary(Run("const a = 'oops\nfetch(\"/b\")")));
    }

    // ---- fixture ----

    [Fact]
    public void Fixture_app_js_gives_exactly_the_seven_documented_call_sites()
    {
        var root = FixtureRoot();
        var path = "web/app.js";
        var info = new FileInfo(Path.Combine(root, "web", "app.js"));
        var f = new JsHttpAnalyzer().Analyze(new WorkOrder(root, [new ScannedFile(path, "javascript", "h", info.Length)], []));

        var sites = Sites(f);
        Assert.Equal(7, sites.Count);
        var expected = new (string Pos, string Name, string Method, string Path, string Dynamic)[]
        {
            ("6:9", "GET /api/orders", "GET", "/api/orders", "false"),
            ("7:9", "GET /api/orders/{}", "GET", "/api/orders/{}", "false"),
            ("8:9", "POST /api/orders", "POST", "/api/orders", "false"),
            ("9:9", "DELETE <dynamic>", "DELETE", "<dynamic>", "true"),
            ("10:9", "GET /api/missing", "GET", "/api/missing", "false"),
            ("11:9", "GET /api/orders/new", "GET", "/api/orders/new", "false"),
            ("12:9", "GET <dynamic>", "GET", "<dynamic>", "true"),
        };
        foreach (var e in expected)
        {
            var site = Assert.Single(sites, s => $"{s.Span!.StartLine}:{s.Span.StartColumn}" == e.Pos);
            Assert.Equal($"callsite::web/app.js#{e.Pos}", site.Id);
            Assert.Equal(e.Name, site.Name);
            Assert.Equal(e.Method, site.Facets["http.method"]);
            Assert.Equal(e.Path, site.Facets["http.path"]);
            Assert.Equal(e.Dynamic, site.Facets["http.dynamic"]);
        }
        Assert.Equal(7, f.Edges.Count(x => x.Kind == EdgeKinds.Contains && x.From == "file::web/app.js"));
        Assert.Empty(f.Diagnostics);
    }

    // ---- caps ----

    [Fact]
    public void One_mebibyte_boundary()
    {
        const int Cap = 1024 * 1024;
        var call = "fetch('/a');\n";
        string Pad(int size) => call + new string(' ', size - call.Length);

        var ok = Run(Pad(Cap));
        Assert.Single(Sites(ok));
        Assert.Empty(ok.Diagnostics);

        var big = Run(Pad(Cap + 1));
        Assert.Empty(Sites(big));
        var d = Assert.Single(big.Diagnostics);
        Assert.Equal("web.source-too-large", d.Code);
        Assert.Contains("web/app.js", d.Message);
        Assert.Contains(Cap.ToString(), d.Message);
    }

    [Fact]
    public void Too_many_calls_keeps_20000_and_reports_once()
    {
        var f = Run(string.Concat(Enumerable.Repeat("fetch('/a');\n", 20_001)));
        Assert.Equal(20_000, Sites(f).Count);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("web.too-many-calls", d.Code);
        Assert.Contains("web/app.js", d.Message);

        var exact = Run(string.Concat(Enumerable.Repeat("fetch('/a');\n", 20_000)));
        Assert.Equal(20_000, Sites(exact).Count);
        Assert.Empty(exact.Diagnostics);
    }

    // ---- determinism and cancellation ----

    [Fact]
    public void Output_does_not_depend_on_file_order()
    {
        var a = ("z/a.js", "fetch('/a'); fetch(x)");
        var b = ("a/b.js", "axios.get(`/b/${i}`)");
        var one = RunFiles(a, b);
        var two = RunFiles(b, a);
        Assert.Equal(Canon(one), Canon(two));
        Assert.Equal(Canon(one), Canon(RunFiles(a, b)));
    }

    private static string Canon(GraphFragment f) => string.Join("\n",
        f.Nodes.Select(n => $"N {n.Id}|{n.Kind}|{n.Name}|{n.Span}|{string.Join(",", n.Facets.OrderBy(k => k.Key, StringComparer.Ordinal))}")
            .Concat(f.Edges.Select(e => $"E {e.From}>{e.To}|{e.Kind}|{e.Confidence}|{e.Span}"))
            .Concat(f.Diagnostics.Select(d => $"D {d.Code}|{d.Message}")));

    [Fact]
    public void Fragment_order_is_sorted_by_path()
    {
        var f = RunFiles(("z.js", "fetch('/z')"), ("a.js", "fetch('/a')"));
        Assert.Equal(["file::a.js", "callsite::a.js#1:1", "file::z.js", "callsite::z.js#1:1"], f.Nodes.Select(n => n.Id));
    }

    [Fact]
    public void Cancellation_is_honoured_between_files()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var root = Path.Combine(Path.GetTempPath(), "atlas-web-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "a.js"), "fetch('/a')");
            var order = new WorkOrder(root, [new ScannedFile("a.js", "javascript", "h", 11)], []);
            Assert.Throws<OperationCanceledException>(() => new JsHttpAnalyzer().Analyze(order, cts.Token));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Missing_file_gives_a_read_diagnostic_not_an_exception()
    {
        var order = new WorkOrder(Path.GetTempPath(), [new ScannedFile("nope-" + Guid.NewGuid().ToString("N") + ".js", "javascript", "h", 1)], []);
        var f = new JsHttpAnalyzer().Analyze(order);
        Assert.Equal("web.read-failed", Assert.Single(f.Diagnostics).Code);
    }

    // ---- hostile input ----

    public static TheoryData<string, string> Hostile => new()
    {
        { "100k ${ in one template", "fetch(`" + string.Concat(Enumerable.Repeat("${", 100_000)) },
        { "100k ${ closed template", "x = `" + string.Concat(Enumerable.Repeat("${", 100_000)) + "`;" },
        { "1M quotes", new string('"', 1_000_000) },
        { "1M single quotes", new string('\'', 1_000_000) },
        { "1M backticks", new string('`', 1_000_000) },
        { "100k fetch( unclosed", string.Concat(Enumerable.Repeat("fetch(", 100_000)) },
        { "100k axios.get( unclosed", string.Concat(Enumerable.Repeat("axios.get(", 100_000)) },
        { "5k nested parens", "fetch(" + new string('(', 5_000) + "x" + new string(')', 5_000) + ")" },
        { "100k nested templates", string.Concat(Enumerable.Repeat("`${", 100_000)) },
        { "100k fetch with options", string.Concat(Enumerable.Repeat("fetch('/a', { ", 100_000)) },
        { "1M open braces after options", "fetch('/a', " + new string('{', 1_000_000) },
        { "long line", "var s = " + string.Join("+", Enumerable.Repeat("'x'", 100_000)) + "; fetch('/a');" },
        { "1M slash star", string.Concat(Enumerable.Repeat("/*", 500_000)) },
        { "1M closers", new string(')', 500_000) + new string('}', 500_000) },
        { "100k comment starts after options", "fetch('/a', " + string.Concat(Enumerable.Repeat("/*", 100_000)) },
        { "100k line comment starts after options", "fetch('/a', " + string.Concat(Enumerable.Repeat("//\n", 100_000)) },
        { "100k comment starts in options", "fetch('/a', { " + string.Concat(Enumerable.Repeat("/*", 100_000)) },
        { "100k calls with comment before options", string.Concat(Enumerable.Repeat("fetch('/a', //\n", 100_000)) },
        { "100k ... in options", "fetch('/a', {" + string.Concat(Enumerable.Repeat("...", 100_000)) },
        { "100k ... after method", "fetch('/a', {method: 'POST', " + string.Concat(Enumerable.Repeat("...", 100_000)) },
        { "100k [ in options", "fetch('/a', {" + new string('[', 100_000) },
        { "100k [ after method", "fetch('/a', {method: 'POST', " + new string('[', 100_000) },
        { "100k fetch with spread options", string.Concat(Enumerable.Repeat("fetch('/a', {method: 'POST', ...", 100_000)) },
        { "100k fetch with computed options", string.Concat(Enumerable.Repeat("fetch('/a', {[", 100_000)) },
        { "100k duplicate method keys", "fetch('/a', {" + string.Concat(Enumerable.Repeat("method: 'P', ", 100_000)) },
        { "100k non-literal method values", "fetch('/a', {" + string.Concat(Enumerable.Repeat("method: 'P' + ", 100_000)) },
        { "100k spread operands", "fetch('/a', {" + string.Concat(Enumerable.Repeat("...method, ", 100_000)) },
    };

    [Theory]
    [MemberData(nameof(Hostile))]
    public void Hostile_input_finishes_within_two_seconds(string name, string source)
    {
        var (_, elapsed) = Timed(source);
        Assert.True(elapsed < TimeSpan.FromSeconds(2), $"{name} took {elapsed}");
    }

    [Fact]
    public void Hostile_unclosed_fetch_stays_within_caps()
    {
        var f = Run(string.Concat(Enumerable.Repeat("fetch(", 100_000)));
        Assert.Equal(20_000, Sites(f).Count);
        Assert.Equal("web.too-many-calls", Assert.Single(f.Diagnostics).Code);
    }

    [Fact]
    public void Hostile_nested_parens_in_argument_gives_one_dynamic_site()
    {
        var f = Run("fetch(" + new string('(', 5_000) + "x" + new string(')', 5_000) + ")");
        Assert.Equal("GET <dynamic> @1:1", Summary(f).Single());
    }
}
