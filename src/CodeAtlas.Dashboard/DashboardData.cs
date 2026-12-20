using System.Text;
using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard;

/// <summary>The JSON payload the dashboard page reads. It is embedded in a JSON script element, so the
/// default encoder (which escapes HTML-sensitive characters) keeps repo text from closing the element.</summary>
public static class DashboardData
{
    /// <summary>Id of the script element that holds the payload in the page.</summary>
    public const string ElementId = "snapshot-data";

    public const int MaxArchitectureModules = 200;
    public const int MaxArchitectureDependencies = 500;
    public const int MaxArchitectureCycles = 50;
    public const int MaxArchitectureDiagnostics = 50;
    public const int MaxArchitectureFindings = 100;

    public static string ToJson(Graph graph, SnapshotManifest manifest)
    {
        var insight = new InsightBuilder().Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight);
        return ToJson(graph, manifest, insight, audit);
    }

    public static string ToJson(Graph graph, SnapshotManifest manifest, InsightSnapshot insight, AuditResult audit,
        ChangeImpactReport? impact = null, HealthSummary? health = null)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
            var moduleByNode = insight.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId, StringComparer.Ordinal);
            w.WriteStartObject();
            w.WriteString("snapshotId", manifest.Id.Value);
            w.WriteString("schema", manifest.Schema);
            if (manifest.CommitSha is null) w.WriteNull("commit"); else w.WriteString("commit", manifest.CommitSha);
            w.WriteNumber("nodeCount", graph.Nodes.Count);
            w.WriteNumber("edgeCount", graph.Edges.Count);
            w.WriteNumber("diagnosticCount", graph.Diagnostics.Count);

            w.WriteStartArray("nodes");
            foreach (var n in graph.Nodes)
            {
                w.WriteStartObject();
                w.WriteString("id", n.Id);
                w.WriteString("kind", n.Kind);
                w.WriteString("name", n.Name);
                Span(w, n.Span);
                w.WriteString("extractor", n.Extractor);
                if (moduleByNode.TryGetValue(n.Id, out var module)) w.WriteString("module", module);
                Facets(w, n.Facets);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("edges");
            foreach (var e in graph.Edges)
            {
                w.WriteStartObject();
                w.WriteString("from", e.From);
                w.WriteString("to", e.To);
                w.WriteString("kind", e.Kind);
                w.WriteString("confidence", e.Confidence.ToString().ToLowerInvariant());
                Facets(w, e.Facets);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("diagnostics");
            foreach (var d in graph.Diagnostics)
            {
                w.WriteStartObject();
                w.WriteString("code", d.Code);
                w.WriteString("message", d.Message);
                Span(w, d.Span);
                w.WriteString("extractor", d.Extractor);
                w.WriteEndObject();
            }
            w.WriteEndArray();

            w.WriteStartArray("entryPoints");
            foreach (var n in FlowQueries.EntryPoints(new InMemoryGraphQuery(graph))) w.WriteStringValue(n.Id);
            w.WriteEndArray();

            w.WritePropertyName("architecture");
            ArchitectureData.Write(w, insight, audit, impact, health);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void Span(Utf8JsonWriter w, SourceSpan? span)
    {
        w.WritePropertyName("span");
        if (span is null) { w.WriteNullValue(); return; }
        w.WriteStartObject();
        w.WriteString("file", span.FilePath);
        w.WriteNumber("line", span.StartLine);
        w.WriteEndObject();
    }

    private static void Facets(Utf8JsonWriter w, IReadOnlyDictionary<string, string> facets)
    {
        w.WritePropertyName("facets");
        w.WriteStartObject();
        foreach (var kv in facets.OrderBy(k => k.Key, StringComparer.Ordinal)) w.WriteString(kv.Key, kv.Value);
        w.WriteEndObject();
    }
}
