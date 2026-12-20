using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeAtlas.Core;
using CodeAtlas.Insights;

namespace CodeAtlas.Mcp;

/// <summary>Read-only MCP server <c>codeatlas-query</c>: newline-delimited JSON-RPC 2.0 over a stream pair.</summary>
public static class McpQueryServer
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;
    private const int MaxOffset = 100000;
    internal const int MaxLineBytes = 1024 * 1024;
    private const int ParseErrorCode = -32700, InvalidRequestCode = -32600, MethodNotFoundCode = -32601, InvalidParamsCode = -32602, InternalErrorCode = -32603;
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Serves requests until the input ends or <paramref name="ct"/> is cancelled. The directory is one snapshot, or a root of snapshots.</summary>
    public static async Task RunAsync(Stream input, Stream output, string snapshotDirectory, CancellationToken ct)
    {
        var catalog = new SnapshotCatalog(snapshotDirectory);

        try
        {
            await foreach (var line in ReadLinesAsync(input, ct))
            {
                var response = line is null ? Error(null, InvalidRequestCode, McpTexts.LineTooLong(MaxLineBytes)) : Handle(line, catalog);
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

    private static JsonObject? Handle(string line, SnapshotCatalog catalog)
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
            var result = Dispatch(method, req["params"] as JsonObject, catalog);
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

    private static JsonNode Dispatch(string method, JsonObject? p, SnapshotCatalog catalog)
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
                var args = p["arguments"] as JsonObject ?? new JsonObject();
                if (name == "list_snapshots") return ListSnapshots(catalog);
                if (args.ContainsKey("snapshot") && Str(args, "snapshot") is null) return ToolError(McpTexts.MissingArgument("snapshot"), null);
                var (snapshot, snapshotError) = catalog.Get(Str(args, "snapshot"));
                if (snapshot is null) return ToolError(snapshotError!, null);
                return CallTool(name, args, snapshot, catalog);
            default:
                if (method.StartsWith("notifications/", StringComparison.Ordinal)) return new JsonObject();
                throw new RpcException(MethodNotFoundCode, McpTexts.MethodNotFound(method));
        }
    }

    private static readonly string[] ToolNames = ["list_snapshots", "search_symbols", "get_symbol", "get_callers", "get_callees",
        "impact_analysis", "change_impact", "get_dependencies", "list_diagnostics", "diff_snapshots",
        "list_entry_points", "trace_flow", "find_path"];

    private static JsonArray ToolDefinitions() =>
    [
        Tool("list_snapshots", McpTexts.ListSnapshotsDescription, new JsonObject()),
        Tool("search_symbols", McpTexts.SearchSymbolsDescription, new JsonObject
        {
            ["text"] = Prop("string", McpTexts.TextArg), ["kind"] = Prop("string", McpTexts.KindArg),
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "text"),
        Tool("get_symbol", McpTexts.GetSymbolDescription, new JsonObject { ["id"] = Prop("string", McpTexts.IdArg) }, "id"),
        Tool("get_callers", McpTexts.GetCallersDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "symbol"),
        Tool("get_callees", McpTexts.GetCalleesDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "symbol"),
        Tool("impact_analysis", McpTexts.ImpactAnalysisDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["direction"] = Prop("string", McpTexts.DirectionArg),
            ["maxDepth"] = Prop("integer", McpTexts.MaxDepthArg), ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "symbol"),
        Tool("change_impact", McpTexts.ChangeImpactDescription, new JsonObject
        {
            ["baseSnapshot"] = Prop("string", McpTexts.BaseSnapshotArg),
            ["maxDepth"] = Prop("integer", McpTexts.ChangeImpactMaxDepthArg),
            ["maxNodes"] = Prop("integer", McpTexts.MaxNodesArg),
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "baseSnapshot"),
        Tool("get_dependencies", McpTexts.GetDependenciesDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["kind"] = Prop("string", McpTexts.KindArgEdge),
            ["direction"] = Prop("string", McpTexts.DependenciesDirectionArg), ["maxDepth"] = Prop("integer", McpTexts.MaxDepthArg),
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "symbol"),
        Tool("list_diagnostics", McpTexts.ListDiagnosticsDescription, new JsonObject
        {
            ["code"] = Prop("string", McpTexts.CodeArg), ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }),
        Tool("diff_snapshots", McpTexts.DiffSnapshotsDescription, new JsonObject
        {
            ["otherSnapshot"] = Prop("string", McpTexts.OtherSnapshotArg), ["ignoreMoves"] = Prop("boolean", McpTexts.IgnoreMovesArg),
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "otherSnapshot"),
        Tool("list_entry_points", McpTexts.ListEntryPointsDescription, new JsonObject
        {
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }),
        Tool("trace_flow", McpTexts.TraceFlowDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["maxDepth"] = Prop("integer", McpTexts.MaxDepthArg),
            ["maxSteps"] = Prop("integer", McpTexts.MaxStepsArg),
            ["limit"] = Prop("integer", McpTexts.LimitArg), ["offset"] = Prop("integer", McpTexts.OffsetArg),
        }, "symbol"),
        Tool("find_path", McpTexts.FindPathDescription, new JsonObject
        {
            ["symbol"] = Prop("string", McpTexts.SymbolArg), ["target"] = Prop("string", McpTexts.TargetArg),
            ["maxDepth"] = Prop("integer", McpTexts.MaxDepthArg),
        }, "symbol", "target"),
    ];

    private static JsonObject Prop(string type, string description) => new() { ["type"] = type, ["description"] = description };

    private static JsonObject Tool(string name, string description, JsonObject props, params string[] required)
    {
        if (name != "list_snapshots") props["snapshot"] = Prop("string", McpTexts.SnapshotArg);
        return new JsonObject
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
    }

    private static JsonObject ListSnapshots(SnapshotCatalog catalog)
    {
        var items = new JsonArray();
        foreach (var (name, directory) in catalog.Entries())
        {
            try
            {
                var m = SnapshotReader.ReadManifest(directory);
                items.Add(new JsonObject
                {
                    ["name"] = name, ["snapshotId"] = m.Id.Value, ["schema"] = m.Schema, ["commit"] = m.CommitSha, ["configHash"] = m.ConfigHash,
                    ["analyzerVersions"] = new JsonObject(m.AnalyzerVersions.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => KeyValuePair.Create(k.Key, (JsonNode?)k.Value))),
                    ["nodeCount"] = m.NodeCount, ["edgeCount"] = m.EdgeCount,
                });
            }
            catch (Exception e)
            {
                items.Add(new JsonObject { ["name"] = name, ["error"] = McpTexts.SnapshotUnavailable(e.Message) });
            }
        }
        return ToolOk(new JsonObject { ["snapshots"] = items });
    }

    private static JsonObject CallTool(string name, JsonObject args, LoadedSnapshot loaded, SnapshotCatalog catalog)
    {
        var q = loaded.Query;
        switch (name)
        {
            case "search_symbols":
                if (Str(args, "text") is not { } text) return ToolError(McpTexts.MissingArgument("text"), null);
                var (sLimit, sOffset) = PageArgs(args);
                // Probe one row past the page. When the probe comes back full, more rows may exist
                // beyond this page, so total stays null and truncated is true. When the probe is
                // not full, the search was exhaustive and total is the full match count.
                var probe = q.Search(text, Str(args, "kind"), sOffset + sLimit + 1);
                var probeFull = probe.Count > sOffset + sLimit;
                var sTotal = probeFull ? (int?)null : probe.Count;
                return ToolOk(Page(probe.Skip(sOffset).Take(sLimit).Select(NodeJson), sTotal, sOffset));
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
            case "get_callers":
            case "get_callees":
                if (ResolveTarget(args, loaded, out var ccTarget) is { } ccError) return ccError;
                var (ccLimit, ccOffset) = PageArgs(args);
                var callers = name == "get_callers";
                var edges = callers ? q.Callers(ccTarget.Id) : q.Callees(ccTarget.Id);
                var ccResult = Page(edges.Skip(ccOffset).Take(ccLimit).Select(e => EdgeJson(e, q.GetNode(callers ? e.From : e.To), callers ? e.From : e.To)), edges.Count, ccOffset);
                ccResult["target"] = NodeJson(ccTarget);
                return ToolOk(ccResult);
            case "impact_analysis":
                if (ResolveTarget(args, loaded, out var iTarget) is { } iError) return iError;
                var iDirection = DirectionArg(args, "direction", "callers", ["callers", "callees"]);
                if (iDirection is null) return ToolError(McpTexts.MissingArgument("direction"), null);
                var iMaxDepth = MaxDepthArg(args);
                var iTraversal = Traversal.Traverse(q, iTarget.Id, iDirection == "callers", EdgeKinds.Calls, iMaxDepth);
                return ToolOk(TraversalPage(args, q, iTarget, iDirection, null, iMaxDepth, iTraversal));
            case "get_dependencies":
                if (ResolveTarget(args, loaded, out var dTarget) is { } dError) return dError;
                var dKind = Str(args, "kind") ?? (args.ContainsKey("kind") ? null : EdgeKinds.DependsOn);
                if (dKind is null || !EdgeKinds.All.Contains(dKind))
                    return ToolError(McpTexts.InvalidEdgeKind(Str(args, "kind") ?? ""), null);
                var dDirection = DirectionArg(args, "direction", "outgoing", ["outgoing", "incoming"]);
                if (dDirection is null) return ToolError(McpTexts.MissingArgument("direction"), null);
                var dMaxDepth = MaxDepthArg(args);
                var dTraversal = Traversal.Traverse(q, dTarget.Id, dDirection == "incoming", dKind, dMaxDepth);
                return ToolOk(TraversalPage(args, q, dTarget, dDirection, dKind, dMaxDepth, dTraversal));
            case "list_diagnostics":
                var (dgLimit, dgOffset) = PageArgs(args);
                var dgCode = Str(args, "code");
                var diagnostics = loaded.Graph.Diagnostics
                    .Where(d => dgCode is null || d.Code == dgCode)
                    .OrderBy(d => d.Code, StringComparer.Ordinal)
                    .ThenBy(d => d.Span?.FilePath, StringComparer.Ordinal)
                    .ThenBy(d => d.Span?.StartLine ?? 0)
                    .ThenBy(d => d.Span?.StartColumn ?? 0)
                    .ThenBy(d => d.Message, StringComparer.Ordinal)
                    .ToList();
                var dgResult = Page(diagnostics.Skip(dgOffset).Take(dgLimit).Select(DiagnosticJson), diagnostics.Count, dgOffset);
                return ToolOk(dgResult);
            case "change_impact":
                if (Str(args, "baseSnapshot") is not { } baseSnapshot) return ToolError(McpTexts.MissingArgument("baseSnapshot"), null);
                Graph baseGraph;
                SnapshotManifest baseManifest;
                if (catalog.Has(baseSnapshot))
                {
                    var (baseLoaded, baseError) = catalog.Get(baseSnapshot);
                    if (baseLoaded is null) return ToolError(baseError!, null);
                    baseGraph = baseLoaded.Graph;
                    baseManifest = baseLoaded.Manifest;
                }
                else
                {
                    try { (baseGraph, baseManifest) = SnapshotReader.Read(baseSnapshot); }
                    catch (Exception e) { return ToolError(McpTexts.SnapshotUnavailable(e.Message), null); }
                }
                var ciMaxDepth = args["maxDepth"] is JsonValue cmdv && cmdv.TryGetValue<int>(out var cmd) ? Math.Clamp(cmd, 0, 10) : 6;
                var ciMaxNodes = args["maxNodes"] is JsonValue cmnv && cmnv.TryGetValue<int>(out var cmn) ? Math.Clamp(cmn, 1, 5000) : 500;
                var (ciLimit, ciOffset) = PageArgs(args);
                var ciReport = ChangeImpactAnalyzer.Analyze(baseGraph, baseManifest, loaded.Graph, loaded.Manifest,
                    options: new ChangeImpactOptions(ciMaxDepth, ciMaxNodes));
                var ciJson = ChangeImpactJson.ToNode(ciReport);
                var ciAll = (ciJson["affectedSymbols"] as JsonArray ?? new JsonArray()).Select(n => n!.DeepClone()).ToList();
                var ciPage = ciAll.Skip(ciOffset).Take(ciLimit).ToArray();
                ciJson["affectedSymbols"] = new JsonArray(ciPage);
                ciJson["affectedPage"] = new JsonObject
                {
                    ["count"] = ciPage.Length,
                    ["truncated"] = ciOffset + ciPage.Length < ciAll.Count,
                    ["total"] = ciAll.Count,
                    ["offset"] = ciOffset,
                    ["limit"] = ciLimit,
                };
                return ToolOk(ciJson);
            case "diff_snapshots":
                if (Str(args, "otherSnapshot") is not { } otherSnapshot) return ToolError(McpTexts.MissingArgument("otherSnapshot"), null);
                var ignoreMoves = args["ignoreMoves"] is JsonValue im && im.TryGetValue<bool>(out var ib) && ib;
                var (fLimit, fOffset) = PageArgs(args);
                JsonObject diffResult;
                if (catalog.Has(otherSnapshot))
                {
                    var (other, otherError) = catalog.Get(otherSnapshot);
                    if (other is null) return ToolError(otherError!, null);
                    return ToolOk(DiffPage(loaded.Graph, other.Graph, ignoreMoves, fLimit, fOffset));
                }
                try
                {
                    var (otherGraph, _) = SnapshotReader.Read(otherSnapshot);
                    diffResult = DiffPage(loaded.Graph, otherGraph, ignoreMoves, fLimit, fOffset);
                }
                catch (Exception e) { return ToolError(McpTexts.SnapshotUnavailable(e.Message), null); }
                return ToolOk(diffResult);
            case "list_entry_points":
                var (eLimit, eOffset) = PageArgs(args);
                var entryPoints = FlowQueries.EntryPoints(q);
                return ToolOk(Page(entryPoints.Skip(eOffset).Take(eLimit).Select(NodeJson), entryPoints.Count, eOffset));
            case "trace_flow":
                if (ResolveTarget(args, loaded, out var tTarget) is { } tError) return tError;
                var tMaxDepth = MaxDepthArg(args);
                var tMaxSteps = args["maxSteps"] is JsonValue tsv && tsv.TryGetValue<int>(out var tms)
                    ? Math.Clamp(tms, 1, 1000) : 200;
                var (tLimit, tOffset) = PageArgs(args);
                var trace = FlowQueries.TraceFlow(q, tTarget.Id, tMaxDepth, tMaxSteps);
                var tPartial = trace.TruncatedBySteps || trace.TruncatedByVisitedCap || trace.ReachedDepthLimit;
                var tTotal = tPartial ? (int?)null : trace.Steps.Count;
                var tResult = Page(
                    trace.Steps.Skip(tOffset).Take(tLimit).Select(s => FlowStepJson(q, s.NodeId, s.Depth, s.ViaEdge, false)),
                    tTotal, tOffset, tPartial);
                tResult["target"] = NodeJson(tTarget);
                tResult["maxDepth"] = tMaxDepth;
                tResult["maxSteps"] = tMaxSteps;
                tResult["seedFound"] = trace.SeedFound;
                tResult["truncatedBySteps"] = trace.TruncatedBySteps;
                tResult["truncatedByVisitedCap"] = trace.TruncatedByVisitedCap;
                tResult["reachedDepthLimit"] = trace.ReachedDepthLimit;
                tResult["unresolvedEdges"] = new JsonArray(trace.UnresolvedEdges.Select(EdgeGapJson).ToArray());
                tResult["externalLeaves"] = new JsonArray(trace.ExternalLeaves.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray());
                return ToolOk(tResult);
            case "find_path":
                if (ResolveTarget(args, loaded, out var pFrom) is { } pError) return pError;
                if (ResolveArg(args, "target", loaded, out var pTo) is { } pToError) return pToError;
                var pMaxDepth = MaxDepthArg(args);
                var path = FlowQueries.FindPath(q, pFrom.Id, pTo.Id, pMaxDepth);
                return ToolOk(new JsonObject
                {
                    ["from"] = NodeJson(pFrom),
                    ["to"] = NodeJson(pTo),
                    ["found"] = path.Found,
                    ["truncatedByCap"] = path.TruncatedByCap,
                    ["reachedDepthLimit"] = path.ReachedDepthLimit,
                    ["maxDepth"] = pMaxDepth,
                    ["steps"] = new JsonArray(path.Steps
                        .Select((s, i) => FlowStepJson(q, s.NodeId, i + 1, s.Edge, s.Reversed)).ToArray()),
                });
            default:
                throw new InvalidOperationException("Unknown tool: " + name);
        }
    }

    private static string? Str(JsonObject args, string key) =>
        args[key] is JsonValue v && v.TryGetValue<string>(out var s) && !string.IsNullOrWhiteSpace(s) ? s : null;

    private static (int Limit, int Offset) PageArgs(JsonObject args)
    {
        var limit = args["limit"] is JsonValue lv && lv.TryGetValue<int>(out var l) ? Math.Clamp(l, 1, MaxLimit) : DefaultLimit;
        var offset = args["offset"] is JsonValue ov && ov.TryGetValue<int>(out var o) ? Math.Clamp(o, 0, MaxOffset) : 0;
        return (limit, offset);
    }

    private static int MaxDepthArg(JsonObject args) =>
        args["maxDepth"] is JsonValue mv && mv.TryGetValue<int>(out var d) ? Math.Clamp(d, 1, 10) : 3;

    /// <returns>The default when the argument is absent, the value when allowed, or null when present but invalid.</returns>
    private static string? DirectionArg(JsonObject args, string key, string fallback, string[] allowed)
    {
        if (!args.ContainsKey(key)) return fallback;
        var value = Str(args, key);
        return value is not null && allowed.Contains(value, StringComparer.Ordinal) ? value : null;
    }

    /// <summary>Resolves the <c>symbol</c> argument exactly like get_callers. Returns a tool error, or null with <paramref name="target"/> set.</summary>
    private static JsonObject? ResolveTarget(JsonObject args, LoadedSnapshot loaded, out Node target) =>
        ResolveArg(args, "symbol", loaded, out target);

    private static JsonObject? ResolveArg(JsonObject args, string key, LoadedSnapshot loaded, out Node target)
    {
        target = null!;
        if (Str(args, key) is not { } symbol) return ToolError(McpTexts.MissingArgument(key), null);
        var matches = SymbolResolver.Resolve(loaded.Query, symbol);
        if (matches.Count == 0) return ToolError(McpTexts.SymbolNotFound(symbol), null);
        if (matches.Count > 1)
            return ToolError(McpTexts.AmbiguousSymbol(symbol, matches.Count), new JsonObject { ["candidates"] = new JsonArray(matches.Take(MaxLimit).Select(NodeJson).ToArray()) });
        target = matches[0];
        return null;
    }

    private static JsonNode FlowStepJson(IGraphQuery q, string nodeId, int depth, Edge? edge, bool reversed) => new JsonObject
    {
        ["symbol"] = q.GetNode(nodeId) is { } node ? NodeJson(node) : new JsonObject { ["id"] = nodeId },
        ["depth"] = depth,
        ["edge"] = edge is null ? null : new JsonObject
        {
            ["kind"] = edge.Kind,
            ["confidence"] = edge.Confidence.ToString(),
            ["span"] = SpanJson(edge.Span),
            ["extractor"] = edge.Extractor,
        },
        ["reversed"] = reversed,
    };

    private static JsonNode EdgeGapJson(Edge edge) => new JsonObject
    {
        ["from"] = edge.From,
        ["kind"] = edge.Kind,
        ["to"] = edge.To,
        ["confidence"] = edge.Confidence.ToString(),
        ["span"] = SpanJson(edge.Span),
        ["extractor"] = edge.Extractor,
    };

    private static JsonObject TraversalPage(JsonObject args, IGraphQuery q, Node target, string direction, string? kind, int maxDepth, TraversalResult traversal)
    {
        var (limit, offset) = PageArgs(args);
        // truncated: page cuts the ordered hits, or the traversal stopped at the visited cap
        // while undiscovered neighbors were still reachable. At the cap, Hits.Count is not the
        // full reach, so total stays null like the search probe; visited keeps the capped count.
        var total = traversal.TruncatedByCap ? (int?)null : traversal.Hits.Count;
        var result = Page(traversal.Hits.Skip(offset).Take(limit).Select(h => TraversalJson(q, h)), total, offset, traversal.TruncatedByCap);
        result["target"] = NodeJson(target);
        result["direction"] = direction;
        if (kind is not null) result["kind"] = kind;
        result["maxDepth"] = maxDepth;
        result["visited"] = traversal.Hits.Count;
        return result;
    }

    private static JsonNode TraversalJson(IGraphQuery q, TraversalHit hit)
    {
        var edge = hit.DiscoveryEdge;
        return new JsonObject
        {
            ["symbol"] = q.GetNode(hit.NodeId) is { } node ? NodeJson(node) : new JsonObject { ["id"] = hit.NodeId },
            ["depth"] = hit.Depth,
            ["edge"] = new JsonObject
            {
                ["kind"] = edge.Kind,
                ["confidence"] = edge.Confidence.ToString(),
                ["span"] = SpanJson(edge.Span),
                ["extractor"] = edge.Extractor,
            },
        };
    }

    private static JsonNode DiagnosticJson(Diagnostic d) => new JsonObject
    {
        ["code"] = d.Code,
        ["message"] = d.Message,
        ["span"] = SpanJson(d.Span),
        ["extractor"] = d.Extractor,
    };

    private static JsonObject DiffPage(Graph before, Graph after, bool ignoreMoves, int limit, int offset)
    {
        var diff = SnapshotDiff.Compare(before, after);
        var movedNodes = ignoreMoves ? 0 : diff.MovedNodes.Count;
        var movedEdges = ignoreMoves ? 0 : diff.MovedEdges.Count;
        var counts = new JsonObject
        {
            ["addedNodes"] = diff.AddedNodes.Count,
            ["removedNodes"] = diff.RemovedNodes.Count,
            ["changedNodes"] = diff.ChangedNodes.Count,
            ["movedNodes"] = movedNodes,
            ["addedEdges"] = diff.AddedEdges.Count,
            ["removedEdges"] = diff.RemovedEdges.Count,
            ["movedEdges"] = movedEdges,
            ["addedDiagnostics"] = diff.AddedDiagnostics.Count,
            ["removedDiagnostics"] = diff.RemovedDiagnostics.Count,
        };

        var items = new List<JsonNode>();
        foreach (var id in diff.AddedNodes) items.Add(NodeDiffJson("addedNodes", id));
        foreach (var id in diff.RemovedNodes) items.Add(NodeDiffJson("removedNodes", id));
        foreach (var change in diff.ChangedNodes)
            items.Add(new JsonObject
            {
                ["category"] = "changedNodes", ["id"] = change.Id,
                ["fields"] = new JsonArray(change.Fields.Select(f => (JsonNode)JsonValue.Create(f)!).ToArray()),
            });
        if (!ignoreMoves)
        {
            foreach (var id in diff.MovedNodes) items.Add(NodeDiffJson("movedNodes", id));
        }
        foreach (var e in diff.AddedEdges) items.Add(EdgeDiffJson("addedEdges", e));
        foreach (var e in diff.RemovedEdges) items.Add(EdgeDiffJson("removedEdges", e));
        if (!ignoreMoves)
        {
            foreach (var e in diff.MovedEdges) items.Add(EdgeDiffJson("movedEdges", e));
        }
        foreach (var t in diff.AddedDiagnostics) items.Add(new JsonObject { ["category"] = "addedDiagnostics", ["text"] = t });
        foreach (var t in diff.RemovedDiagnostics) items.Add(new JsonObject { ["category"] = "removedDiagnostics", ["text"] = t });

        var result = Page(items.Skip(offset).Take(limit), items.Count, offset);
        result["counts"] = counts;
        result["ignoreMoves"] = ignoreMoves;
        return result;
    }

    private static JsonNode NodeDiffJson(string category, string id) => new JsonObject { ["category"] = category, ["id"] = id };

    private static JsonNode EdgeDiffJson(string category, EdgeKey e) => new JsonObject { ["category"] = category, ["from"] = e.From, ["kind"] = e.Kind, ["to"] = e.To };

    /// <summary>
    /// One page of a list. <paramref name="total"/> is the full result size when known, or null when a probe showed more rows exist.
    /// Truncated is true when total is null, when offset plus count is below total, or when <paramref name="forceTruncated"/> is set (traversal cap).
    /// </summary>
    private static JsonObject Page(IEnumerable<JsonNode> items, int? total, int offset, bool forceTruncated = false)
    {
        var list = items.ToList();
        var truncated = forceTruncated || total is null || (total is { } t && offset + list.Count < t);
        return new JsonObject
        {
            ["count"] = list.Count,
            ["truncated"] = truncated,
            ["total"] = total is { } tv ? (JsonNode?)JsonValue.Create(tv) : null,
            ["offset"] = offset,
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
