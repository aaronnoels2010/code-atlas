using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation;

public sealed class WorkerProtocolException(string message, Exception? inner = null) : Exception(message, inner);

public static class WorkerProtocol
{
    private static readonly JsonSerializerOptions OrderJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        AllowTrailingCommas = false,
    };

    /// <summary>Settings are absent from the message when null or empty. The protocol has no version number: an old message without them still parses.</summary>
    public static string WriteOrder(WorkOrder order) =>
        JsonSerializer.Serialize(order.Settings is { Count: 0 } ? order with { Settings = null } : order, OrderJson);

    public static WorkOrder ReadOrder(Stream json)
    {
        try
        {
            var order = JsonSerializer.Deserialize<WorkOrder>(json, OrderJson) ?? throw new WorkerProtocolException(IsolationTexts.OrderEmpty);
            if (order.Settings is null) return order;
            if (order.Settings.Values.Any(v => v is null)) throw new WorkerProtocolException(IsolationTexts.OrderInvalid("settings values must be strings"));
            return order.Settings.Count == 0 ? order with { Settings = null } : order;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException)
        {
            throw new WorkerProtocolException(IsolationTexts.OrderInvalid(e.Message), e);
        }
    }

    public static void WriteFragment(GraphFragment f, TextWriter w)
    {
        foreach (var n in f.Nodes) { w.Write(WireJson.Line(n)); w.Write('\n'); }
        foreach (var e in f.Edges) { w.Write(WireJson.Line(e)); w.Write('\n'); }
        foreach (var d in f.Diagnostics) { w.Write(WireJson.Line(d)); w.Write('\n'); }
        w.Write(WireJson.DoneLine(f.Nodes.Count, f.Edges.Count, f.Diagnostics.Count));
        w.Write('\n');
        w.Flush();
    }

    public static GraphFragment ReadFragment(TextReader r, long maxBytes)
    {
        List<Node> nodes = []; List<Edge> edges = []; List<Diagnostic> diags = [];
        var line = new StringBuilder();
        var buffer = new char[8192];
        long total = 0;
        (long N, long E, long D)? done = null;
        int read;
        while ((read = r.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += Encoding.UTF8.GetByteCount(buffer.AsSpan(0, read));
            if (total > maxBytes) throw new WorkerProtocolException(IsolationTexts.AnswerTooLarge(maxBytes));
            var start = 0;
            for (var i = 0; i < read; i++)
            {
                if (buffer[i] != '\n') continue;
                line.Append(buffer, start, i - start);
                start = i + 1;
                if (done is not null) throw new WorkerProtocolException(IsolationTexts.AnswerAfterDone);
                done = Handle(line.ToString(), nodes, edges, diags);
                line.Clear();
            }
            line.Append(buffer, start, read - start);
        }
        if (line.Length > 0) throw new WorkerProtocolException(done is null ? IsolationTexts.AnswerTruncated : IsolationTexts.AnswerAfterDone);
        if (done is null) throw new WorkerProtocolException(total == 0 ? IsolationTexts.AnswerEmpty : IsolationTexts.AnswerNoDone);
        var (dn, de, dd) = done.Value;
        if (dn != nodes.Count || de != edges.Count || dd != diags.Count)
            throw new WorkerProtocolException(IsolationTexts.AnswerCountMismatch(nodes.Count, edges.Count, diags.Count, dn, de, dd));
        return new GraphFragment(nodes, edges, diags);
    }

    /// <summary>Parses one line; returns the counts of a done line, or null for a data line.</summary>
    private static (long, long, long)? Handle(string text, List<Node> nodes, List<Edge> edges, List<Diagnostic> diags)
    {
        try
        {
            using var doc = JsonDocument.Parse(text, WireJson.Strict);
            var r = doc.RootElement;
            if (r.ValueKind != JsonValueKind.Object) throw new JsonException(IsolationTexts.AnswerNotObject);
            if (r.TryGetProperty("done", out var d))
            {
                if (d.ValueKind != JsonValueKind.True) throw new JsonException(IsolationTexts.AnswerBadDone);
                return (r.GetProperty("nodes").GetInt32(), r.GetProperty("edges").GetInt32(), r.GetProperty("diagnostics").GetInt32());
            }
            switch (WireJson.Str(r, "type"))
            {
                case "node": nodes.Add(WireJson.ReadNode(r)); break;
                case "edge": edges.Add(WireJson.ReadEdge(r)); break;
                case "diagnostic": diags.Add(WireJson.ReadDiagnostic(r)); break;
                default: throw new JsonException(IsolationTexts.AnswerBadType);
            }
            return null;
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException)
        {
            throw new WorkerProtocolException(IsolationTexts.AnswerBadLine(e.Message), e);
        }
    }
}
