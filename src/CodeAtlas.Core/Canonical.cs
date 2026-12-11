using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CodeAtlas.Core;

/// <summary>Canonical JSON lines: fixed key order, facets sorted by key (ordinal), no whitespace.</summary>
internal static class Canonical
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };

    public static string Line(Node n) => Render(w =>
    {
        w.WriteStartObject();
        w.WriteString("type", "node");
        w.WriteString("id", n.Id);
        w.WriteString("kind", n.Kind);
        w.WriteString("name", n.Name);
        Span(w, n.Span);
        w.WriteString("extractor", n.Extractor);
        w.WriteString("extractorVersion", n.ExtractorVersion);
        Facets(w, n.Facets);
        w.WriteEndObject();
    });

    public static string Line(Edge e) => Render(w =>
    {
        w.WriteStartObject();
        w.WriteString("type", "edge");
        w.WriteString("from", e.From);
        w.WriteString("to", e.To);
        w.WriteString("kind", e.Kind);
        Span(w, e.Span);
        w.WriteString("extractor", e.Extractor);
        w.WriteString("confidence", e.Confidence.ToString());
        Facets(w, e.Facets);
        w.WriteEndObject();
    });

    public static string Line(Diagnostic d) => Render(w =>
    {
        w.WriteStartObject();
        w.WriteString("type", "diagnostic");
        w.WriteString("code", d.Code);
        w.WriteString("message", d.Message);
        Span(w, d.Span);
        w.WriteString("extractor", d.Extractor);
        w.WriteEndObject();
    });

    public static string Render(Action<Utf8JsonWriter> write, bool indented = false)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, indented ? Options with { Indented = true } : Options)) write(w);
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void Span(Utf8JsonWriter w, SourceSpan? s)
    {
        w.WritePropertyName("span");
        if (s is null) { w.WriteNullValue(); return; }
        w.WriteStartObject();
        w.WriteString("file", s.FilePath);
        w.WriteNumber("startLine", s.StartLine);
        w.WriteNumber("startColumn", s.StartColumn);
        w.WriteNumber("endLine", s.EndLine);
        w.WriteNumber("endColumn", s.EndColumn);
        w.WriteEndObject();
    }

    private static void Facets(Utf8JsonWriter w, IReadOnlyDictionary<string, string> facets)
    {
        w.WritePropertyName("facets");
        w.WriteStartObject();
        foreach (var kv in facets.OrderBy(k => k.Key, StringComparer.Ordinal)) w.WriteString(kv.Key, kv.Value);
        w.WriteEndObject();
    }

    public static int CompareSpan(SourceSpan? a, SourceSpan? b)
    {
        if (a is null || b is null) return a is null ? (b is null ? 0 : -1) : 1;
        var c = string.CompareOrdinal(a.FilePath, b.FilePath);
        if (c != 0) return c;
        c = a.StartLine.CompareTo(b.StartLine); if (c != 0) return c;
        c = a.StartColumn.CompareTo(b.StartColumn); if (c != 0) return c;
        c = a.EndLine.CompareTo(b.EndLine); if (c != 0) return c;
        return a.EndColumn.CompareTo(b.EndColumn);
    }
}
