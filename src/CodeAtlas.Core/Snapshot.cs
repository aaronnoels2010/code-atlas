using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace CodeAtlas.Core;

public readonly record struct SnapshotId(string Value)
{
    public override string ToString() => Value;
}

public sealed record SnapshotInputs(IReadOnlyDictionary<string, string> AnalyzerVersions, string ConfigHash, string? CommitSha);

public sealed record SnapshotManifest(SnapshotId Id, string Schema, IReadOnlyDictionary<string, string> AnalyzerVersions,
    string ConfigHash, string? CommitSha, int NodeCount, int EdgeCount);

internal static class SnapshotFormat
{
    public const string Schema = "ucg/1";
    public const string GraphFile = "graph.jsonl";
    public const string ManifestFile = "manifest.json";
    private static readonly UTF8Encoding Utf8 = new(false);

    public static byte[] GraphBytes(Graph g)
    {
        var sb = new StringBuilder();
        foreach (var n in g.Nodes) sb.Append(Canonical.Line(n)).Append('\n');
        foreach (var e in g.Edges) sb.Append(Canonical.Line(e)).Append('\n');
        foreach (var d in g.Diagnostics) sb.Append(Canonical.Line(d)).Append('\n');
        return Utf8.GetBytes(sb.ToString());
    }

    public static SnapshotId ComputeId(byte[] graphBytes, IReadOnlyDictionary<string, string> analyzerVersions, string configHash)
    {
        var inputs = string.Join(';', analyzerVersions.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => $"{k.Key}={k.Value}"));
        var tail = Utf8.GetBytes($"\nanalyzers:{inputs}\nconfig:{configHash}");
        return new SnapshotId(Convert.ToHexStringLower(SHA256.HashData([.. graphBytes, .. tail])));
    }

    public static string ManifestJson(SnapshotManifest m, int diagnosticCount) => Canonical.Render(w =>
    {
        w.WriteStartObject();
        w.WriteString("snapshotId", m.Id.Value);
        w.WriteString("schema", m.Schema);
        w.WritePropertyName("analyzerVersions");
        w.WriteStartObject();
        foreach (var kv in m.AnalyzerVersions.OrderBy(k => k.Key, StringComparer.Ordinal)) w.WriteString(kv.Key, kv.Value);
        w.WriteEndObject();
        w.WriteString("configHash", m.ConfigHash);
        if (m.CommitSha is null) w.WriteNull("commit"); else w.WriteString("commit", m.CommitSha);
        w.WriteNumber("nodeCount", m.NodeCount);
        w.WriteNumber("edgeCount", m.EdgeCount);
        w.WriteNumber("diagnosticCount", diagnosticCount);
        w.WriteEndObject();
    }, indented: true).Replace("\r\n", "\n") + "\n";

    public static void WriteText(string path, string text) => File.WriteAllBytes(path, Utf8.GetBytes(text));
}

public static class SnapshotWriter
{
    public static SnapshotId Write(Graph graph, SnapshotInputs inputs, string directory) => Write(graph, inputs, directory, null);

    /// <param name="beforeFinalMove">Test seam: runs after the graph is in place and before the manifest move.</param>
    internal static SnapshotId Write(Graph graph, SnapshotInputs inputs, string directory, Action? beforeFinalMove)
    {
        var bytes = SnapshotFormat.GraphBytes(graph);
        var id = SnapshotFormat.ComputeId(bytes, inputs.AnalyzerVersions, inputs.ConfigHash);
        Directory.CreateDirectory(directory);
        var manifest = new SnapshotManifest(id, SnapshotFormat.Schema, inputs.AnalyzerVersions, inputs.ConfigHash,
            inputs.CommitSha, graph.Nodes.Count, graph.Edges.Count);
        var manifestBytes = System.Text.Encoding.UTF8.GetBytes(SnapshotFormat.ManifestJson(manifest, graph.Diagnostics.Count));
        var suffix = "." + Guid.NewGuid().ToString("N") + ".tmp";
        var graphTemp = Path.Combine(directory, SnapshotFormat.GraphFile + suffix);
        var manifestTemp = Path.Combine(directory, SnapshotFormat.ManifestFile + suffix);
        try
        {
            File.WriteAllBytes(graphTemp, bytes);
            File.WriteAllBytes(manifestTemp, manifestBytes);
            File.Move(graphTemp, Path.Combine(directory, SnapshotFormat.GraphFile), overwrite: true);
            beforeFinalMove?.Invoke();
            File.Move(manifestTemp, Path.Combine(directory, SnapshotFormat.ManifestFile), overwrite: true);
        }
        finally
        {
            TryDelete(graphTemp);
            TryDelete(manifestTemp);
        }
        return id;
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); }
        catch (IOException) { /* best effort */ }
        catch (UnauthorizedAccessException) { /* best effort */ }
    }
}

public static class SnapshotReader
{
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    public static string ManifestPath(string directory) => Path.Combine(directory, SnapshotFormat.ManifestFile);

    public static string GraphPath(string directory) => Path.Combine(directory, SnapshotFormat.GraphFile);

    public static bool IsSnapshotDirectory(string directory) => File.Exists(ManifestPath(directory));

    /// <summary>Reads the manifest alone. It does not read or check the graph file.</summary>
    public static SnapshotManifest ReadManifest(string directory)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(ManifestPath(directory)), Strict);
            var schema = Str(doc.RootElement, "schema");
            if (schema != SnapshotFormat.Schema)
                throw new SnapshotCorruptException(CoreTexts.WrongSchema(schema, SnapshotFormat.Schema));
            return ReadManifest(doc.RootElement).Manifest;
        }
        catch (SnapshotCorruptException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or ArgumentException or NullReferenceException or OverflowException)
        {
            throw new SnapshotCorruptException(CoreTexts.CannotRead(e.Message), e);
        }
    }

    public static (Graph Graph, SnapshotManifest Manifest) Read(string directory)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory, SnapshotFormat.ManifestFile)), Strict);
            var schema = Str(doc.RootElement, "schema");
            if (schema != SnapshotFormat.Schema)
                throw new SnapshotCorruptException(CoreTexts.WrongSchema(schema, SnapshotFormat.Schema));
            var (manifest, diagnosticCount) = ReadManifest(doc.RootElement);
            var bytes = File.ReadAllBytes(Path.Combine(directory, SnapshotFormat.GraphFile));
            var actual = SnapshotFormat.ComputeId(bytes, manifest.AnalyzerVersions, manifest.ConfigHash);
            if (actual != manifest.Id)
                throw new SnapshotCorruptException(CoreTexts.IdMismatch(manifest.Id.Value, actual.Value));
            var graph = ParseGraph(bytes);
            if (graph.Nodes.Count != manifest.NodeCount || graph.Edges.Count != manifest.EdgeCount || graph.Diagnostics.Count != diagnosticCount)
                throw new SnapshotCorruptException(CoreTexts.CountMismatch);
            return (graph, manifest);
        }
        catch (SnapshotCorruptException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException
            or InvalidOperationException or FormatException or ArgumentException or NullReferenceException or OverflowException)
        {
            throw new SnapshotCorruptException(CoreTexts.CannotRead(e.Message), e);
        }
    }

    private static string Str(JsonElement r, string name) =>
        r.GetProperty(name) is { ValueKind: JsonValueKind.String } v ? v.GetString()! : throw new SnapshotCorruptException(CoreTexts.NotAString(name));

    private static (SnapshotManifest Manifest, int DiagnosticCount) ReadManifest(JsonElement r)
    {
        var commit = r.GetProperty("commit");
        var manifest = new SnapshotManifest(new SnapshotId(Str(r, "snapshotId")), Str(r, "schema"),
            Dict(r.GetProperty("analyzerVersions")), Str(r, "configHash"),
            commit.ValueKind == JsonValueKind.Null ? null : Str(r, "commit"),
            r.GetProperty("nodeCount").GetInt32(), r.GetProperty("edgeCount").GetInt32());
        return (manifest, r.GetProperty("diagnosticCount").GetInt32());
    }

    private static Graph ParseGraph(byte[] bytes)
    {
        List<Node> nodes = []; List<Edge> edges = []; List<Diagnostic> diags = [];
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line, Strict);
            var r = doc.RootElement;
            string S(string p) => Str(r, p);
            switch (S("type"))
            {
                case "node":
                    var node = new Node(S("id"), S("kind"), S("name"), Span(r), S("extractor"), S("extractorVersion"), Dict(r.GetProperty("facets")));
                    if (!ids.Add(node.Id)) throw new SnapshotCorruptException(CoreTexts.DuplicateNodeId(node.Id));
                    nodes.Add(node);
                    break;
                case "edge":
                    edges.Add(new Edge(S("from"), S("to"), S("kind"), Span(r), S("extractor"), ParseConfidence(S("confidence")), Dict(r.GetProperty("facets"))));
                    break;
                case "diagnostic":
                    diags.Add(new Diagnostic(S("code"), S("message"), Span(r), S("extractor")));
                    break;
                default:
                    throw new SnapshotCorruptException(CoreTexts.UnknownRecordType);
            }
        }
        return new Graph(nodes, edges, diags);
    }

    private static Confidence ParseConfidence(string name) =>
        Enum.TryParse<Confidence>(name, out var c) && Enum.IsDefined(c) && !char.IsDigit(name[0]) && name[0] != '-' && name[0] != '+'
            ? c : throw new SnapshotCorruptException(CoreTexts.UnknownConfidence(name));

    private static SourceSpan? Span(JsonElement r)
    {
        var s = r.GetProperty("span");
        if (s.ValueKind == JsonValueKind.Null) return null;
        return new SourceSpan(Str(s, "file"), s.GetProperty("startLine").GetInt32(),
            s.GetProperty("startColumn").GetInt32(), s.GetProperty("endLine").GetInt32(), s.GetProperty("endColumn").GetInt32());
    }

    private static Dictionary<string, string> Dict(JsonElement e)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in e.EnumerateObject()) d.Add(p.Name, Str(e, p.Name));
        return d;
    }
}
