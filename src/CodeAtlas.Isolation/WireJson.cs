using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation;

/// <summary>Canonical JSON line rendering for the worker wire format. Must stay byte-equal to the Core snapshot rendering (tested).</summary>
internal static class WireJson
{
    private static readonly JsonWriterOptions Options = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };
    public static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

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

    public static string DoneLine(int nodes, int edges, int diagnostics) => Render(w =>
    {
        w.WriteStartObject();
        w.WriteBoolean("done", true);
        w.WriteNumber("nodes", nodes);
        w.WriteNumber("edges", edges);
        w.WriteNumber("diagnostics", diagnostics);
        w.WriteEndObject();
    });

    private static string Render(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>();
        using (var w = new Utf8JsonWriter(buffer, Options)) write(w);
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

    // ---- reading ----

    public static string Str(JsonElement r, string name) =>
        r.GetProperty(name) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : throw new JsonException(name);

    public static Node ReadNode(JsonElement r) =>
        new(Str(r, "id"), Str(r, "kind"), Str(r, "name"), ReadSpan(r), Str(r, "extractor"), Str(r, "extractorVersion"), ReadDict(r.GetProperty("facets")));

    public static Edge ReadEdge(JsonElement r) =>
        new(Str(r, "from"), Str(r, "to"), Str(r, "kind"), ReadSpan(r), Str(r, "extractor"), ReadConfidence(Str(r, "confidence")), ReadDict(r.GetProperty("facets")));

    public static Diagnostic ReadDiagnostic(JsonElement r) =>
        new(Str(r, "code"), Str(r, "message"), ReadSpan(r), Str(r, "extractor"));

    private static Confidence ReadConfidence(string name) =>
        Enum.TryParse<Confidence>(name, out var c) && Enum.IsDefined(c) && !char.IsDigit(name[0]) && name[0] != '-' && name[0] != '+'
            ? c : throw new JsonException("confidence");

    private static SourceSpan? ReadSpan(JsonElement r)
    {
        var s = r.GetProperty("span");
        if (s.ValueKind == JsonValueKind.Null) return null;
        return new SourceSpan(Str(s, "file"), s.GetProperty("startLine").GetInt32(), s.GetProperty("startColumn").GetInt32(),
            s.GetProperty("endLine").GetInt32(), s.GetProperty("endColumn").GetInt32());
    }

    private static Dictionary<string, string> ReadDict(JsonElement e)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject()) d.Add(p.Name, Str(e, p.Name));
        return d;
    }
}
