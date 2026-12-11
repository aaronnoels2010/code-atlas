using System.Text;
using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class RepoConfigAnalyzersTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("atlas-repocfg-an-").FullName;

    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private RepoConfig Load(string json)
    {
        File.WriteAllText(Path.Combine(_root, RepoConfig.FileName), json);
        return RepoConfig.Load(_root)!;
    }

    private RepoConfigException Fails(string json)
    {
        File.WriteAllText(Path.Combine(_root, RepoConfig.FileName), json);
        var e = Assert.Throws<RepoConfigException>(() => RepoConfig.Load(_root));
        Assert.DoesNotContain(_root, e.Message);
        Assert.DoesNotContain(Path.GetTempPath(), e.Message);
        return e;
    }

    [Fact]
    public void Valid_section_is_read_with_canonical_key_sorted_values()
    {
        var c = Load("""{"analyzers":{"zed":{"b":1,"a":{"y":true,"x":[3,1]}},"cobol":{"dialect":"ibm-enterprise"}}}""");
        Assert.Equal(["cobol", "zed"], c.Analyzers.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("""{"dialect":"ibm-enterprise"}""", c.Analyzers["cobol"]);
        Assert.Equal("""{"a":{"x":[3,1],"y":true},"b":1}""", c.Analyzers["zed"]);
        Assert.False(c.IsEmpty);
        Assert.Equal("""{"analyzers":{"cobol":{"dialect":"ibm-enterprise"},"zed":{"a":{"x":[3,1],"y":true},"b":1}}}""", c.Canonical());
    }

    [Theory]
    [InlineData("""{"analyzers":{}}""")]
    [InlineData("""{"ignore":[],"languages":{},"analyzers":{}}""")]
    public void Empty_analyzers_section_is_an_empty_config_with_an_empty_canonical_form(string json)
    {
        var c = Load(json);
        Assert.True(c.IsEmpty);
        Assert.Equal("", c.Canonical());
    }

    [Fact]
    public void Canonical_without_analyzers_is_unchanged()
    {
        Assert.Equal("""{"ignore":["a"],"languages":{".svelte":"svelte"}}""", Load("""{"analyzers":{},"ignore":["a"],"languages":{".svelte":"svelte"}}""").Canonical());
    }

    [Fact]
    public void Canonical_puts_analyzers_after_languages()
    {
        Assert.Equal("""{"ignore":["a"],"languages":{".svelte":"svelte"},"analyzers":{"x":{}}}""",
            Load("""{"analyzers":{"x":{}},"languages":{".svelte":"svelte"},"ignore":["a"]}""").Canonical());
    }

    [Fact]
    public void Key_order_and_whitespace_do_not_change_canonical()
    {
        var a = Load("""{"analyzers":{"cobol":{"b":[1,2],"a":"x"},"abc":{}}}""").Canonical();
        var b = Load("{\n \"analyzers\" : { \"abc\":{ },\n \"cobol\": {\"a\" : \"x\",\n \"b\":[ 1 , 2 ] } } }\n").Canonical();
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData("""{"analyzers":[]}""")]
    [InlineData("""{"analyzers":"cobol"}""")]
    [InlineData("""{"analyzers":null}""")]
    [InlineData("""{"analyzers":1}""")]
    [InlineData("""{"analyzers":{"cobol":[]}}""")]
    [InlineData("""{"analyzers":{"cobol":"x"}}""")]
    [InlineData("""{"analyzers":{"cobol":null}}""")]
    [InlineData("""{"analyzers":{"cobol":1}}""")]
    [InlineData("""{"analyzers":{"cobol":true}}""")]
    [InlineData("""{"analyzers":{"Cobol":{}}}""")]
    [InlineData("""{"analyzers":{"1cobol":{}}}""")]
    [InlineData("""{"analyzers":{"co_bol":{}}}""")]
    [InlineData("""{"analyzers":{"":{}}}""")]
    [InlineData("""{"analyzers":{"cobol ":{}}}""")]
    [InlineData("""{"analyzers":{"cobol\n":{}}}""")]
    [InlineData("""{"analyzers":{"cöbol":{}}}""")]
    public void CFG007_for_a_wrong_shape_or_a_bad_id(string json) => Assert.Equal("CFG007", Fails(json).Code);

    [Fact]
    public void CFG007_for_an_id_of_33_characters_and_ok_for_32()
    {
        var ok = "a" + new string('b', 31);
        Assert.Equal(32, ok.Length);
        Assert.Contains(ok, Load("{\"analyzers\":{\"" + ok + "\":{}}}").Analyzers.Keys);
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"" + ok + "b\":{}}}").Code);
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"" + new string('a', 40) + "\":{}}}").Code);
    }

    [Fact]
    public void CFG007_for_17_ids_and_ok_for_16()
    {
        string Section(int n) => "{\"analyzers\":{" + string.Join(",", Enumerable.Range(0, n).Select(i => $"\"a{i}\":{{}}")) + "}}";
        Assert.Equal(16, Load(Section(16)).Analyzers.Count);
        Assert.Equal("CFG007", Fails(Section(17)).Code);
    }

    [Fact]
    public void CFG007_for_a_value_over_16_KiB_and_ok_at_exactly_16_KiB()
    {
        // {"k":"<n x>"} is 8 bytes of frame plus n.
        string Value(int bytes) => "{\"k\":\"" + new string('x', bytes - 8) + "\"}";
        Assert.Equal(16 * 1024, Encoding.UTF8.GetByteCount(Value(16 * 1024)));
        Assert.Equal(16 * 1024, Encoding.UTF8.GetByteCount(Load("{\"analyzers\":{\"a\":" + Value(16 * 1024) + "}}").Analyzers["a"]));
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"a\":" + Value(17 * 1024) + "}}").Code);
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"a\":" + Value(16 * 1024 + 1) + "}}").Code);
    }

    [Fact]
    public void The_cap_is_per_value_so_two_values_of_15_KiB_are_fine()
    {
        string Value() => "{\"k\":\"" + new string('x', 15 * 1024) + "\"}";
        Assert.Equal(2, Load("{\"analyzers\":{\"a\":" + Value() + ",\"b\":" + Value() + "}}").Analyzers.Count);
    }

    [Fact]
    public void Depth_of_a_value_is_at_most_8()
    {
        string Nest(int levels) => string.Concat(Enumerable.Repeat("{\"a\":", levels)) + "1" + new string('}', levels);
        // Value itself is level 1: eight nested objects are fine, nine are not.
        Assert.Single(Load("{\"analyzers\":{\"x\":" + Nest(8) + "}}").Analyzers);
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"x\":" + Nest(9) + "}}").Code);
        Assert.Equal("CFG007", Fails("{\"analyzers\":{\"x\":{\"a\":" + string.Concat(Enumerable.Repeat("[", 8)) + "1" + new string(']', 8) + "}}}").Code);
    }

    [Fact]
    public void A_very_deep_value_is_a_config_error_not_an_exception()
    {
        var deep = "{\"analyzers\":{\"x\":" + string.Concat(Enumerable.Repeat("[", 5000)) + string.Concat(Enumerable.Repeat("]", 5000)) + "}}";
        Assert.Equal("CFG003", Fails(deep).Code);
    }

    [Fact]
    public void Depth_rule_of_the_other_sections_stays_at_8()
    {
        Assert.Equal("CFG003", Fails("""{"x":[[[[[[[[[[1]]]]]]]]]]}""").Code);
        Assert.Equal("CFG003", Fails("""{"ignore":[[[[[[[[[[1]]]]]]]]]],"analyzers":{}}""").Code);
    }

    [Theory]
    [InlineData("""{"analyzers":{"a":{"k":"x\u0000y"}}}""")]
    [InlineData("""{"analyzers":{"a":{"k\u0000":1}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":"x\u001fy"}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":"x\u007fy"}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":["ok","\u0000"]}}}""")]
    public void CFG007_for_a_control_character_in_a_value_or_a_key(string json) => Assert.Equal("CFG007", Fails(json).Code);

    [Theory]
    [InlineData("""{"analyzers":{"a":{"k":"\ud800"}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":"\udc00x"}}}""")]
    [InlineData("""{"analyzers":{"a":{"\ud800":1}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":["\ud800"]}}}""")]
    [InlineData("""{"analyzers":{"\ud800":{}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":"x"},"a":{}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":1,"k":2}}}""")]
    [InlineData("""{"analyzers":{"a":{"k":1},}}""")]
    public void CFG003_for_a_lone_surrogate_or_a_duplicate_key_anywhere_in_analyzers(string json) => Assert.Equal("CFG003", Fails(json).Code);

    [Fact]
    public void A_valid_surrogate_pair_in_a_value_is_kept()
    {
        var c = Load("{\"analyzers\":{\"a\":{\"k\":\"\\ud83d\\ude00\"}}}");
        using var doc = System.Text.Json.JsonDocument.Parse(c.Analyzers["a"]);
        Assert.Equal("😀", doc.RootElement.GetProperty("k").GetString());
    }

    [Fact]
    public void Unknown_top_level_keys_still_give_CFG004_and_analyzers_is_allowed_in_the_message()
    {
        var e = Fails("""{"analyzer":{}}""");
        Assert.Equal("CFG004", e.Code);
        Assert.Contains("analyzers", e.Message);
    }

    [Fact]
    public void A_string_that_is_huge_but_under_the_file_cap_gives_CFG007()
    {
        var json = "{\"analyzers\":{\"a\":{\"k\":\"" + new string('x', 60 * 1024) + "\"}}}";
        Assert.True(Encoding.UTF8.GetByteCount(json) < 64 * 1024);
        Assert.Equal("CFG007", Fails(json).Code);
    }

    [Fact]
    public void A_file_over_64_KiB_with_analyzers_is_still_CFG002()
    {
        Assert.Equal("CFG002", Fails("{\"analyzers\":{}}" + new string(' ', 64 * 1024)).Code);
    }

    [Fact]
    public void Numbers_are_kept_as_written_text_so_big_and_odd_numbers_do_not_throw()
    {
        var c = Load("""{"analyzers":{"a":{"n":123456789012345678901234567890,"f":1.50,"e":1E400,"z":-0}}}""");
        Assert.Contains("123456789012345678901234567890", c.Analyzers["a"]);
    }

    [Fact]
    public void Messages_name_the_section_and_hold_no_user_text()
    {
        var e = Fails("""{"analyzers":{"EVIL\u0001":{}}}""");
        Assert.Equal("CFG007", e.Code);
        Assert.DoesNotContain("EVIL", e.Message);
        Assert.DoesNotContain("\u0001", e.Message, StringComparison.Ordinal);
        Assert.Contains("analyzers", e.Message);
    }

    [Fact]
    public void Cobol_extensions_are_built_in_so_a_language_entry_for_them_is_CFG006()
    {
        foreach (var ext in new[] { ".cbl", ".cob", ".cobol", ".cpy", ".copy", ".pco" })
            Assert.Equal("CFG006", Fails("{\"languages\":{\"" + ext + "\":\"mylang\"}}").Code);
        Assert.Equal("CFG006", Fails("""{"languages":{".foo":"cobol"}}""").Code);
    }

    [Theory]
    [InlineData("a/PAY.CBL")]
    [InlineData("a/pay.cob")]
    [InlineData("a/pay.cobol")]
    [InlineData("a/PAYREC.cpy")]
    [InlineData("a/payrec.COPY")]
    [InlineData("a/pay.pco")]
    public void Languages_ForPath_gives_cobol_for_the_cobol_extensions(string path) => Assert.Equal("cobol", Languages.ForPath(path));

    [Fact]
    public void A_config_cannot_map_a_cobol_extension_to_another_language_but_other_extensions_still_work()
    {
        var extra = new Dictionary<string, string> { [".cbl"] = "other", [".svelte"] = "svelte" };
        Assert.Equal("cobol", Languages.ForPath("x.cbl", extra));
        Assert.Equal("svelte", Languages.ForPath("x.svelte", extra));
        Assert.Equal("unknown", Languages.ForPath("x.cbx", extra));
    }
}
