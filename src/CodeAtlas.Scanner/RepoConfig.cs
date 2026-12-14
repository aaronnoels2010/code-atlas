using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CodeAtlas.Scanner;

/// <summary>A repository config problem. <see cref="Code"/> is CFG001 to CFG008 (CFG008 is raised by the CLI). The message never contains an absolute path.</summary>
public sealed class RepoConfigException(string code, string message) : Exception(message) { public string Code { get; } = code; }

/// <summary>A named extra scan root. Its files appear in the graph under <c>&lt;Name&gt;/</c>.</summary>
public sealed record ScanRoot(string Name, string Path)
{
    public static bool IsValidName(string name) => RepoConfig.RootNameIsValid(name);
}

/// <summary>The optional <c>.codeatlas.json</c> in the repository root: extra ignore rules, extension to language names, extra scan roots and directory links to follow.</summary>
public sealed partial record RepoConfig(IReadOnlyList<string> Ignore, IReadOnlyDictionary<string, string> Languages,
    IReadOnlyDictionary<string, string>? AnalyzerSettings = null, IReadOnlyList<ScanRoot>? ScanRoots = null, IReadOnlyList<string>? LinkPaths = null)
{
    /// <summary>Analyzer id to the canonical (compact, key-sorted) JSON text of its settings object.</summary>
    public IReadOnlyDictionary<string, string> Analyzers => AnalyzerSettings ?? EmptySettings;

    /// <summary>Extra scan roots, in the order given.</summary>
    public IReadOnlyList<ScanRoot> Roots => ScanRoots ?? [];

    /// <summary>Repo-relative paths of the directory links to follow, or <c>*</c> for every directory link.</summary>
    public IReadOnlyList<string> FollowLinks => LinkPaths ?? [];

    private static readonly IReadOnlyDictionary<string, string> EmptySettings = new Dictionary<string, string>();
    public const string FileName = ".codeatlas.json";
    public const string CodeAnalyzerRejected = ScannerTexts.CodeConfigAnalyzerRejected;
    internal const long MaxBytes = 64 * 1024;
    internal const int MaxDepth = 8;
    internal const int MaxIgnoreRules = 200;
    internal const int MaxIgnoreLength = 256;
    internal const int MaxLanguages = 100;
    internal const int MaxAnalyzers = 16;
    internal const int MaxAnalyzerBytes = 16 * 1024;
    internal const int MaxAnalyzerDepth = 8;
    internal const int MaxRoots = 32;
    internal const int MaxRootPathLength = 1024;
    internal const int MaxFollowLinks = 200;
    internal const int MaxFollowLinkLength = 512;
    private const int ParseDepthLimit = 64;

    private static readonly HashSet<string> BuiltInExtensions = new(StringComparer.Ordinal)
    {
        ".cbl", ".cob", ".cobol", ".cpy", ".copy", ".pco", ".jcl", ".cs", ".js", ".mjs", ".ts", ".tsx", ".mts", ".cts", ".jsx", ".html", ".vue", ".aspx", ".ascx", ".master", ".asax", ".svc", ".razor", ".cshtml", ".xaml", ".csproj",
    };

    private static readonly HashSet<string> BuiltInLanguages = new(StringComparer.Ordinal)
    {
        "cobol", "jcl", "csharp", "javascript", "typescript", "vue", "webforms-markup", "razor", "xaml", "msbuild", Scanner.Languages.Unknown,
    };

    public bool IsEmpty => Ignore.Count == 0 && Languages.Count == 0 && Analyzers.Count == 0 && Roots.Count == 0 && FollowLinks.Count == 0;

    /// <summary>Empty when <see cref="IsEmpty"/>. Else compact JSON with sorted, distinct rules and a key-sorted map. An empty section is omitted.</summary>
    public string Canonical()
    {
        if (IsEmpty) return "";
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            if (Ignore.Count > 0)
            {
                w.WriteStartArray("ignore");
                foreach (var rule in Ignore.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) w.WriteStringValue(rule);
                w.WriteEndArray();
            }
            if (Languages.Count > 0)
            {
                w.WriteStartObject("languages");
                foreach (var kv in Languages.OrderBy(kv => kv.Key, StringComparer.Ordinal)) w.WriteString(kv.Key, kv.Value);
                w.WriteEndObject();
            }
            if (Analyzers.Count > 0)
            {
                w.WriteStartObject("analyzers");
                foreach (var kv in Analyzers.OrderBy(kv => kv.Key, StringComparer.Ordinal)) { w.WritePropertyName(kv.Key); w.WriteRawValue(kv.Value, skipInputValidation: true); }
                w.WriteEndObject();
            }
            if (Roots.Count > 0)
            {
                w.WriteStartArray("roots");
                foreach (var root in Roots.OrderBy(r => r.Name, StringComparer.Ordinal))
                {
                    w.WriteStartObject();
                    w.WriteString("name", root.Name);
                    w.WriteString("path", root.Path);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (FollowLinks.Count > 0)
            {
                w.WriteStartArray("followLinks");
                foreach (var link in FollowLinks.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)) w.WriteStringValue(link);
                w.WriteEndArray();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    /// <summary>Returns null when the file does not exist. Throws <see cref="RepoConfigException"/> for a bad file.</summary>
    public static RepoConfig? Load(string repoRoot)
    {
        var info = new FileInfo(Path.Combine(repoRoot, FileName));
        var isLink = info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint));
        if (isLink || Directory.Exists(info.FullName)) throw Fail(ScannerTexts.CodeConfigUnreadable, ScannerTexts.ConfigUnreadable);
        if (!info.Exists) return null;
        var bytes = ReadBytes(info.FullName);
        using var doc = Parse(bytes);
        try
        {
            return Build(doc.RootElement);
        }
        catch (InvalidOperationException)
        {
            // A JSON string escape that is not valid Unicode (a lone surrogate) parses, but cannot be read as a string.
            throw Fail(ScannerTexts.CodeConfigNotJson, ScannerTexts.ConfigNotJson);
        }
    }

    private static byte[] ReadBytes(string fullPath)
    {
        try
        {
            using var opened = RegularFile.TryOpen(fullPath) ?? throw Fail(ScannerTexts.CodeConfigUnreadable, ScannerTexts.ConfigUnreadable);
            if (opened.Length > MaxBytes) throw Fail(ScannerTexts.CodeConfigTooLarge, ScannerTexts.ConfigTooLarge);
            var buffer = new byte[(int)opened.Length];
            opened.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw Fail(ScannerTexts.CodeConfigUnreadable, ScannerTexts.ConfigUnreadable);
        }
    }

    private static JsonDocument Parse(byte[] bytes)
    {
        ReadOnlySpan<byte> span = bytes;
        if (span.StartsWith(Encoding.UTF8.Preamble)) span = span[Encoding.UTF8.Preamble.Length..];
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span);
            var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = ParseDepthLimit,
                AllowDuplicateProperties = false,
            });
            if (doc.RootElement.ValueKind == JsonValueKind.Object && DepthOutsideAnalyzers(doc.RootElement) <= MaxDepth) return doc;
            doc.Dispose();
        }
        catch (Exception e) when (e is JsonException or DecoderFallbackException or InvalidOperationException)
        {
            // fall through to CFG003 (InvalidOperationException: a lone surrogate escape in a key, found by the duplicate-key check)
        }
        throw Fail(ScannerTexts.CodeConfigNotJson, ScannerTexts.ConfigNotJson);
    }

    private static RepoConfig Build(JsonElement root)
    {
        // Check every key first, in ordinal order, so the result does not depend on the key order in the file.
        var unknown = root.EnumerateObject().Select(p => p.Name).Where(n => n is not ("ignore" or "languages" or "analyzers" or "roots" or "followLinks")).Order(StringComparer.Ordinal).FirstOrDefault();
        if (unknown is not null) throw Fail(ScannerTexts.CodeConfigUnknownKey, ScannerTexts.ConfigUnknownKey(unknown));
        var ignore = root.TryGetProperty("ignore", out var i) ? ReadIgnore(i) : [];
        var languages = root.TryGetProperty("languages", out var l) ? ReadLanguages(l) : new Dictionary<string, string>(StringComparer.Ordinal);
        var analyzers = root.TryGetProperty("analyzers", out var a) ? ReadAnalyzers(a) : new Dictionary<string, string>(StringComparer.Ordinal);
        var roots = root.TryGetProperty("roots", out var r) ? ReadRoots(r) : null;
        var links = root.TryGetProperty("followLinks", out var f) ? ReadFollowLinks(f) : null;
        return new RepoConfig(ignore, languages, analyzers, roots, links);
    }

    /// <summary>Letters, digits, . _ - ; 1 to 64 characters; starts with a letter or digit. Safe as the first segment of a graph path.</summary>
    internal static bool RootNameIsValid(string name) => RootNamePattern().IsMatch(name);

    private static List<ScanRoot> ReadRoots(JsonElement element)
    {
        var bad = Fail(ScannerTexts.CodeConfigRoots, ScannerTexts.ConfigRoots);
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > MaxRoots) throw bad;
        var roots = new List<ScanRoot>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || item.EnumerateObject().Count() != 2) throw bad;
            if (!item.TryGetProperty("name", out var n) || n.ValueKind != JsonValueKind.String) throw bad;
            if (!item.TryGetProperty("path", out var p) || p.ValueKind != JsonValueKind.String) throw bad;
            var name = n.GetString()!;
            var path = p.GetString()!;
            if (!RootNameIsValid(name) || !names.Add(name)) throw bad;
            if (path.Length is 0 or > MaxRootPathLength || path.Any(char.IsControl) || !System.IO.Path.IsPathFullyQualified(path)) throw bad;
            roots.Add(new ScanRoot(name, path));
        }
        return roots;
    }

    private static string[] ReadFollowLinks(JsonElement element)
    {
        var bad = Fail(ScannerTexts.CodeConfigFollowLinks, ScannerTexts.ConfigFollowLinks);
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > MaxFollowLinks) throw bad;
        var links = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw bad;
            var link = item.GetString()!.Trim().TrimEnd('/');
            if (link.Length is 0 or > MaxFollowLinkLength || link.Any(c => char.IsControl(c) || c == '\\') || link[0] == '/') throw bad;
            if (link != "*" && link.Split('/').Any(s => s is "" or "." or "..")) throw bad;
            links.Add(link);
        }
        return links.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    /// <summary>Nesting depth of the document (the root object is level 1), not counting what is below the values of <c>analyzers</c>: those have their own cap.</summary>
    private static int DepthOutsideAnalyzers(JsonElement root)
    {
        var deepest = 1;
        foreach (var p in root.EnumerateObject())
        {
            if (p.Name == "analyzers" && p.Value.ValueKind == JsonValueKind.Object)
            {
                deepest = Math.Max(deepest, p.Value.EnumerateObject().Any() ? 2 : 1);
                continue;
            }
            deepest = Math.Max(deepest, 1 + Depth(p.Value));
        }
        return deepest;
    }

    private static int Depth(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Object => 1 + e.EnumerateObject().Select(p => Depth(p.Value)).DefaultIfEmpty(0).Max(),
        JsonValueKind.Array => 1 + e.EnumerateArray().Select(Depth).DefaultIfEmpty(0).Max(),
        _ => 0,
    };

    private static Dictionary<string, string> ReadAnalyzers(JsonElement element)
    {
        var bad = Fail(ScannerTexts.CodeConfigAnalyzers, ScannerTexts.ConfigAnalyzers);
        if (element.ValueKind != JsonValueKind.Object) throw bad;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (map.Count >= MaxAnalyzers || p.Value.ValueKind != JsonValueKind.Object || !LanguagePattern().IsMatch(p.Name)) throw bad;
            if (Depth(p.Value) > MaxAnalyzerDepth) throw bad;
            var text = Canonicalize(p.Value);
            if (text is null || Encoding.UTF8.GetByteCount(text) > MaxAnalyzerBytes) throw bad;
            map[p.Name] = text;
        }
        return map;
    }

    /// <summary>Compact JSON with sorted keys; numbers keep their written text. Null for a control character in a string or a key.</summary>
    private static string? Canonicalize(JsonElement element)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = false }))
        {
            if (!Write(w, element)) return null;
        }
        return Encoding.UTF8.GetString(stream.ToArray());

        static bool Write(Utf8JsonWriter w, JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    w.WriteStartObject();
                    foreach (var p in e.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                    {
                        if (p.Name.Any(char.IsControl)) return false;
                        w.WritePropertyName(p.Name);
                        if (!Write(w, p.Value)) return false;
                    }
                    w.WriteEndObject();
                    return true;
                case JsonValueKind.Array:
                    w.WriteStartArray();
                    foreach (var item in e.EnumerateArray()) if (!Write(w, item)) return false;
                    w.WriteEndArray();
                    return true;
                case JsonValueKind.String:
                    var text = e.GetString()!;
                    if (text.Any(char.IsControl)) return false;
                    w.WriteStringValue(text);
                    return true;
                case JsonValueKind.Number: w.WriteRawValue(e.GetRawText(), skipInputValidation: true); return true;
                case JsonValueKind.True: w.WriteBooleanValue(true); return true;
                case JsonValueKind.False: w.WriteBooleanValue(false); return true;
                default: w.WriteNullValue(); return true;
            }
        }
    }

    private static string[] ReadIgnore(JsonElement element)
    {
        var bad = Fail(ScannerTexts.CodeConfigIgnore, ScannerTexts.ConfigIgnore);
        if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() > MaxIgnoreRules) throw bad;
        var rules = new List<string>();
        foreach (var item in element.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String) throw bad;
            var rule = item.GetString()!.Trim();
            if (rule.Length is 0 or > MaxIgnoreLength || rule.Any(c => char.IsControl(c) || c == '\\') || rule[0] is '!' or '#') throw bad;
            rules.Add(rule);
        }
        return rules.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
    }

    private static Dictionary<string, string> ReadLanguages(JsonElement element)
    {
        var bad = Fail(ScannerTexts.CodeConfigLanguages, ScannerTexts.ConfigLanguages);
        if (element.ValueKind != JsonValueKind.Object) throw bad;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in element.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            if (map.Count >= MaxLanguages || p.Value.ValueKind != JsonValueKind.String) throw bad;
            var value = p.Value.GetString()!;
            if (!ExtensionPattern().IsMatch(p.Name) || !LanguagePattern().IsMatch(value)) throw bad;
            if (BuiltInExtensions.Contains(p.Name) || BuiltInLanguages.Contains(value)) throw bad;
            map[p.Name] = value;
        }
        return map;
    }

    private static RepoConfigException Fail(string code, string message) => new(code, message);

    [GeneratedRegex(@"^\.[a-z0-9]{1,16}\z")] private static partial Regex ExtensionPattern();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,63}\z")] private static partial Regex RootNamePattern();
    [GeneratedRegex(@"^[a-z][a-z0-9-]{0,31}\z")] private static partial Regex LanguagePattern();
}
