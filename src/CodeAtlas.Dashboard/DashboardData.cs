using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Dashboard;

/// <summary>The JSON payload the dashboard page reads. It is embedded in a JSON script element, so the
/// default encoder (which escapes HTML-sensitive characters) keeps repo text from closing the element.</summary>
public static class DashboardData
{
    /// <summary>Id of the script element that holds the payload in the page.</summary>
    public const string ElementId = "snapshot-data";

    public static string ToJson(Graph graph, SnapshotManifest manifest)
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = false }))
        {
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
