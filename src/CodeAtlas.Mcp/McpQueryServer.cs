using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeAtlas.Core;

namespace CodeAtlas.Mcp;

/// <summary>Read-only MCP server <c>codeatlas-query</c>: newline-delimited JSON-RPC 2.0 over a stream pair.</summary>
public static class McpQueryServer
{
    private const int MaxItems = 50;
    internal const int MaxLineBytes = 1024 * 1024;
    private const int ParseErrorCode = -32700, InvalidRequestCode = -32600, MethodNotFoundCode = -32601, InvalidParamsCode = -32602, InternalErrorCode = -32603;
    private static readonly UTF8Encoding Utf8 = new(false);

    private sealed record Loaded(IGraphQuery Query, SnapshotManifest Manifest);

    /// <summary>Reads the snapshot once, then serves requests until the input ends or <paramref name="ct"/> is cancelled.</summary>
    public static async Task RunAsync(Stream input, Stream output, string snapshotDirectory, CancellationToken ct)
    {
        Loaded? loaded = null;
        string? loadError = null;
        try
        {
            var (graph, manifest) = SnapshotReader.Read(snapshotDirectory);
            loaded = new Loaded(new InMemoryGraphQuery(graph), manifest);
        }
        catch (Exception e)
        {
            loadError = McpTexts.SnapshotUnavailable(e.Message);
        }

        try
        {
            await foreach (var line in ReadLinesAsync(input, ct))
            {
                var response = line is null ? Error(null, InvalidRequestCode, McpTexts.LineTooLong(MaxLineBytes)) : Handle(line, loaded, loadError);
                if (response is null) continue;
                await output.WriteAsync(Utf8.GetBytes(response.ToJsonString() + "\n"), ct);
                await output.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>
    /// Reads newline-terminated messages from raw bytes. A line over <see cref="MaxLineBytes"/> yields null once and is skipped to its newline.
    /// Blank lines are skipped. The read is abandoned when <paramref name="ct"/> is cancelled, even if the stream ignores the token.
    /// </summary>
    private static async IAsyncEnumerable<string?> ReadLinesAsync(Stream input, [EnumeratorCancellation] CancellationToken ct)
    {
        var buffer = new byte[8192];
        var line = new MemoryStream();
        var overflow = false;
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(), ct).AsTask().WaitAsync(ct);
            if (read == 0) break;
            var start = 0;
            while (start < read)
            {
                var nl = Array.IndexOf(buffer, (byte)'\n', start, read - start);
                var end = nl < 0 ? read : nl;
                if (!overflow)
                {
                    if (line.Length + (end - start) > MaxLineBytes) { overflow = true; line.SetLength(0); }
                    else line.Write(buffer, start, end - start);
                }
                if (nl < 0) break;
                if (overflow) yield return null;
                else if (Utf8.GetString(line.GetBuffer(), 0, (int)line.Length) is { } text && !string.IsNullOrWhiteSpace(text)) yield return text;
                line.SetLength(0);
                overflow = false;
                start = nl + 1;
            }
        }
        if (overflow) yield return null;
        else if (line.Length > 0 && Utf8.GetString(line.GetBuffer(), 0, (int)line.Length) is { } last && !string.IsNullOrWhiteSpace(last)) yield return last;
    }

    private static JsonObject? Handle(string line, Loaded? loaded, string? loadError)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(line); }
        catch (JsonException) { return Error(null, ParseErrorCode, McpTexts.ParseError); }

        if (root is not JsonObject req || req["method"] is not JsonValue mv || !mv.TryGetValue<string>(out var method))
            return Error(null, InvalidRequestCode, McpTexts.InvalidRequest);

        var hasId = req.ContainsKey("id");
        var id = hasId ? req["id"]?.DeepClone() : null;
        try
        {
            var result = Dispatch(method, req["params"] as JsonObject, loaded, loadError);
            return hasId ? Reply(id, result) : null;
        }
        catch (RpcException e)
        {
            return hasId ? Error(id, e.Code, e.Message) : null;
        }
        catch (Exception e)
        {
            return hasId ? Error(id, InternalErrorCode, McpTexts.InternalError(e.Message)) : null;
        }
    }

    private sealed class RpcException(int code, string message) : Exception(message) { public int Code { get; } = code; }

    private static JsonNode Dispatch(string method, JsonObject? p, Loaded? loaded, string? loadError)
    {
        switch (method)
        {
            case "initialize":
                var asked = p?["protocolVersion"]?.GetValue<string>();
                return new JsonObject
                {
                    ["protocolVersion"] = asked is not null && McpTexts.SupportedProtocolVersions.Contains(asked) ? asked : McpTexts.LatestProtocolVersion,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
                    ["serverInfo"] = new JsonObject { ["name"] = McpTexts.ServerName, ["version"] = McpTexts.ServerVersion },
                    ["instructions"] = McpTexts.ServerInstructions,
                };
            case "ping":
                return new JsonObject();
            case "tools/list":
                return new JsonObject { ["tools"] = ToolDefinitions() };
            case "tools/call":
                var name = p?["name"] is JsonValue nv && nv.TryGetValue<string>(out var n) ? n : throw new RpcException(InvalidParamsCode, McpTexts.InvalidParams);
                if (!ToolNames.Contains(name)) throw new RpcException(InvalidParamsCode, McpTexts.UnknownTool(name));
                if (loaded is null) return ToolError(McpTexts.SnapshotUnavailable(loadError ?? ""), null);
                return CallTool(name, p["arguments"] as JsonObject ?? new JsonObject(), loaded);
            default:
                if (method.StartsWith("notifications/", StringComparison.Ordinal)) return new JsonObject();
                throw new RpcException(MethodNotFoundCode, McpTexts.MethodNotFound(method));
        }
    }

    private static readonly string[] ToolNames = ["list_snapshots", "search_symbols", "get_symbol", "get_callers", "get_callees"];

    private static JsonArray ToolDefinitions() =>
    [
        Tool("list_snapshots", McpTexts.ListSnapshotsDescription, new JsonObject()),
        Tool("search_symbols", McpTexts.SearchSymbolsDescription, new JsonObject
        {
            ["text"] = Prop("string", McpTexts.TextArg), ["kind"] = Prop("string", McpTexts.KindArg), ["limit"] = Prop("integer", McpTexts.LimitArg),
        }, "text"),
        Tool("get_symbol", McpTexts.GetSymbolDescription, new JsonObject { ["id"] = Prop("string", McpTexts.IdArg) }, "id"),
        Tool("get_callers", McpTexts.GetCallersDescription, new JsonObject { ["symbol"] = Prop("string", McpTexts.SymbolArg) }, "symbol"),
        Tool("get_callees", McpTexts.GetCalleesDescription, new JsonObject { ["symbol"] = Prop("string", McpTexts.SymbolArg) }, "symbol"),
    ];

    private static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    private static JsonObject Tool(string name, string description, JsonObject props, params string[] required) => new()
    {
        ["name"] = name,
        ["description"] = description,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object", ["properties"] = props, ["required"] = new JsonArray(required.Select(r => (JsonNode)JsonValue.Create(r)!).ToArray()),
        },
        ["outputSchema"] = new JsonObject { ["type"] = "object" },
        ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["destructiveHint"] = false, ["idempotentHint"] = true, ["openWorldHint"] = false },
    };

    private static JsonObject CallTool(string name, JsonObject args, Loaded loaded)
    {
        var q = loaded.Query;
        switch (name)
        {
            case "list_snapshots":
                var m = loaded.Manifest;
                return ToolOk(new JsonObject
                {
                    ["snapshots"] = new JsonArray(new JsonObject
                    {
                        ["snapshotId"] = m.Id.Value, ["schema"] = m.Schema, ["commit"] = m.CommitSha, ["configHash"] = m.ConfigHash,
                        ["analyzerVersions"] = new JsonObject(m.AnalyzerVersions.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))),
                        ["nodeCount"] = m.NodeCount, ["edgeCount"] = m.EdgeCount,
                    }),
                });
            case "search_symbols":
                if (Str(args, "text") is not { } text) return ToolError(McpTexts.MissingArgument("text"), null);
                var limit = args["limit"] is JsonValue lv && lv.TryGetValue<int>(out var l) ? Math.Clamp(l, 1, MaxItems) : MaxItems;
                var found = q.Search(text, Str(args, "kind"), limit + 1);
                return ToolOk(Page(found.Take(limit).Select(NodeJson), found.Count > limit ? null : found.Count));
            case "get_symbol":
                if (Str(args, "id") is not { } id) return ToolError(McpTexts.MissingArgument("id"), null);
                if (q.GetNode(id) is not { } node) return ToolError(McpTexts.SymbolNotFound(id), null);
                return ToolOk(new JsonObject
                {
                    ["symbol"] = NodeJson(node),
                    ["extractor"] = node.Extractor,
                    ["facets"] = new JsonObject(node.Facets.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))),
                    ["callerCount"] = q.Callers(id).Count,
                    ["calleeCount"] = q.Callees(id).Count,
                });
            default:
                if (Str(args, "symbol") is not { } symbol) return ToolError(McpTexts.MissingArgument("symbol"), null);
                var matches = SymbolResolver.Resolve(q, symbol);
                if (matches.Count == 0) return ToolError(McpTexts.SymbolNotFound(symbol), null);
                if (matches.Count > 1)
                    return ToolError(McpTexts.AmbiguousSymbol(symbol, matches.Count), new JsonObject { ["candidates"] = new JsonArray(matches.Take(MaxItems).Select(NodeJson).ToArray()) });
                var target = matches[0];
                var callers = name == "get_callers";
                var edges = callers ? q.Callers(target.Id) : q.Callees(target.Id);
                var result = Page(edges.Take(MaxItems).Select(e => EdgeJson(e, q.GetNode(callers ? e.From : e.To), callers ? e.From : e.To)), edges.Count);
                result["target"] = NodeJson(target);
                return ToolOk(result);
        }
    }

    private static string? Str(JsonObject args, string key) =>
        args[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    /// <summary>Bounded list. <paramref name="total"/> is null when the search itself was cut at the limit.</summary>
    private static JsonObject Page(IEnumerable<JsonNode> items, int? total)
    {
        var list = items.ToList();
        return new JsonObject
        {
            ["count"] = list.Count,
            ["truncated"] = total is null || total > list.Count,
            ["items"] = new JsonArray(list.ToArray()),
        };
    }

    private static JsonNode NodeJson(Node n) => new JsonObject { ["id"] = n.Id, ["kind"] = n.Kind, ["name"] = n.Name, ["span"] = SpanJson(n.Span) };

    private static JsonNode EdgeJson(Edge e, Node? other, string otherId) => new JsonObject
    {
        ["symbol"] = other is null ? new JsonObject { ["id"] = otherId } : NodeJson(other),
        ["kind"] = e.Kind,
        ["confidence"] = e.Confidence.ToString(),
        ["span"] = SpanJson(e.Span),
        ["extractor"] = e.Extractor,
    };

    private static JsonNode? SpanJson(SourceSpan? s) => s is null ? null : new JsonObject
    {
        ["file"] = s.FilePath, ["startLine"] = s.StartLine, ["startColumn"] = s.StartColumn, ["endLine"] = s.EndLine, ["endColumn"] = s.EndColumn,
    };

    private static JsonObject ToolOk(JsonObject payload) => ToolResult(payload, false);

    private static JsonObject ToolError(string message, JsonObject? extra)
    {
        var payload = new JsonObject { ["error"] = message };
        if (extra is not null) foreach (var kv in extra.ToList()) { extra.Remove(kv.Key); payload[kv.Key] = kv.Value; }
        return ToolResult(payload, true);
    }

    private static JsonObject ToolResult(JsonObject payload, bool isError) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = payload.ToJsonString() }),
        ["structuredContent"] = payload,
        ["isError"] = isError,
    };

    private static JsonObject Reply(JsonNode? id, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    private static JsonObject Error(JsonNode? id, int code, string message) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
}
