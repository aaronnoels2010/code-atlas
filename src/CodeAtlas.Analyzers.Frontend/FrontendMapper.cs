using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend;

/// <summary>Outcome of <see cref="FrontendMapper.Map"/>: a fragment, or the reason the answer was refused.</summary>
internal sealed record MapResult(GraphFragment? Fragment, string? Error, string? VueSfc);

/// <summary>
/// Reader of the protocol 1 answer. Protocol breakage that repo text cannot cause refuses the answer. Text that repo text can
/// cause (a lone surrogate escape, a long or dirty name) never does: all strings go through <see cref="ReadString"/>, and at most
/// the one element with an unusable id is dropped.
/// </summary>
internal static class FrontendMapper
{
    private static readonly HashSet<string> NodeKindsAllowed = new(StringComparer.Ordinal)
        { NodeKinds.File, NodeKinds.Type, NodeKinds.Callable, NodeKinds.Field, NodeKinds.Property, NodeKinds.External, NodeKinds.CallSite, NodeKinds.Endpoint };

    private static readonly HashSet<string> EdgeKindsAllowed = new(StringComparer.Ordinal)
        { EdgeKinds.Contains, EdgeKinds.Declares, EdgeKinds.Inherits, EdgeKinds.Implements, EdgeKinds.Calls, EdgeKinds.References, EdgeKinds.DependsOn };

    private static readonly IReadOnlyDictionary<string, Confidence> Confidences = new Dictionary<string, Confidence>(StringComparer.Ordinal)
        { ["exact"] = Confidence.Exact, ["heuristic"] = Confidence.Heuristic, ["unresolved"] = Confidence.Unresolved };

    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    public static MapResult Map(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            return Read(doc.RootElement);
        }
        catch (JsonException e)
        {
            return Refused(string.Format(FrontendTexts.NotJsonMessage, e.Message));
        }
        catch (FormatException e)
        {
            return Refused(e.Message);
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException)
        {
            // Last resort only: every string is read through Read, which does not throw.
            return Refused(string.Format(FrontendTexts.BadTextMessage, e.Message));
        }
    }

    private const int NameMax = 512;
    private const int IdMax = 2048;
    private const int KeyMax = 128;
    private const int HashChars = 8;
    private const int MessageMax = 2048;
    private const int MaxFacets = 64;
    private const int MaxPerCode = 200;

    /// <summary>
    /// The one text cleaner: C0, DEL, C1 and U+2028/2029 become U+FFFD; the text is cut to <paramref name="max"/> chars
    /// (from the start, or from the end with <paramref name="keepEnd"/>) without splitting a surrogate pair.
    /// </summary>
    internal static string CleanText(string s, int max, bool keepEnd = false)
    {
        if (s.Length > max)
        {
            var start = keepEnd ? s.Length - max : 0;
            var length = max;
            if (keepEnd && char.IsLowSurrogate(s[start])) { start++; length--; }
            else if (!keepEnd && char.IsHighSurrogate(s[start + length - 1])) length--;
            s = s.Substring(start, length);
        }
        return s.Any(IsControl) ? string.Create(s.Length, s, static (span, src) =>
        {
            for (var i = 0; i < src.Length; i++) span[i] = IsControl(src[i]) ? '\uFFFD' : src[i];
        }) : s;
    }

    private static bool IsControl(char c) => c < 0x20 || (c >= 0x7F && c <= 0x9F) || c is '\u2028' or '\u2029';

    /// <summary>
    /// The one id helper. Control characters become U+FFFD; a text longer than 2,048 chars is cut to 2,039. When cleaning or
    /// cutting changed the text, "~" and 8 hex digits of the SHA-256 of the original are appended, so two originals never share an id.
    /// </summary>
    internal static string Id(string s)
    {
        var cleaned = CleanText(s, int.MaxValue);
        var cut = cleaned.Length > IdMax || (cleaned != s && cleaned.Length > IdMax - HashChars - 1);
        if (cut) cleaned = CleanText(cleaned, IdMax - HashChars - 1);
        return cut || cleaned != s ? Suffixed(cleaned, s) : s;
    }

    private static string Suffixed(string cleaned, string original) =>
        cleaned + "~" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(original)))[..HashChars].ToLowerInvariant();

    private static string Name(string s) => CleanText(s, NameMax);

    private static MapResult Refused(string reason) => new(null, reason, null);

    /// <summary>Collects the diagnostics for elements the mapper dropped; capped like every other code.</summary>
    private sealed class Drops
    {
        private int _count;
        public List<Diagnostic> Items { get; } = [];

        public void Add(string what, string reason)
        {
            if (++_count > MaxPerCode) return;
            Items.Add(new Diagnostic(FrontendTexts.ElementDroppedCode, string.Format(FrontendTexts.ElementDroppedMessage, what, reason), null, FrontendTexts.Extractor));
        }

        public int Total => _count;
    }

    private static MapResult Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new FormatException(FrontendTexts.RootMessage);
        if (!root.TryGetProperty("protocol", out var p) || p.ValueKind != JsonValueKind.Number || !p.TryGetInt32(out var version) || version != 1)
            throw new FormatException(FrontendTexts.BadProtocolMessage);

        var typescript = Str(root, "typescript", "answer");
        var vueSfc = NullableStr(root, "vueSfc", "answer");
        var extractorVersion = $"{FrontendTexts.Version}+ts{typescript}" + (vueSfc is null ? "" : $"+vue{vueSfc}");

        var drops = new Drops();
        var rawIds = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var nodes = new List<Node>();
        foreach (var e in Items(root, "nodes"))
            if (ReadNode(e, extractorVersion, rawIds, ids, drops) is { } node) nodes.Add(node);

        var rawEdges = new HashSet<(string, string, string)>();
        var edgeKeys = new HashSet<(string, string, string)>();
        var edges = new List<Edge>();
        foreach (var e in Items(root, "edges"))
            if (ReadEdge(e, rawEdges, edgeKeys, drops) is { } edge) edges.Add(edge);

        foreach (var e in Items(root, "calls")) AddCall(e, extractorVersion, rawIds, ids, nodes, edges, drops);

        var diagnostics = ReadDiagnostics(root, drops);
        diagnostics.AddRange(drops.Items);
        return new MapResult(new GraphFragment(nodes, edges, diagnostics), null, vueSfc);
    }

    private static List<Diagnostic> ReadDiagnostics(JsonElement root, Drops drops)
    {
        var result = new List<Diagnostic>();
        var perCode = new Dictionary<string, int>(StringComparer.Ordinal);
        var overflow = 0;
        foreach (var e in Items(root, "diagnostics"))
        {
            if (ReadDiagnostic(e, out var reason) is not { } d) { drops.Add("diagnostic", reason); continue; }
            perCode.TryGetValue(d.Code, out var n);
            perCode[d.Code] = n + 1;
            if (n >= MaxPerCode) overflow++;
            else result.Add(d);
        }
        if (overflow > 0) drops.Add("diagnostic", string.Format(FrontendTexts.CappedReason, overflow));
        return result;
    }

    private static Node? ReadNode(JsonElement e, string extractorVersion, HashSet<string> rawIds, HashSet<string> ids, Drops drops)
    {
        const string What = "node";
        var rawText = IdText(e, "id", What);
        var kind = Str(e, "kind", What);
        if (!NodeKindsAllowed.Contains(kind)) throw new FormatException(string.Format(FrontendTexts.BadValueMessage, What, "kind", kind));
        if (rawText.Value is not { } raw) { drops.Add(What, FrontendTexts.BadTextReason); return null; }
        if (!rawIds.Add(raw)) throw new FormatException(string.Format(FrontendTexts.DuplicateMessage, What, Name(raw)));
        var name = Name(Str(e, "name", What));
        var id = Id(raw);
        var span = e.TryGetProperty("span", out var s) && s.ValueKind != JsonValueKind.Null ? Span(s, null, What, drops) : null;
        var facets = Facets(e, What, drops);
        if (id.Length == 0) { drops.Add(What, FrontendTexts.EmptyIdReason); return null; }
        if (!ids.Add(id)) { drops.Add(What, FrontendTexts.DuplicateIdReason); return null; }
        return new Node(id, kind, name, span, FrontendTexts.Extractor, extractorVersion, facets);
    }

    private static Edge? ReadEdge(JsonElement e, HashSet<(string, string, string)> rawKeys, HashSet<(string, string, string)> keys, Drops drops)
    {
        const string What = "edge";
        var fromText = IdText(e, "from", What);
        var toText = IdText(e, "to", What);
        var kind = Str(e, "kind", What);
        if (!EdgeKindsAllowed.Contains(kind)) throw new FormatException(string.Format(FrontendTexts.BadValueMessage, What, "kind", kind));
        var confidence = Str(e, "confidence", What);
        if (!Confidences.TryGetValue(confidence, out var level)) throw new FormatException(string.Format(FrontendTexts.BadValueMessage, What, "confidence", confidence));
        if (fromText.Value is not { } rawFrom || toText.Value is not { } rawTo) { drops.Add(What, FrontendTexts.BadTextReason); return null; }
        if (!rawKeys.Add((rawFrom, kind, rawTo))) throw new FormatException(string.Format(FrontendTexts.DuplicateMessage, What, $"{Name(rawFrom)} {kind} {Name(rawTo)}"));
        var facets = Facets(e, What, drops);
        var from = Id(rawFrom);
        var to = Id(rawTo);
        if (from.Length == 0 || to.Length == 0) { drops.Add(What, FrontendTexts.EmptyIdReason); return null; }
        if (!keys.Add((from, kind, to))) { drops.Add(What, FrontendTexts.DuplicateIdReason); return null; }
        return new Edge(from, to, kind, null, FrontendTexts.Extractor, level, facets);
    }

    private static void AddCall(JsonElement e, string extractorVersion, HashSet<string> rawIds, HashSet<string> ids, List<Node> nodes, List<Edge> edges, Drops drops)
    {
        const string What = "call";
        var pathText = IdText(e, "path", What);
        var language = Str(e, "language", What);
        if (language is not ("typescript" or "vue")) throw new FormatException(string.Format(FrontendTexts.BadValueMessage, What, "language", language));
        var spanElement = Required(e, "span", What);
        var rawPath = RequiredNullableStr(e, "rawPath", What);
        var method = HttpPaths.NormalizeMethod(Str(e, "method", What));
        if (pathText.Value is not { } path) { drops.Add(What, FrontendTexts.BadTextReason); return; }
        if (Span(spanElement, path, What, drops) is not { } span) return;

        var rawId = $"callsite::{path}#{span.StartLine}:{span.StartColumn}";
        if (!rawIds.Add(rawId)) throw new FormatException(string.Format(FrontendTexts.DuplicateMessage, What, Name(rawId)));
        var dynamic = rawPath is null || HttpPaths.IsDynamic(rawPath);
        var callPath = dynamic ? FrontendTexts.DynamicPath : HttpPaths.Normalize(rawPath!);
        // The path part gets the id rule; the position tail stays intact.
        var id = $"callsite::{Id(path)}#{span.StartLine}:{span.StartColumn}";
        if (!ids.Add(id)) { drops.Add(What, FrontendTexts.DuplicateIdReason); return; }

        nodes.Add(new Node(id, NodeKinds.CallSite, Name($"{method} {callPath}"), span, FrontendTexts.Extractor, extractorVersion, new Dictionary<string, string>
        {
            ["http.method"] = CleanText(method, KeyMax),
            ["http.path"] = CleanText(callPath, MessageMax),
            ["http.dynamic"] = dynamic ? "true" : "false",
            ["core.language"] = language,
        }));
        edges.Add(new Edge(Id("file::" + path), id, EdgeKinds.Contains, null, FrontendTexts.Extractor, Confidence.Exact, NoFacets));
    }

    private static Diagnostic? ReadDiagnostic(JsonElement e, out string reason)
    {
        const string What = "diagnostic";
        reason = FrontendTexts.EmptyIdReason;
        var codeText = IdText(e, "code", What);
        var code = codeText.Value is { } c ? Id(c) : "";
        if (codeText.Value is null) reason = FrontendTexts.BadTextReason;
        var message = CleanText(Str(e, "message", What), MessageMax);
        var path = NullableStr(e, "path", What) is { } raw ? CleanText(raw, IdMax) : null;
        var line = OptionalInt(e, "line", What);
        var column = OptionalInt(e, "column", What);
        if (code.Length == 0) return null;
        var span = path is null ? null : new SourceSpan(path, line ?? 1, column ?? 1, line ?? 1, column ?? 1);
        return new Diagnostic(code, message, span, FrontendTexts.Extractor);
    }

    /// <summary>A span with a wrong JSON type refuses the answer; a number out of range drops the span (null).</summary>
    private static SourceSpan? Span(JsonElement s, string? path, string what, Drops drops)
    {
        if (s.ValueKind != JsonValueKind.Object) throw Bad(what, "span");
        var spanPath = CleanText(path ?? Str(s, "path", what), IdMax);
        var l1 = RangedInt(s, "l1", what);
        var c1 = RangedInt(s, "c1", what);
        var l2 = RangedInt(s, "l2", what);
        var c2 = RangedInt(s, "c2", what);
        if (l1 is null || c1 is null || l2 is null || c2 is null)
        {
            drops.Add(what, FrontendTexts.BadSpanReason);
            return null;
        }
        return new SourceSpan(spanPath, l1.Value, c1.Value, l2.Value, c2.Value);
    }

    /// <summary>
    /// Facet values are strings, booleans or numbers (rendered as text); any other JSON type refuses the answer.
    /// An empty key, a key that repeats after cleaning, or more than 64 facets drops that facet only.
    /// </summary>
    private static IReadOnlyDictionary<string, string> Facets(JsonElement e, string what, Drops drops)
    {
        if (!e.TryGetProperty("facets", out var f) || f.ValueKind == JsonValueKind.Null) return NoFacets;
        if (f.ValueKind != JsonValueKind.Object) throw Bad(what, "facets");
        var facets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in f.EnumerateObject())
        {
            var value = CleanText(p.Value.ValueKind switch
            {
                JsonValueKind.String => ReadString(p.Value).Text,
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                JsonValueKind.Number => p.Value.GetRawText(),
                _ => throw Bad(what, "facets." + CleanText(PropertyName(p), KeyMax)),
            }, MessageMax);
            var key = CleanText(PropertyName(p), KeyMax);
            if (key.Length == 0) drops.Add(what + " facet", FrontendTexts.EmptyIdReason);
            else if (facets.ContainsKey(key)) drops.Add(what + " facet", FrontendTexts.DuplicateIdReason);
            else if (facets.Count >= MaxFacets) drops.Add(what + " facet", FrontendTexts.CappedReason.Replace("{0} ", ""));
            else facets[key] = value;
        }
        return facets;
    }

    private static IEnumerable<JsonElement> Items(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var a) || a.ValueKind != JsonValueKind.Array) throw Bad("answer", name);
        foreach (var item in a.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) throw new FormatException(string.Format(FrontendTexts.ElementMessage, name));
            yield return item;
        }
    }

    private static JsonElement Required(JsonElement e, string name, string what) =>
        e.TryGetProperty(name, out var v) ? v : throw Bad(what, name);

    private static string Str(JsonElement e, string name, string what) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? ReadString(v).Text : throw Bad(what, name);

    /// <summary>An id-like string: <see cref="IdString.Value"/> is null when the text held a lone surrogate (the element is then dropped).</summary>
    private static IdString IdText(JsonElement e, string name, string what) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? ReadString(v) is var r && r.Valid ? new(r.Text) : new(null) : throw Bad(what, name);

    private readonly record struct IdString(string? Value);

    /// <summary>The ONE string reader. Never throws on a lone surrogate escape: the text then holds U+FFFD for each lone half and Valid is false.</summary>
    private static (string Text, bool Valid) ReadString(JsonElement v)
    {
        try { return (v.GetString()!, true); }
        catch (InvalidOperationException) { return (Unescape(v.GetRawText(), 1), false); }
    }

    /// <summary>The name of a property; same tolerance as <see cref="ReadString"/>.</summary>
    private static string PropertyName(JsonProperty p)
    {
        try { return p.Name; }
        catch (InvalidOperationException) { return Unescape(p.ToString(), 1); }
    }

    /// <summary>Decodes the JSON string literal that starts at <paramref name="i"/> (just after the opening quote); a lone surrogate becomes U+FFFD.</summary>
    private static string Unescape(string raw, int i)
    {
        var sb = new System.Text.StringBuilder();
        for (; i < raw.Length && raw[i] != '"'; i++)
        {
            if (raw[i] != '\\') { sb.Append(raw[i]); continue; }
            var c = raw[++i];
            if (c != 'u') { sb.Append(c switch { 'n' => '\n', 'r' => '\r', 't' => '\t', 'b' => '\b', 'f' => '\f', _ => c }); continue; }
            var unit = (char)Convert.ToInt32(raw.Substring(i + 1, 4), 16);
            i += 4;
            if (char.IsHighSurrogate(unit) && i + 6 < raw.Length && raw[i + 1] == '\\' && raw[i + 2] == 'u'
                && (char)Convert.ToInt32(raw.Substring(i + 3, 4), 16) is var low && char.IsLowSurrogate(low))
            {
                sb.Append(unit).Append(low);
                i += 6;
            }
            else sb.Append(char.IsSurrogate(unit) ? '\uFFFD' : unit);
        }
        return sb.ToString();
    }

    private static string? NullableStr(JsonElement e, string name, string what) =>
        !e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null ? null : Str(e, name, what);

    private static string? RequiredNullableStr(JsonElement e, string name, string what) =>
        Required(e, name, what).ValueKind == JsonValueKind.Null ? null : Str(e, name, what);

    /// <summary>A JSON number that fits an int and is at least 1, else null. A value that is not a number refuses the answer.</summary>
    private static int? RangedInt(JsonElement e, string name, string what) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.TryGetInt32(out var n) && n >= 1 ? n : null
            : throw Bad(what, name);

    private static int? OptionalInt(JsonElement e, string name, string what) =>
        !e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null ? null : RangedInt(e, name, what);

    private static FormatException Bad(string what, string field) => new(string.Format(FrontendTexts.BadFieldMessage, what, field));
}
