using System.Text.Json;

namespace CodeAtlas.Mcp.Tests;

public class McpQueryServerTests
{
    private const string Init = """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""";

    private static JsonElement ToolJson(JsonElement response)
    {
        var result = response.GetProperty("result");
        return JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!).RootElement;
    }

    [Fact]
    public async Task Initialize_answers_name_version_and_tools_capability()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), Init))[0];
        var res = r.GetProperty("result");
        Assert.Equal("2025-06-18", res.GetProperty("protocolVersion").GetString());
        Assert.Equal("codeatlas-query", res.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(res.GetProperty("capabilities").TryGetProperty("tools", out _));
    }

    [Fact]
    public async Task Initialize_with_unsupported_version_answers_latest_supported()
    {
        var line = Init.Replace("2025-06-18", "1999-01-01");
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), line))[0];
        Assert.Equal(McpTexts.LatestProtocolVersion, r.GetProperty("result").GetProperty("protocolVersion").GetString());
    }

    [Fact]
    public async Task Initialized_notification_gets_no_response_and_ping_works()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), Init,
            """{"jsonrpc":"2.0","method":"notifications/initialized"}""", """{"jsonrpc":"2.0","id":2,"method":"ping"}""");
        Assert.Equal(2, rs.Count);
        Assert.Equal(2, rs[1].GetProperty("id").GetInt32());
        Assert.Equal(JsonValueKind.Object, rs[1].GetProperty("result").ValueKind);
    }

    [Fact]
    public async Task Tools_list_names_the_thirteen_tools()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), """{"jsonrpc":"2.0","id":2,"method":"tools/list"}"""))[0];
        var names = r.GetProperty("result").GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).ToList();
        Assert.Equal(["list_snapshots", "search_symbols", "get_symbol", "get_callers", "get_callees",
            "impact_analysis", "change_impact", "get_dependencies", "list_diagnostics", "diff_snapshots",
            "list_entry_points", "trace_flow", "find_path"], names);
        Assert.All(r.GetProperty("result").GetProperty("tools").EnumerateArray(), t =>
        {
            Assert.False(string.IsNullOrWhiteSpace(t.GetProperty("description").GetString()));
            Assert.Equal("object", t.GetProperty("inputSchema").GetProperty("type").GetString());
        });
    }

    [Fact]
    public async Task List_snapshots_returns_manifest_summary()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "list_snapshots", "{}")))[0];
        var j = ToolJson(r);
        var s = j.GetProperty("snapshots")[0];
        Assert.Equal(64, s.GetProperty("snapshotId").GetString()!.Length);
        Assert.Equal("ucg/1", s.GetProperty("schema").GetString());
        Assert.Equal(7, s.GetProperty("nodeCount").GetInt32());
        Assert.Equal(4, s.GetProperty("edgeCount").GetInt32());
    }

    [Fact]
    public async Task Search_symbols_returns_ids_kind_name_and_span_with_structured_content()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "search_symbols", """{"text":"twice"}""")))[0];
        var j = ToolJson(r);
        var item = j.GetProperty("items")[0];
        Assert.Equal(1, j.GetProperty("count").GetInt32());
        Assert.Equal(TestGraphs.Twice, item.GetProperty("id").GetString());
        Assert.Equal("callable", item.GetProperty("kind").GetString());
        Assert.Equal("Twice", item.GetProperty("name").GetString());
        Assert.Equal(20, item.GetProperty("span").GetProperty("startLine").GetInt32());
        Assert.Equal(TestGraphs.Twice, r.GetProperty("result").GetProperty("structuredContent").GetProperty("items")[0].GetProperty("id").GetString());
    }

    [Fact]
    public async Task Search_symbols_filters_by_kind()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "search_symbols", """{"text":"Calculator","kind":"type"}""")))[0];
        Assert.Equal(1, ToolJson(r).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Search_output_is_capped_at_200_and_flags_truncation()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Many(250)), TestGraphs.Call(2, "search_symbols", """{"text":"Item","limit":500}""")))[0];
        var j = ToolJson(r);
        Assert.Equal(200, j.GetProperty("items").GetArrayLength());
        Assert.True(j.GetProperty("truncated").GetBoolean());
    }

    [Fact]
    public async Task Get_symbol_by_id_and_unknown_id()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()),
            TestGraphs.Call(2, "get_symbol", $$"""{"id":"{{TestGraphs.AddInt}}"}"""), TestGraphs.Call(3, "get_symbol", """{"id":"cs:X:Y"}"""));
        Assert.Equal("Add", ToolJson(rs[0]).GetProperty("symbol").GetProperty("name").GetString());
        Assert.True(rs[1].GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task Get_callers_by_id_lists_edges_with_confidence()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "get_callers", $$"""{"symbol":"{{TestGraphs.AddInt}}"}""")))[0];
        var items = ToolJson(r).GetProperty("items").EnumerateArray().ToList();
        Assert.Equal([TestGraphs.Run, TestGraphs.Twice], items.Select(i => i.GetProperty("symbol").GetProperty("id").GetString()));
        Assert.Equal(["Heuristic", "Exact"], items.Select(i => i.GetProperty("confidence").GetString()));
        Assert.Equal(7, items[0].GetProperty("span").GetProperty("startLine").GetInt32());
    }

    [Fact]
    public async Task Get_callers_by_dotted_name()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "get_callers", """{"symbol":"Lib.Calculator.Twice"}""")))[0];
        var items = ToolJson(r).GetProperty("items");
        Assert.Equal(1, items.GetArrayLength());
        Assert.Equal(TestGraphs.Run, items[0].GetProperty("symbol").GetProperty("id").GetString());
    }

    [Fact]
    public async Task Get_callees_includes_external_node()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "get_callees", $$"""{"symbol":"{{TestGraphs.AddInt}}"}""")))[0];
        var items = ToolJson(r).GetProperty("items");
        Assert.Equal(TestGraphs.Sqrt, items[0].GetProperty("symbol").GetProperty("id").GetString());
        Assert.Equal("external", items[0].GetProperty("symbol").GetProperty("kind").GetString());
    }

    [Fact]
    public async Task Ambiguous_name_returns_isError_with_candidates()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "get_callers", """{"symbol":"Lib.Calculator.Add"}""")))[0];
        Assert.True(r.GetProperty("result").GetProperty("isError").GetBoolean());
        var j = ToolJson(r);
        Assert.Equal([TestGraphs.AddDouble, TestGraphs.AddInt], j.GetProperty("candidates").EnumerateArray().Select(c => c.GetProperty("id").GetString()));
    }

    [Fact]
    public async Task Missing_symbol_returns_isError()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "get_callers", """{"symbol":"No.Such"}""")))[0];
        Assert.True(r.GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task Missing_argument_returns_isError()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "search_symbols", "{}")))[0];
        Assert.True(r.GetProperty("result").GetProperty("isError").GetBoolean());
    }

    [Fact]
    public async Task Unknown_tool_returns_jsonrpc_error()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), TestGraphs.Call(2, "drop_database", "{}")))[0];
        Assert.Equal(-32602, r.GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(2, r.GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Unknown_method_returns_method_not_found()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), """{"jsonrpc":"2.0","id":9,"method":"resources/list"}"""))[0];
        Assert.Equal(-32601, r.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Malformed_json_returns_parse_error_and_server_keeps_running()
    {
        var rs = await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), "{not json", """{"jsonrpc":"2.0","id":3,"method":"ping"}""");
        Assert.Equal(-32700, rs[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, rs[0].GetProperty("id").ValueKind);
        Assert.Equal(3, rs[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Non_object_request_returns_invalid_request()
    {
        var r = (await TestGraphs.Drive(TestGraphs.Write(TestGraphs.Small()), "[1,2]"))[0];
        Assert.Equal(-32600, r.GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public async Task Unknown_snapshot_directory_does_not_crash_and_tools_report_error()
    {
        var rs = await TestGraphs.Drive(Path.Combine(Path.GetTempPath(), "no-such-" + Guid.NewGuid().ToString("N")),
            Init, TestGraphs.Call(2, "search_symbols", """{"text":"x"}"""), """{"jsonrpc":"2.0","id":3,"method":"ping"}""");
        Assert.Equal(3, rs.Count);
        Assert.True(rs[1].GetProperty("result").GetProperty("isError").GetBoolean());
        Assert.Equal(3, rs[2].GetProperty("id").GetInt32());
    }
}
