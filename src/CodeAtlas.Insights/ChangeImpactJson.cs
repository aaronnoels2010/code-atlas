using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CodeAtlas.Core;

namespace CodeAtlas.Insights;

/// <summary>Deterministic JSON for change-impact/1 reports.</summary>
public static class ChangeImpactJson
{
    public static string Render(ChangeImpactReport report)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            w.WriteStartObject();
            WriteProperties(w, report);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray()) + "\n";
    }

    public static JsonObject ToNode(ChangeImpactReport report) =>
        JsonNode.Parse(Render(report))!.AsObject();

    /// <summary>Writes the report properties inside an already-open JSON object.</summary>
    public static void WriteProperties(Utf8JsonWriter w, ChangeImpactReport r)
    {
        w.WriteString("schema", r.Schema);
        w.WriteString("baseSnapshotId", r.BaseSnapshotId);
        w.WriteString("headSnapshotId", r.HeadSnapshotId);
        w.WriteString("scope", r.Scope);
        w.WriteString("confidence", Lower(r.Confidence));
        w.WriteBoolean("truncated", r.Truncated);
        w.WriteBoolean("incompleteFacts", r.IncompleteFacts);

        w.WritePropertyName("options");
        w.WriteStartObject();
        w.WriteNumber("maxDepth", r.Options.MaxDepth);
        w.WriteNumber("maxNodes", r.Options.MaxNodes);
        w.WriteNumber("maxGaps", r.Options.MaxGaps);
        w.WriteEndObject();

        w.WritePropertyName("summary");
        w.WriteStartObject();
        w.WriteNumber("changedSymbolCount", r.Summary.ChangedSymbolCount);
        w.WriteNumber("affectedSymbolCount", r.Summary.AffectedSymbolCount);
        w.WriteNumber("totalFileCount", r.Summary.TotalFileCount);
        w.WriteNumber("affectedFileCount", r.Summary.AffectedFileCount);
        w.WriteNumber("affectedFileBasisPoints", r.Summary.AffectedFileBasisPoints);
        w.WriteNumber("affectedModuleCount", r.Summary.AffectedModuleCount);
        w.WriteNumber("affectedEndpointCount", r.Summary.AffectedEndpointCount);
        w.WriteNumber("affectedJobCount", r.Summary.AffectedJobCount);
        w.WriteNumber("affectedTestCount", r.Summary.AffectedTestCount);
        w.WriteNumber("unresolvedGapCount", r.Summary.UnresolvedGapCount);
        w.WriteEndObject();

        w.WritePropertyName("flags");
        w.WriteStartObject();
        w.WriteBoolean("reachedDepthLimit", r.Flags.ReachedDepthLimit);
        w.WriteBoolean("truncatedByNodeCap", r.Flags.TruncatedByNodeCap);
        w.WriteBoolean("gapsTruncated", r.Flags.GapsTruncated);
        w.WriteBoolean("incompleteFacts", r.Flags.IncompleteFacts);
        w.WriteBoolean("truncated", r.Flags.Truncated);
        w.WriteEndObject();

        w.WritePropertyName("changedSymbols");
        w.WriteStartArray();
        foreach (var s in r.ChangedSymbols) WriteSymbol(w, s);
        w.WriteEndArray();

        w.WritePropertyName("affectedSymbols");
        w.WriteStartArray();
        foreach (var a in r.AffectedSymbols) WriteAffected(w, a);
        w.WriteEndArray();

        w.WritePropertyName("groups");
        w.WriteStartObject();
        WriteGroups(w, "files", r.Groups.Files);
        WriteGroups(w, "modules", r.Groups.Modules);
        WriteGroups(w, "endpoints", r.Groups.Endpoints);
        WriteGroups(w, "jobs", r.Groups.Jobs);
        WriteGroups(w, "tests", r.Groups.Tests);
        w.WriteEndObject();

        w.WritePropertyName("unresolvedGaps");
        w.WriteStartArray();
        foreach (var g in r.UnresolvedGaps) WriteGap(w, g);
        w.WriteEndArray();
    }

    internal static void WriteSymbol(Utf8JsonWriter w, ChangeImpactSymbol s)
    {
        w.WriteStartObject();
        w.WriteString("id", s.Id);
        w.WriteString("change", s.Change);
        w.WriteString("kind", s.Kind);
        w.WriteString("name", s.Name);
        if (s.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", s.ModuleId);
        if (s.FilePath is null) w.WriteNull("file"); else w.WriteString("file", s.FilePath);
        w.WritePropertyName("fields");
        w.WriteStartArray();
        foreach (var f in s.Fields) w.WriteStringValue(f);
        w.WriteEndArray();
        WriteSpan(w, s.Span);
        w.WriteString("confidence", Lower(s.Confidence));
        w.WriteEndObject();
    }

    internal static void WriteAffected(Utf8JsonWriter w, ChangeImpactAffected a)
    {
        w.WriteStartObject();
        w.WriteString("id", a.Id);
        w.WriteString("kind", a.Kind);
        w.WriteString("name", a.Name);
        if (a.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", a.ModuleId);
        if (a.FilePath is null) w.WriteNull("file"); else w.WriteString("file", a.FilePath);
        WriteSpan(w, a.Span);
        w.WriteNumber("depth", a.Depth);
        w.WriteString("confidence", Lower(a.Confidence));
        w.WriteString("rootChangeId", a.RootChangeId);
        w.WriteString("viaEdgeKind", a.ViaEdgeKind);
        w.WriteString("viaNodeId", a.ViaNodeId);
        w.WriteString("edgeConfidence", Lower(a.EdgeConfidence));
        w.WriteEndObject();
    }

    internal static void WriteGap(Utf8JsonWriter w, ChangeImpactGap g)
    {
        w.WriteStartObject();
        w.WriteString("from", g.From);
        w.WriteString("kind", g.Kind);
        w.WriteString("to", g.To);
        if (g.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", g.ModuleId);
        WriteSpan(w, g.Span);
        w.WriteString("confidence", Lower(g.Confidence));
        w.WriteEndObject();
    }

    internal static void WriteGroup(Utf8JsonWriter w, ChangeImpactGroup g)
    {
        w.WriteStartObject();
        w.WriteString("key", g.Key);
        if (g.ModuleId is null) w.WriteNull("module"); else w.WriteString("module", g.ModuleId);
        w.WriteNumber("count", g.Count);
        w.WritePropertyName("items");
        w.WriteStartArray();
        foreach (var item in g.Items) WriteAffected(w, item);
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteGroups(Utf8JsonWriter w, string name, IReadOnlyList<ChangeImpactGroup> groups)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var g in groups) WriteGroup(w, g);
        w.WriteEndArray();
    }

    internal static void WriteSpan(Utf8JsonWriter w, SourceSpan? span)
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

    internal static string Lower(Confidence confidence) => confidence switch
    {
        Confidence.Exact => "exact",
        Confidence.Heuristic => "heuristic",
        _ => "unresolved",
    };
}
