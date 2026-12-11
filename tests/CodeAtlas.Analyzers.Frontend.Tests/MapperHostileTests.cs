using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

/// <summary>Round 2: repo text must never make the answer unusable.</summary>
public class MapperHostileTests
{
    private static string Suffix(string original) =>
        "~" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(original)))[..8].ToLowerInvariant();

    private static string Raw(string id, string kind = "type", string name = "n", string facets = "{}", string span = "null") =>
        $$$"""{"id":"{{{id}}}","kind":"{{{kind}}}","name":"{{{name}}}","span":{{{span}}},"facets":{{{facets}}}}""";

    private static GraphFragment Ok(string json)
    {
        var r = FrontendMapper.Map(json);
        Assert.True(r.Error is null, r.Error);
        return r.Fragment!;
    }

    private static string Dropped(GraphFragment f) =>
        string.Join("|", f.Diagnostics.Where(d => d.Code == "frontend.element-dropped").Select(d => d.Message));

    // ---- G-C1: the one Id helper ----

    [Fact]
    public void Unchanged_ids_carry_no_suffix() =>
        Assert.Equal("ts::src/a.ts#Foo", FrontendMapper.Id("ts::src/a.ts#Foo"));

    [Fact]
    public void Ids_that_differ_only_in_a_control_character_stay_different()
    {
        var a = FrontendMapper.Id("file::a\u0001b.ts");
        var b = FrontendMapper.Id("file::a\u0002b.ts");
        Assert.NotEqual(a, b);
        Assert.StartsWith("file::a�b.ts~", a);
        Assert.Equal("file::a�b.ts" + Suffix("file::a\u0001b.ts"), a);
    }

    [Fact]
    public void Ids_over_2048_chars_are_cut_to_2048_with_a_hash_and_stay_different()
    {
        var common = "file::" + new string('d', 2100);
        var a = FrontendMapper.Id(common + "A");
        var b = FrontendMapper.Id(common + "B");
        Assert.NotEqual(a, b);
        Assert.Equal(2048, a.Length);
        Assert.Equal(common[..2039] + Suffix(common + "A"), a);
    }

    [Fact]
    public void An_id_of_exactly_2048_chars_is_untouched() =>
        Assert.Equal(new string('x', 2048), FrontendMapper.Id(new string('x', 2048)));

    [Fact]
    public void Id_is_deterministic_and_never_cuts_a_surrogate_pair()
    {
        var text = "ts::" + new string('x', 2040) + "😀😀😀";
        var a = FrontendMapper.Id(text);
        Assert.Equal(a, FrontendMapper.Id(text));
        Assert.True(a.Length <= 2048);
        Assert.False(char.IsHighSurrogate(a[a.IndexOf('~') - 1]));
    }

    [Fact]
    public void Node_ids_edge_ends_and_callsite_ids_agree_for_dirty_and_long_paths()
    {
        var path = "src/" + new string('p', 2100) + "\\u0001.ts";
        var node = Raw("file::" + path, "file");
        var other = Raw("ts::x");
        var edge = $$$"""{"from":"file::{{{path}}}","to":"ts::x","kind":"declares","confidence":"exact","facets":{}}""";
        var call = $$$"""{"path":"{{{path}}}","span":{"l1":6,"c1":9,"l2":6,"c2":30},"method":"GET","rawPath":"/a","language":"typescript"}""";
        var f = Ok(MapperTests.Answer(nodes: node + "," + other, edges: edge, calls: call));
        var fileNode = f.Nodes.Single(n => n.Kind == "file");
        var site = f.Nodes.Single(n => n.Kind == "callsite");
        Assert.Contains(f.Edges, e => e.From == fileNode.Id && e.To == "ts::x");
        Assert.Contains(f.Edges, e => e.From == fileNode.Id && e.To == site.Id);
        Assert.EndsWith("#6:9", site.Id); // the position tail stays intact
        Assert.StartsWith("callsite::", site.Id);
        Assert.Equal(f.Nodes.Count, f.Nodes.Select(n => n.Id).Distinct().Count());
    }

    [Fact]
    public void Two_callsite_paths_that_differ_only_in_a_control_char_do_not_collide()
    {
        string Call(string p) => $$$"""{"path":"{{{p}}}","span":{"l1":1,"c1":1,"l2":1,"c2":2},"method":"GET","rawPath":"/a","language":"typescript"}""";
        var f = Ok(MapperTests.Answer(calls: Call("a\\u0001b.ts") + "," + Call("a\\u0002b.ts")));
        Assert.Equal(2, f.Nodes.Select(n => n.Id).Distinct().Count());
        Assert.EndsWith("#1:1", f.Nodes[0].Id);
    }

    [Fact]
    public void Two_nodes_with_dirty_ids_that_clean_alike_are_both_kept_with_two_ids()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::a\\u0001b") + "," + Raw("ts::a\\u0002b")));
        Assert.Equal(2, f.Nodes.Select(n => n.Id).Distinct().Count());
        Assert.DoesNotContain(f.Diagnostics, d => d.Code == "frontend.element-dropped");
    }

    // ---- extra hostile cases: clean or drop the single element ----

    [Fact]
    public void A_huge_facet_value_is_cut_and_the_answer_stays_usable()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::x", facets: $$$"""{"k":"{{{new string('v', 100000)}}}"}""")));
        Assert.Equal(2048, f.Nodes[0].Facets["k"].Length);
    }

    [Fact]
    public void A_facet_key_with_control_characters_is_cleaned_and_a_long_key_is_cut()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::x", facets: $$$"""{"a\u0001b":"1","{{{new string('k', 5000)}}}":"2"}""")));
        var keys = f.Nodes[0].Facets.Keys.ToList();
        Assert.Contains("a�b", keys);
        Assert.All(keys, k => Assert.True(k.Length <= 128));
    }

    [Fact]
    public void Facet_keys_that_clean_alike_keep_the_first_and_report_one_dropped_facet()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::x", facets: """{"a\u0001b":"1","a\u0002b":"2"}""")));
        Assert.Equal("1", Assert.Single(f.Nodes[0].Facets).Value);
        Assert.Contains("facet", Dropped(f));
    }

    [Fact]
    public void An_empty_facet_key_is_dropped_with_a_diagnostic()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::x", facets: """{"":"1","ok":"2"}""")));
        Assert.Equal("ok", Assert.Single(f.Nodes[0].Facets).Key);
        Assert.NotEqual("", Dropped(f));
    }

    [Theory]
    [InlineData("-1"), InlineData("0"), InlineData("99999999999"), InlineData("1.5")]
    public void A_node_with_an_out_of_range_span_number_loses_only_the_span(string number)
    {
        var span = $$$"""{"path":"a.ts","l1":{{{number}}},"c1":1,"l2":1,"c2":1}""";
        var f = Ok(MapperTests.Answer(nodes: Raw("ts::x", span: span) + "," + Raw("ts::y")));
        Assert.Equal(2, f.Nodes.Count);
        Assert.Null(f.Nodes[0].Span);
        Assert.NotEqual("", Dropped(f));
    }

    [Fact]
    public void A_call_with_an_out_of_range_span_is_dropped_and_the_rest_stays()
    {
        var bad = """{"path":"a.ts","span":{"l1":-4,"c1":1,"l2":1,"c2":2},"method":"GET","rawPath":"/a","language":"typescript"}""";
        var good = """{"path":"b.ts","span":{"l1":1,"c1":1,"l2":1,"c2":2},"method":"GET","rawPath":"/a","language":"typescript"}""";
        var f = Ok(MapperTests.Answer(calls: bad + "," + good));
        Assert.Equal("callsite::b.ts#1:1", Assert.Single(f.Nodes).Id);
        Assert.NotEqual("", Dropped(f));
    }

    [Fact]
    public void A_diagnostic_with_an_out_of_range_line_keeps_the_diagnostic()
    {
        var f = Ok(MapperTests.Answer(diagnostics: """{"code":"frontend.x","message":"m","path":"a.ts","line":-3,"column":99999999999}"""));
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal(new SourceSpan("a.ts", 1, 1, 1, 1), d.Span);
    }

    [Fact]
    public void A_node_whose_id_is_empty_after_cleaning_is_dropped_but_not_the_answer()
    {
        var f = Ok(MapperTests.Answer(nodes: Raw("") + "," + Raw("ts::ok"),
            edges: """{"from":"","to":"ts::ok","kind":"calls","confidence":"exact","facets":{}}"""));
        Assert.Equal("ts::ok", Assert.Single(f.Nodes).Id);
        Assert.Empty(f.Edges);
        Assert.NotEqual("", Dropped(f));
    }

    [Fact]
    public void A_diagnostic_with_an_empty_code_is_dropped_with_a_diagnostic()
    {
        var f = Ok(MapperTests.Answer(diagnostics: """{"code":"","message":"m","path":null}"""));
        Assert.DoesNotContain(f.Diagnostics, d => d.Code == "");
        Assert.NotEqual("", Dropped(f));
    }

    [Fact]
    public void A_hundred_thousand_diagnostics_are_capped_per_code()
    {
        var many = string.Join(",", Enumerable.Range(0, 100_000).Select(i => $$$"""{"code":"frontend.x","message":"m{{{i}}}","path":null}"""));
        var f = Ok(MapperTests.Answer(diagnostics: many));
        Assert.True(f.Diagnostics.Count(d => d.Code == "frontend.x") <= 200);
        Assert.True(f.Diagnostics.Count < 500);
    }

    [Fact]
    public void Many_dropped_elements_give_a_capped_number_of_element_dropped_diagnostics()
    {
        var nodes = string.Join(",", Enumerable.Range(0, 1000).Select(i => Raw("ts::" + i, facets: """{"":"1"}""")));
        var f = Ok(MapperTests.Answer(nodes: nodes));
        var n = f.Diagnostics.Count(d => d.Code == "frontend.element-dropped");
        Assert.InRange(n, 1, 200);
    }

    [Fact]
    public void A_raw_duplicate_id_still_refuses_the_answer()
    {
        Assert.Null(FrontendMapper.Map(MapperTests.Answer(nodes: Raw("ts::x\\u0001") + "," + Raw("ts::x\\u0001"))).Fragment);
    }

    [Fact]
    public void A_long_callsite_name_and_http_path_are_cut()
    {
        var call = $$$"""{"path":"a.ts","span":{"l1":1,"c1":1,"l2":1,"c2":2},"method":"GET","rawPath":"/{{{new string('z', 9000)}}}","language":"typescript"}""";
        var f = Ok(MapperTests.Answer(calls: call));
        Assert.True(f.Nodes[0].Name.Length <= 512);
        Assert.True(f.Nodes[0].Facets["http.path"].Length <= 2048);
    }
}
