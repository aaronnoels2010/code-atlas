using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

/// <summary>H-C1: a lone surrogate escape in any string of the answer never refuses the answer; at most the single element is dropped.</summary>
public class MapperSurrogateTests
{
    private const string Bad = "x\\ud800y";
    private const string Clean = "x�y";
    private const string Ok = "ts::ok";

    private static string Node(string id, string name = "n", string facets = "{}", string span = "null") =>
        $$$"""{"id":"{{{id}}}","kind":"type","name":"{{{name}}}","span":{{{span}}},"facets":{{{facets}}}}""";

    private static string Edge(string from = Ok, string to = Ok, string kind = "references") =>
        $$$"""{"from":"{{{from}}}","to":"{{{to}}}","kind":"{{{kind}}}","confidence":"exact","facets":{}}""";

    private static string Call(string path = "src/a.ts", string method = "GET", string raw = "\"/a\"") =>
        $$$"""{"path":"{{{path}}}","span":{"l1":6,"c1":9,"l2":6,"c2":30},"method":"{{{method}}}","rawPath":{{{raw}}},"language":"typescript"}""";

    private static GraphFragment Map(string nodes = "", string edges = "", string calls = "", string diagnostics = "")
    {
        var r = FrontendMapper.Map(MapperTests.Answer(nodes: Node(Ok) + (nodes.Length > 0 ? "," + nodes : ""), edges: edges, calls: calls, diagnostics: diagnostics));
        Assert.True(r.Error is null, "the answer was refused: " + r.Error);
        Assert.Contains(r.Fragment!.Nodes, n => n.Id == Ok);
        return r.Fragment!;
    }

    private static int Dropped(GraphFragment f) => f.Diagnostics.Count(d => d.Code == "frontend.element-dropped");

    [Fact]
    public void A_node_id_with_a_lone_surrogate_drops_only_that_node()
    {
        var f = Map(Node("ts::" + Bad) + "," + Node("ts::other"));
        Assert.Equal(new[] { Ok, "ts::other" }, f.Nodes.Select(n => n.Id).ToArray());
        Assert.Equal(1, Dropped(f));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_edge_end_with_a_lone_surrogate_drops_only_that_edge(bool from)
    {
        var f = Map(Node("ts::other"), Edge(from: from ? "ts::" + Bad : Ok, to: from ? Ok : "ts::" + Bad) + "," + Edge(to: "ts::other"));
        var e = Assert.Single(f.Edges);
        Assert.Equal("ts::other", e.To);
        Assert.Equal(1, Dropped(f));
    }

    [Fact]
    public void A_name_with_a_lone_surrogate_keeps_the_node_with_a_replacement_char()
    {
        var f = Map(Node("ts::b", name: Bad));
        Assert.Equal(Clean, f.Nodes.Single(n => n.Id == "ts::b").Name);
        Assert.Equal(0, Dropped(f));
    }

    [Fact]
    public void A_facet_key_or_value_with_a_lone_surrogate_keeps_the_node_and_the_other_facets()
    {
        var f = Map(Node("ts::b", facets: $$$"""{"k{{{Bad}}}":"v","k2":"{{{Bad}}}","k3":"fine"}"""));
        var facets = f.Nodes.Single(n => n.Id == "ts::b").Facets;
        Assert.Equal("v", facets["k" + Clean]);
        Assert.Equal(Clean, facets["k2"]);
        Assert.Equal("fine", facets["k3"]);
    }

    [Fact]
    public void A_span_file_with_a_lone_surrogate_keeps_the_node()
    {
        var f = Map(Node("ts::b", span: $$$"""{"path":"a{{{Bad}}}.ts","l1":1,"c1":1,"l2":1,"c2":2}"""));
        Assert.Equal("a" + Clean + ".ts", f.Nodes.Single(n => n.Id == "ts::b").Span!.FilePath);
    }

    [Fact]
    public void A_call_path_with_a_lone_surrogate_drops_only_that_call()
    {
        var f = Map(calls: Call(path: "src/" + Bad + ".ts") + "," + Call());
        Assert.Single(f.Nodes, n => n.Kind == "callsite");
        Assert.Equal(1, Dropped(f));
    }

    [Fact]
    public void A_call_method_or_raw_path_with_a_lone_surrogate_keeps_the_call()
    {
        var f = Map(calls: Call(method: "P" + Bad) + "," + Call(raw: $"\"/a{Bad}\"").Replace("6,\"c1\":9", "7,\"c1\":9"));
        Assert.Equal(2, f.Nodes.Count(n => n.Kind == "callsite"));
        Assert.Equal(0, Dropped(f));
    }

    [Fact]
    public void A_diagnostic_message_or_path_with_a_lone_surrogate_is_kept_cleaned()
    {
        var f = Map(diagnostics: $$$"""{"code":"c.one","message":"m{{{Bad}}}","path":"p{{{Bad}}}.ts","line":3,"column":4}""");
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("m" + Clean, d.Message);
        Assert.Equal("p" + Clean + ".ts", d.Span!.FilePath);
    }

    [Fact]
    public void A_diagnostic_code_with_a_lone_surrogate_drops_only_that_diagnostic()
    {
        var f = Map(diagnostics: $$$"""{"code":"c{{{Bad}}}","message":"m","path":null},{"code":"c.two","message":"m","path":null}""");
        Assert.Contains(f.Diagnostics, d => d.Code == "c.two");
        Assert.Equal(1, Dropped(f));
    }

    [Fact]
    public void A_surrogate_pair_escape_is_read_as_one_character()
    {
        var f = Map(Node("ts::b", name: "a\\ud83d\\ude00b"));
        Assert.Equal("a😀b", f.Nodes.Single(n => n.Id == "ts::b").Name);
    }
}

/// <summary>Extra hostile cases: other repo text that must not make the mapper refuse the whole answer.</summary>
public class MapperRefusalTests
{
    private static string Call(string method, string raw, int col = 9) =>
        $$$"""{"path":"src/a.ts","span":{"l1":6,"c1":{{{col}}},"l2":6,"c2":30},"method":{{{method}}},"rawPath":{{{raw}}},"language":"typescript"}""";

    public static TheoryData<string, string> Odd() => new()
    {
        { "\"GET\"", "\"\"" },
        { "\"\"", "\"/a\"" },
        { "\"g e t\"", "\"/a b%zz\"" },
        { "\"GET\"", "\"http://[::1\"" },
        { "\"GET\"", "\"//\"" },
        { "\"GET\"", "\"%\"" },
        { "\"GET\"", "\"/a?b=%E0%A4%A\"" },
        { "\"\\u0000\"", "\"/\\u0000\\u0001\"" },
        { "\"GET\"", "\"" + "/a/../".PadRight(70000, 'z') + "\"" },
        { "\"" + new string('m', 100000) + "\"", "\"/a\"" },
        { "\"GET\"", "\"https://user:pw@[bad/x\"" },
        { "\"GET\"", "\"\\u2028\\u0085/x\"" },
    };

    [Theory]
    [MemberData(nameof(Odd))]
    public void Odd_call_text_never_refuses_the_answer(string method, string raw)
    {
        var r = FrontendMapper.Map(MapperTests.Answer(nodes: MapperTests.N("ts::ok"), calls: Call(method, raw)));
        Assert.True(r.Error is null, "the answer was refused: " + r.Error);
        Assert.Contains(r.Fragment!.Nodes, n => n.Id == "ts::ok");
    }

    [Fact]
    public void Many_dropped_or_odd_elements_never_refuse_the_answer()
    {
        var bad = string.Join(",", Enumerable.Range(0, 500).Select(i => $$$"""{"id":"x\ud800{{{i}}}","kind":"type","name":"n","span":null,"facets":{}}"""));
        var r = FrontendMapper.Map(MapperTests.Answer(nodes: MapperTests.N("ts::ok") + "," + bad));
        Assert.True(r.Error is null, r.Error);
        Assert.Single(r.Fragment!.Nodes);
        Assert.Equal(200, r.Fragment.Diagnostics.Count(d => d.Code == "frontend.element-dropped")); // capped like every code
    }
}
