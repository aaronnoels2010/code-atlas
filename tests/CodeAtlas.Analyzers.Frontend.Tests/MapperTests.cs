using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

public class MapperTests
{
    internal static string Answer(string nodes = "", string edges = "", string calls = "", string diagnostics = "",
        string typescript = "\"5.9.3\"", string vue = "\"3.5.47\"", string protocol = "1") =>
        $$$"""{"protocol":{{{protocol}}},"typescript":{{{typescript}}},"vueSfc":{{{vue}}},"nodes":[{{{nodes}}}],"edges":[{{{edges}}}],"calls":[{{{calls}}}],"diagnostics":[{{{diagnostics}}}]}""";

    internal static string N(string id, string kind = "file", string extra = "") =>
        $$$"""{"id":"{{{id}}}","kind":"{{{kind}}}","name":"n","span":null,"facets":{"ts.kind":"class"}{{{extra}}}}""";

    private static string E(string kind = "calls", string confidence = "exact", string from = "a", string to = "b") =>
        $$$"""{"from":"{{{from}}}","to":"{{{to}}}","kind":"{{{kind}}}","confidence":"{{{confidence}}}","facets":{}}""";

    private static string C(string method = "GET", string raw = "\"/api/x\"", string language = "typescript") =>
        $$$"""{"path":"src/a.ts","span":{"l1":6,"c1":9,"l2":6,"c2":30},"method":"{{{method}}}","rawPath":{{{raw}}},"language":"{{{language}}}"}""";

    private static GraphFragment Ok(string json)
    {
        var r = FrontendMapper.Map(json);
        Assert.True(r.Error is null, r.Error);
        return r.Fragment!;
    }

    [Theory]
    [InlineData("file"), InlineData("type"), InlineData("callable"), InlineData("field"), InlineData("property"), InlineData("external"), InlineData("callsite")]
    public void Maps_every_node_kind(string kind)
    {
        var f = Ok(Answer(nodes: N("x", kind)));
        var node = Assert.Single(f.Nodes);
        Assert.Equal(kind, node.Kind);
        Assert.Equal("frontend-ts", node.Extractor);
        Assert.Equal("class", node.Facets["ts.kind"]);
    }

    [Theory]
    [InlineData("contains"), InlineData("declares"), InlineData("inherits"), InlineData("implements"),
     InlineData("calls"), InlineData("references"), InlineData("depends_on")]
    public void Maps_every_edge_kind(string kind)
    {
        var edge = Assert.Single(Ok(Answer(edges: E(kind))).Edges);
        Assert.Equal(kind, edge.Kind);
        Assert.Equal("frontend-ts", edge.Extractor);
        Assert.Null(edge.Span);
    }

    [Theory]
    [InlineData("exact", Confidence.Exact), InlineData("heuristic", Confidence.Heuristic), InlineData("unresolved", Confidence.Unresolved)]
    public void Maps_every_confidence(string text, Confidence expected) =>
        Assert.Equal(expected, Assert.Single(Ok(Answer(edges: E(confidence: text))).Edges).Confidence);

    [Fact]
    public void Maps_span_facets_and_diagnostics()
    {
        var node = """{"id":"ts::a.ts#A","kind":"type","name":"A","span":{"path":"a.ts","l1":1,"c1":2,"l2":3,"c2":4},"facets":{"ts.exported":true,"vue.candidates":2}}""";
        var diag = """{"code":"frontend.syntax-error","message":"bad","path":"a.ts","line":5,"column":7}""";
        var noPath = """{"code":"frontend.too-many-files","message":"many","path":null}""";
        var f = Ok(Answer(nodes: node, diagnostics: diag + "," + noPath));
        var n = Assert.Single(f.Nodes);
        Assert.Equal(new SourceSpan("a.ts", 1, 2, 3, 4), n.Span);
        Assert.Equal("true", n.Facets["ts.exported"]);
        Assert.Equal("2", n.Facets["vue.candidates"]);
        Assert.Equal(2, f.Diagnostics.Count);
        Assert.Equal(new SourceSpan("a.ts", 5, 7, 5, 7), f.Diagnostics.Single(d => d.Code == "frontend.syntax-error").Span);
        Assert.Null(f.Diagnostics.Single(d => d.Code == "frontend.too-many-files").Span);
        Assert.All(f.Diagnostics, d => Assert.Equal("frontend-ts", d.Extractor));
    }

    [Theory]
    [InlineData("\"5.9.3\"", "\"3.5.47\"", "0.1.0+ts5.9.3+vue3.5.47")]
    [InlineData("\"5.9.3\"", "null", "0.1.0+ts5.9.3")]
    public void ExtractorVersion_depends_on_toolchain(string ts, string vue, string expected)
    {
        var r = FrontendMapper.Map(Answer(nodes: N("x"), typescript: ts, vue: vue));
        Assert.Equal(expected, Assert.Single(r.Fragment!.Nodes).ExtractorVersion);
        Assert.Equal(vue == "null" ? null : "3.5.47", r.VueSfc);
    }

    [Fact]
    public void Callsite_literal_path_is_normalized_and_linked_to_file()
    {
        var f = Ok(Answer(calls: C("get", "\"/API/Orders/{}/Items\"")));
        var site = Assert.Single(f.Nodes);
        Assert.Equal("callsite::src/a.ts#6:9", site.Id);
        Assert.Equal(NodeKinds.CallSite, site.Kind);
        Assert.Equal("GET /api/orders/{}/items", site.Name);
        Assert.Equal(new SourceSpan("src/a.ts", 6, 9, 6, 30), site.Span);
        Assert.Equal("GET", site.Facets["http.method"]);
        Assert.Equal("/api/orders/{}/items", site.Facets["http.path"]);
        Assert.Equal("false", site.Facets["http.dynamic"]);
        Assert.Equal("typescript", site.Facets["core.language"]);
        var edge = Assert.Single(f.Edges);
        Assert.Equal(("file::src/a.ts", "callsite::src/a.ts#6:9", EdgeKinds.Contains, Confidence.Exact),
            (edge.From, edge.To, edge.Kind, edge.Confidence));
    }

    [Fact]
    public void Callsite_post_keeps_method_and_vue_language()
    {
        var site = Assert.Single(Ok(Answer(calls: C("POST", "\"/api/orders\"", "vue"))).Nodes);
        Assert.Equal("POST /api/orders", site.Name);
        Assert.Equal("vue", site.Facets["core.language"]);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"{}/orders\"")]
    [InlineData("\"\"")]
    [InlineData("\"${base}/orders\"")]
    public void Callsite_dynamic_path_uses_the_stub_text(string raw)
    {
        var site = Assert.Single(Ok(Answer(calls: C(raw: raw))).Nodes);
        Assert.Equal("GET <dynamic>", site.Name);
        Assert.Equal("<dynamic>", site.Facets["http.path"]);
        Assert.Equal("true", site.Facets["http.dynamic"]);
    }

    [Fact]
    public void Dynamic_path_text_is_pinned_to_the_web_stub_value() =>
        Assert.Equal("<dynamic>", FrontendTexts.DynamicPath);

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("")]
    public void Rejects_non_object_documents(string json) => Assert.NotNull(FrontendMapper.Map(json).Error);

    public static TheoryData<string> BadAnswers() => new()
    {
        Answer(protocol: "2"),
        Answer(protocol: "\"1\""),
        Answer(typescript: "null"),
        Answer(typescript: "5"),
        Answer(nodes: N("x", "weird")),
        Answer(nodes: N("x", "repository")),
        Answer(nodes: N("x", "File")),
        Answer(nodes: """{"kind":"file","name":"n","span":null}"""),
        Answer(nodes: """{"id":5,"kind":"file","name":"n"}"""),
        Answer(nodes: """{"id":"x","kind":"file"}"""),
        Answer(nodes: """{"id":"x","kind":"file","name":"n","span":"a"}"""),
        Answer(nodes: """{"id":"x","kind":"file","name":"n","span":{"path":"a","l1":"1","c1":1,"l2":1,"c2":1}}"""),
        Answer(nodes: """{"id":"x","kind":"file","name":"n","facets":{"a":{}}}"""),
        Answer(nodes: """{"id":"x","kind":"file","name":"n","facets":[]}"""),
        Answer(nodes: N("x") + "," + N("x")),
        Answer(nodes: "5"),
        Answer(edges: E("weird")),
        Answer(edges: E("code_behind")),
        Answer(edges: E(confidence: "Exact")),
        Answer(edges: E(confidence: "maybe")),
        Answer(edges: """{"to":"b","kind":"calls","confidence":"exact"}"""),
        Answer(edges: """{"from":"a","to":"b","kind":"calls"}"""),
        Answer(edges: """{"from":"a","to":"b","kind":"calls","confidence":"exact","facets":[1]}"""),
        Answer(edges: E() + "," + E()),
        Answer(calls: """{"path":"a.ts","span":{"l1":1,"c1":1,"l2":1,"c2":2},"method":null,"rawPath":null,"language":"typescript"}"""),
        Answer(calls: C(raw: "5")),
        Answer(calls: C(language: "java")),
        Answer(calls: """{"path":"a.ts","span":{"l1":1,"c1":1,"l2":1,"c2":2},"method":"GET","language":"typescript"}"""),
        Answer(calls: """{"path":"a.ts","method":"GET","rawPath":null,"language":"typescript"}"""),
        Answer(calls: C() + "," + C()),
        Answer(nodes: N("callsite::src/a.ts#6:9", "callsite"), calls: C()),
        Answer(diagnostics: """{"message":"m","path":null}"""),
        Answer(diagnostics: """{"code":"c","message":"m","path":3}"""),
        Answer(diagnostics: """{"code":"c","message":"m","path":"a","line":"x"}"""),
        """{"protocol":1,"typescript":"5","vueSfc":null,"nodes":{},"edges":[],"calls":[],"diagnostics":[]}""",
        """{"protocol":1,"typescript":"5","vueSfc":null,"edges":[],"calls":[],"diagnostics":[]}""",
        """{"protocol":1,"typescript":"5","vueSfc":7,"nodes":[],"edges":[],"calls":[],"diagnostics":[]}""",
    };

    [Theory]
    [MemberData(nameof(BadAnswers))]
    public void Bad_shape_rejects_the_whole_answer(string json)
    {
        var r = FrontendMapper.Map(json);
        Assert.Null(r.Fragment);
        Assert.False(string.IsNullOrEmpty(r.Error));
    }

    [Fact]
    public void One_bad_element_among_good_ones_rejects_everything()
    {
        var r = FrontendMapper.Map(Answer(nodes: N("a") + "," + N("b", "weird") + "," + N("c")));
        Assert.Null(r.Fragment);
    }

    // F-C2: one cleaning helper for every text of the answer.
    private const string Dirty = "a\\u001b[31m\\u001b]0;evil\\u0007b\\nc\\u0000d\\u0085e\\u007ff\\u2028g\\u2029h";
    private const string Clean = "a�[31m�]0;evil�b�c�d�e�f�g�h";

    private static string Raw(string id, string kind = "type", string name = "n", string facets = "{}", string span = "null") =>
        $$$"""{"id":"{{{id}}}","kind":"{{{kind}}}","name":"{{{name}}}","span":{{{span}}},"facets":{{{facets}}}}""";

    [Fact]
    public void Control_characters_become_U_FFFD_in_ids_names_paths_facets_and_messages()
    {
        var span = $$$"""{"path":"p{{{Dirty}}}.ts","l1":1,"c1":1,"l2":1,"c2":2}""";
        var nodes = Raw("ts::" + Dirty, name: Dirty, facets: $$$"""{"k{{{Dirty}}}":"v{{{Dirty}}}"}""", span: span);
        var diag = $$$"""{"code":"frontend.x","message":"m{{{Dirty}}}","path":"d{{{Dirty}}}.ts","line":1,"column":1}""";
        var f = Ok(Answer(nodes: nodes, diagnostics: diag));
        var n = Assert.Single(f.Nodes);
        Assert.StartsWith("ts::" + Clean + "~", n.Id);
        Assert.Equal(Clean, n.Name);
        Assert.Equal("v" + Clean, n.Facets["k" + Clean]);
        Assert.Equal("p" + Clean + ".ts", n.Span!.FilePath);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("m" + Clean, d.Message);
        Assert.Equal("d" + Clean + ".ts", d.Span!.FilePath);
    }

    [Fact]
    public void A_node_and_an_edge_that_use_the_same_dirty_id_still_reference_one_node()
    {
        var other = "ts::" + new string('x', 600);
        var f = Ok(Answer(
            nodes: Raw("ts::" + Dirty) + "," + Raw(other),
            edges: $$$"""{"from":"ts::{{{Dirty}}}","to":"{{{other}}}","kind":"references","confidence":"exact","facets":{}}"""));
        var ids = f.Nodes.Select(n => n.Id).ToHashSet();
        var e = Assert.Single(f.Edges);
        Assert.Contains(e.From, ids);
        Assert.Contains(e.To, ids);
        Assert.Equal(other, e.To);
    }

    [Fact]
    public void Very_long_texts_are_truncated_ids_to_2048_names_to_512_and_messages_to_2048()
    {
        var f = Ok(Answer(
            nodes: Raw("ts::" + new string('i', 5000), name: new string('n', 5000)),
            diagnostics: $$$"""{"code":"frontend.x","message":"{{{new string('m', 5000)}}}","path":null}"""));
        Assert.Equal(2048, f.Nodes[0].Id.Length);
        Assert.Equal(512, f.Nodes[0].Name.Length);
        Assert.Equal(2048, f.Diagnostics[0].Message.Length);
    }

    [Fact]
    public void Call_paths_and_the_callsite_ids_are_cleaned_and_match_the_file_node()
    {
        var path = "src/" + Dirty + ".ts";
        var call = $$$"""{"path":"{{{path}}}","span":{"l1":6,"c1":9,"l2":6,"c2":30},"method":"GET","rawPath":"/api/a{{{Dirty}}}","language":"typescript"}""";
        var f = Ok(Answer(nodes: Raw("file::" + path, "file"), calls: call));
        var site = f.Nodes.Single(n => n.Kind == "callsite");
        Assert.DoesNotContain(site.Id + site.Name + site.Span!.FilePath + string.Concat(site.Facets.Values), "\u001b");
        var contains = Assert.Single(f.Edges);
        Assert.StartsWith("file::src/" + Clean + "", contains.From);
        Assert.Contains(contains.From, f.Nodes.Select(n => n.Id));
        Assert.Equal(site.Id, contains.To);
    }

    [Fact]
    public void Cleaning_never_leaves_a_control_character_anywhere()
    {
        Assert.Equal("a�b", FrontendMapper.CleanText("a\u001bb", 10));
        Assert.Equal("���", FrontendMapper.CleanText("\u0000\u009f\u007f", 10));
        Assert.Equal("é日本😀", FrontendMapper.CleanText("é日本😀", 10));
        Assert.Equal("ab", FrontendMapper.CleanText("abcd", 2));
        Assert.Equal("cd", FrontendMapper.CleanText("abcd", 2, keepEnd: true));
        Assert.Equal("a", FrontendMapper.CleanText("a😀", 2)); // never cut a surrogate pair
    }
}
