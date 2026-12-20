using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.History;

namespace CodeAtlas.Insights;

/// <summary>Deterministic canonical JSON for insights/1 artifacts.</summary>
public static class InsightJson
{
    private static readonly JsonWriterOptions Compact = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = false,
    };

    private static readonly JsonWriterOptions Pretty = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
    };

    /// <summary>Pretty JSON with a trailing LF and the insight ID included.</summary>
    public static string Render(InsightSnapshot snapshot) => Write(snapshot, includeId: true, Pretty) + "\n";

    /// <summary>SHA-256 over the compact canonical payload without the insightId field, lowercase hex.</summary>
    public static string ComputeId(InsightSnapshot snapshot) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Write(snapshot, includeId: false, Compact))));

    private static string Write(InsightSnapshot s, bool includeId, JsonWriterOptions options)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, options))
        {
            w.WriteStartObject();
            w.WriteString("schema", s.Schema);
            if (includeId) w.WriteString("insightId", s.InsightId);
            w.WriteString("sourceSnapshotId", s.SourceSnapshotId);
            w.WriteString("builder", s.Builder);
            w.WriteString("builderVersion", s.BuilderVersion);
            w.WriteString("analysisConfigHash", s.AnalysisConfigHash);

            if (s.History is not null)
            {
                w.WritePropertyName("history");
                w.WriteStartObject();
                HistoryJson.WriteFields(w, s.History);
                w.WritePropertyName("modules");
                w.WriteStartArray();
                foreach (var module in s.HistoryModules)
                {
                    w.WriteStartObject();
                    w.WriteString("module", module.Module);
                    w.WriteNumber("files", module.Files);
                    w.WriteNumber("commits", module.Commits);
                    w.WriteNumber("addedLines", module.AddedLines);
                    w.WriteNumber("deletedLines", module.DeletedLines);
                    WriteNullableNumber(w, "firstChange", module.FirstChange);
                    WriteNullableNumber(w, "lastChange", module.LastChange);
                    w.WritePropertyName("authors");
                    w.WriteStartArray();
                    foreach (var author in module.Authors)
                    {
                        w.WriteStartObject();
                        w.WriteString("author", author.Author);
                        w.WriteNumber("commits", author.Commits);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }

            w.WritePropertyName("metrics");
            w.WriteStartObject();
            w.WriteNumber("graphNodeCount", s.Metrics.GraphNodeCount);
            w.WriteNumber("graphEdgeCount", s.Metrics.GraphEdgeCount);
            w.WriteNumber("moduleCount", s.Metrics.ModuleCount);
            w.WriteNumber("mappedNodeCount", s.Metrics.MappedNodeCount);
            w.WriteNumber("unmappedNodeCount", s.Metrics.UnmappedNodeCount);
            w.WriteNumber("dependencyCount", s.Metrics.DependencyCount);
            w.WriteNumber("crossModuleEdgeCount", s.Metrics.CrossModuleEdgeCount);
            w.WriteNumber("cycleCount", s.Metrics.CycleCount);
            w.WriteEndObject();

            WriteDebt(w, s.Debt);
            WriteRisk(w, s.Risk);

            w.WritePropertyName("modules");
            w.WriteStartArray();
            foreach (var module in s.Modules)
            {
                w.WriteStartObject();
                w.WriteString("id", module.Id);
                w.WriteString("name", module.Name);
                w.WriteString("layer", module.Layer);
                w.WriteString("basis", module.Basis);
                w.WritePropertyName("roots");
                w.WriteStartArray();
                foreach (var root in module.Roots) w.WriteStringValue(root);
                w.WriteEndArray();
                w.WriteNumber("nodeCount", module.NodeCount);
                w.WriteNumber("fileCount", module.FileCount);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WritePropertyName("assignments");
            w.WriteStartArray();
            foreach (var assignment in s.Assignments)
            {
                w.WriteStartObject();
                w.WriteString("node", assignment.NodeId);
                w.WriteString("module", assignment.ModuleId);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WritePropertyName("dependencies");
            w.WriteStartArray();
            foreach (var dependency in s.Dependencies)
            {
                w.WriteStartObject();
                w.WriteString("from", dependency.From);
                w.WriteString("to", dependency.To);
                w.WriteNumber("edgeCount", dependency.EdgeCount);
                WriteCounts(w, "edgeKinds", dependency.EdgeKinds);
                WriteCounts(w, "confidenceCounts", dependency.ConfidenceCounts);
                w.WritePropertyName("evidence");
                w.WriteStartArray();
                foreach (var evidence in dependency.Evidence)
                {
                    w.WriteStartObject();
                    w.WriteString("from", evidence.From);
                    w.WriteString("kind", evidence.Kind);
                    w.WriteString("to", evidence.To);
                    w.WriteString("confidence", evidence.Confidence.ToString());
                    WriteSpan(w, evidence.Span);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WritePropertyName("cycles");
            w.WriteStartArray();
            foreach (var cycle in s.Cycles)
            {
                w.WriteStartObject();
                w.WritePropertyName("modules");
                w.WriteStartArray();
                foreach (var module in cycle.Modules) w.WriteStringValue(module);
                w.WriteEndArray();
                w.WriteNumber("dependencyCount", cycle.DependencyCount);
                w.WritePropertyName("edgeKinds");
                w.WriteStartArray();
                foreach (var kind in cycle.EdgeKinds) w.WriteStringValue(kind);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WritePropertyName("diagnostics");
            w.WriteStartArray();
            foreach (var diagnostic in s.Diagnostics)
            {
                w.WriteStartObject();
                w.WriteString("code", diagnostic.Code);
                w.WriteString("message", diagnostic.Message);
                if (diagnostic.Subject is null) w.WriteNull("subject"); else w.WriteString("subject", diagnostic.Subject);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
    }

    private static void WriteDebt(Utf8JsonWriter w, InsightDebt debt)
    {
        w.WritePropertyName("debt");
        w.WriteStartObject();
        w.WriteBoolean("traversalComplete", debt.TraversalComplete);
        w.WriteBoolean("incompleteFacts", debt.IncompleteFacts);
        w.WriteNumber("entryPointCount", debt.EntryPointCount);
        w.WriteNumber("visitedNodeCount", debt.VisitedNodeCount);

        w.WritePropertyName("unreferencedCandidates");
        w.WriteStartArray();
        foreach (var candidate in debt.UnreferencedCandidates)
        {
            w.WriteStartObject();
            w.WriteString("node", candidate.NodeId);
            w.WriteString("module", candidate.ModuleId);
            w.WriteString("kind", candidate.Kind);
            w.WriteString("name", candidate.Name);
            w.WriteString("confidence", candidate.Confidence.ToString().ToLowerInvariant());
            w.WriteString("reason", candidate.Reason);
            WriteSpan(w, candidate.Span);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("unresolvedLinks");
        w.WriteStartArray();
        foreach (var link in debt.UnresolvedLinks)
        {
            w.WriteStartObject();
            w.WriteString("module", link.ModuleId);
            w.WriteString("to", link.ToNode);
            w.WriteString("edgeKind", link.EdgeKind);
            w.WriteNumber("edgeCount", link.EdgeCount);
            w.WritePropertyName("evidence");
            w.WriteStartArray();
            foreach (var evidence in link.Evidence)
            {
                w.WriteStartObject();
                w.WriteString("from", evidence.From);
                w.WriteString("kind", evidence.Kind);
                w.WriteString("to", evidence.To);
                w.WriteString("confidence", evidence.Confidence.ToString());
                WriteSpan(w, evidence.Span);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("hotspots");
        w.WriteStartArray();
        foreach (var hotspot in debt.Hotspots)
        {
            w.WriteStartObject();
            w.WriteString("path", hotspot.Path);
            w.WriteString("module", hotspot.ModuleId);
            w.WriteNumber("commits", hotspot.Commits);
            w.WriteNumber("addedLines", hotspot.AddedLines);
            w.WriteNumber("deletedLines", hotspot.DeletedLines);
            w.WriteNumber("fanIn", hotspot.FanIn);
            w.WriteNumber("fanOut", hotspot.FanOut);
            w.WriteNumber("score", hotspot.Score);
            w.WriteNumber("rank", hotspot.Rank);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("ownership");
        w.WriteStartArray();
        foreach (var ownership in debt.Ownership)
        {
            w.WriteStartObject();
            w.WriteString("module", ownership.ModuleId);
            w.WriteNumber("commits", ownership.Commits);
            w.WriteNumber("authorCount", ownership.AuthorCount);
            if (ownership.TopAuthor is null) w.WriteNull("topAuthor"); else w.WriteString("topAuthor", ownership.TopAuthor);
            w.WriteNumber("topAuthorCommits", ownership.TopAuthorCommits);
            w.WriteNumber("topAuthorShareBasisPoints", ownership.TopAuthorShareBasisPoints);
            w.WriteBoolean("concentrated", ownership.Concentrated);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteRisk(Utf8JsonWriter w, InsightRisk risk)
    {
        w.WritePropertyName("risk");
        w.WriteStartObject();
        w.WritePropertyName("endpoints");
        w.WriteStartArray();
        foreach (var endpoint in risk.Endpoints)
        {
            w.WriteStartObject();
            w.WriteString("node", endpoint.NodeId);
            w.WriteString("name", endpoint.Name);
            if (endpoint.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", endpoint.ModuleId);
            if (endpoint.HandlerNodeId is null) w.WriteNull("handler"); else w.WriteString("handler", endpoint.HandlerNodeId);
            w.WriteBoolean("hasHandler", endpoint.HasHandler);
            w.WriteBoolean("testOrGenerated", endpoint.TestOrGenerated);
            WriteSpan(w, endpoint.Span);
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("endpointChains");
        w.WriteStartArray();
        foreach (var chain in risk.EndpointChains)
        {
            w.WriteStartObject();
            w.WriteString("endpoint", chain.EndpointId);
            w.WriteString("endpointName", chain.EndpointName);
            w.WriteString("target", chain.TargetNodeId);
            w.WriteString("targetName", chain.TargetName);
            if (chain.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", chain.ModuleId);
            w.WriteString("confidence", Lower(chain.Confidence));
            WriteSpan(w, chain.Span);
            w.WritePropertyName("steps");
            w.WriteStartArray();
            foreach (var step in chain.Steps)
            {
                w.WriteStartObject();
                w.WriteString("from", step.From);
                w.WriteString("kind", step.Kind);
                w.WriteString("to", step.To);
                w.WriteString("confidence", Lower(step.Confidence));
                WriteSpan(w, step.Span);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("fanIn");
        w.WriteStartArray();
        foreach (var item in risk.FanIn)
        {
            w.WriteStartObject();
            w.WriteString("node", item.NodeId);
            w.WriteString("name", item.Name);
            w.WriteString("kind", item.Kind);
            w.WriteString("module", item.ModuleId);
            w.WriteNumber("fanIn", item.FanIn);
            w.WriteString("confidence", Lower(item.Confidence));
            w.WritePropertyName("evidence");
            w.WriteStartArray();
            foreach (var edge in item.Evidence)
            {
                w.WriteStartObject();
                w.WriteString("from", edge.From);
                w.WriteString("kind", edge.Kind);
                w.WriteString("to", edge.To);
                w.WriteString("confidence", Lower(edge.Confidence));
                WriteSpan(w, edge.Span);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();

        w.WritePropertyName("blockingCalls");
        w.WriteStartArray();
        foreach (var call in risk.BlockingCalls)
        {
            w.WriteStartObject();
            w.WriteString("node", call.NodeId);
            w.WriteString("name", call.Name);
            if (call.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", call.ModuleId);
            w.WriteString("target", call.TargetNodeId);
            w.WriteString("targetName", call.TargetName);
            w.WriteString("confidence", Lower(call.Confidence));
            WriteSpan(w, call.Span);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    internal static string Lower(Confidence confidence) => confidence switch
    {
        Confidence.Exact => "exact",
        Confidence.Heuristic => "heuristic",
        _ => "unresolved",
    };

    private static void WriteCounts(Utf8JsonWriter w, string name, IReadOnlyList<InsightCount> counts)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var count in counts)
        {
            w.WriteStartObject();
            w.WriteString("key", count.Key);
            w.WriteNumber("count", count.Count);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteNullableNumber(Utf8JsonWriter w, string name, long? value)
    {
        if (value is { } number) w.WriteNumber(name, number);
        else w.WriteNull(name);
    }

    private static void WriteSpan(Utf8JsonWriter w, SourceSpan? span)
    {
        w.WritePropertyName("span");
        if (span is null)
        {
            w.WriteNullValue();
            return;
        }
        w.WriteStartObject();
        w.WriteString("file", span.FilePath);
        w.WriteNumber("startLine", span.StartLine);
        w.WriteNumber("startColumn", span.StartColumn);
        w.WriteNumber("endLine", span.EndLine);
        w.WriteNumber("endColumn", span.EndColumn);
        w.WriteEndObject();
    }
}
