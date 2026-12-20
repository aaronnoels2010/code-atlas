using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CodeAtlas.History;

public static class HistoryJson
{
    private static readonly JsonWriterOptions Compact = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false };
    private static readonly JsonWriterOptions Pretty = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = true };

    public static string Render(HistorySnapshot snapshot) => Write(snapshot, includeDigest: true, Pretty) + "\n";

    public static string ComputeDigest(HistorySnapshot snapshot)
    {
        var bytes = Encoding.UTF8.GetBytes(Write(snapshot, includeDigest: false, Compact));
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Writes the fields inside a history object, without the opening and closing braces.</summary>
    public static void WriteFields(Utf8JsonWriter w, HistorySnapshot snapshot, bool includeDigest = true)
    {
        w.WriteString("schema", snapshot.Schema);
        if (includeDigest) w.WriteString("digest", snapshot.Digest);
        w.WriteString("configHash", snapshot.ConfigHash);
        w.WriteNumber("commits", snapshot.Commits);
        w.WriteBoolean("truncated", snapshot.Truncated);
        w.WriteStartArray("files");
        foreach (var file in snapshot.Files)
        {
            w.WriteStartObject();
            w.WriteString("path", file.Path);
            w.WriteNumber("commits", file.Commits);
            w.WriteNumber("addedLines", file.AddedLines);
            w.WriteNumber("deletedLines", file.DeletedLines);
            WriteNullableNumber(w, "firstChange", file.FirstChange);
            WriteNullableNumber(w, "lastChange", file.LastChange);
            w.WriteStartArray("authors");
            foreach (var author in file.Authors)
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
    }

    private static void WriteNullableNumber(Utf8JsonWriter w, string name, long? value)
    {
        if (value is { } number) w.WriteNumber(name, number);
        else w.WriteNull(name);
    }

    private static string Write(HistorySnapshot snapshot, bool includeDigest, JsonWriterOptions options)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, options))
        {
            w.WriteStartObject();
            WriteFields(w, snapshot, includeDigest);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal);
    }
}
