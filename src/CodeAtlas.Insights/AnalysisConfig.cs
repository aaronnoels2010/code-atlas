using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CodeAtlas.Insights;

/// <summary>One configured architecture module and the repo-relative selectors that map nodes to it.</summary>
public sealed record AnalysisModuleConfig(
    string Id,
    string Name,
    string Layer,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> Projects,
    IReadOnlyList<string> Namespaces);

/// <summary>
/// Separate L1 analysis configuration. It is never part of the L0 scan config or snapshot ID.
/// Loading and canonicalization are deterministic: module order and list order do not change the hash.
/// </summary>
public sealed class AnalysisConfig
{
    public const int MaxBytes = 64 * 1024;
    public const int MaxModules = 200;
    public const int MaxSelectorsPerModule = 1000;
    private const int MaxIdLength = 128;
    private const int MaxNameLength = 200;
    private const int MaxLayerLength = 128;
    private const int MaxSelectorLength = 512;

    public static AnalysisConfig Empty { get; } = new([]);

    public IReadOnlyList<AnalysisModuleConfig> Modules { get; }

    private AnalysisConfig(IReadOnlyList<AnalysisModuleConfig> modules)
    {
        Modules = modules;
    }

    /// <summary>Reads one explicit config file. No path from the exception message reaches the artifact.</summary>
    public static AnalysisConfig Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes || info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new AnalysisConfigException(info.Exists && info.Length > MaxBytes ? InsightTexts.ConfigTooLargeCode : InsightTexts.ConfigUnreadableCode,
                    info.Exists && info.Length > MaxBytes ? InsightTexts.ConfigTooLarge : InsightTexts.ConfigUnreadable);
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxBytes) throw new AnalysisConfigException(InsightTexts.ConfigTooLargeCode, InsightTexts.ConfigTooLarge);
            ReadOnlySpan<byte> span = bytes;
            if (span.StartsWith(Encoding.UTF8.Preamble)) span = span[Encoding.UTF8.Preamble.Length..];
            try
            {
                return Parse(new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span));
            }
            catch (DecoderFallbackException)
            {
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidJsonCode, InsightTexts.ConfigInvalidJson);
            }
        }
        catch (AnalysisConfigException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new AnalysisConfigException(InsightTexts.ConfigUnreadableCode, InsightTexts.ConfigUnreadable);
        }
    }

    /// <summary>Parses and validates an analysis/1 JSON object from text.</summary>
    public static AnalysisConfig Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new AnalysisConfigException(InsightTexts.ConfigTooLargeCode, InsightTexts.ConfigTooLarge);

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                AllowTrailingCommas = false,
                CommentHandling = JsonCommentHandling.Disallow,
                MaxDepth = 8,
            });
        }
        catch (JsonException)
        {
            throw new AnalysisConfigException(InsightTexts.ConfigInvalidJsonCode, InsightTexts.ConfigInvalidJson);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidShapeCode, InsightTexts.ConfigInvalidShape);

            JsonElement? modulesElement = null;
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name == "schema")
                {
                    if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() != "analysis/1")
                        throw new AnalysisConfigException(InsightTexts.ConfigInvalidShapeCode, InsightTexts.ConfigSchema);
                }
                else if (property.Name == "modules")
                {
                    modulesElement = property.Value;
                }
                else
                {
                    throw new AnalysisConfigException(InsightTexts.ConfigUnknownKeyCode, InsightTexts.ConfigUnknownKey(Shown(property.Name)));
                }
            }
            if (modulesElement is not { ValueKind: JsonValueKind.Array } modulesArray)
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidShapeCode, InsightTexts.ConfigInvalidShape);
            if (modulesArray.GetArrayLength() > MaxModules)
                throw new AnalysisConfigException(InsightTexts.ConfigTooManyModulesCode, InsightTexts.ConfigTooManyModules);

            var modules = new List<AnalysisModuleConfig>();
            var moduleIds = new HashSet<string>(StringComparer.Ordinal);
            var pathOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var projectOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var namespaceOwners = new Dictionary<string, string>(StringComparer.Ordinal);
            var index = 0;
            foreach (var element in modulesArray.EnumerateArray())
            {
                index++;
                if (element.ValueKind != JsonValueKind.Object)
                    throw new AnalysisConfigException(InsightTexts.ConfigInvalidModuleCode, InsightTexts.ConfigInvalidModule);

                string? id = null, name = null, layer = null;
                List<string>? paths = null, projects = null, namespaces = null;
                foreach (var property in element.EnumerateObject())
                {
                    switch (property.Name)
                    {
                        case "id":
                            id = RequiredString(property.Value, "id", index);
                            break;
                        case "name":
                            name = OptionalString(property.Value, "name", index);
                            break;
                        case "layer":
                            layer = OptionalString(property.Value, "layer", index);
                            break;
                        case "paths":
                            paths = ReadList(property.Value, "paths", index);
                            break;
                        case "projects":
                            projects = ReadList(property.Value, "projects", index);
                            break;
                        case "namespaces":
                            namespaces = ReadList(property.Value, "namespaces", index);
                            break;
                        default:
                            throw new AnalysisConfigException(InsightTexts.ConfigInvalidModuleCode, InsightTexts.ConfigUnknownModuleKey(Shown(property.Name)));
                    }
                }
                if (id is null)
                    throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigRequiredField("id", index));
                if (!IsValidId(id))
                    throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigInvalidId);
                if (!moduleIds.Add(id))
                    throw new AnalysisConfigException(InsightTexts.ConfigDuplicateModuleCode, InsightTexts.ConfigDuplicateModule(id));

                name ??= id;
                layer ??= InsightTexts.LayerUnclassified;
                if (!IsValidDisplayString(name, MaxNameLength))
                    throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigInvalidFieldFor("name"));
                if (!IsValidDisplayString(layer, MaxLayerLength))
                    throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigInvalidFieldFor("layer"));

                var normalizedPaths = NormalizeList(paths, IsValidPath, InsightTexts.ConfigInvalidPath);
                var normalizedProjects = NormalizeList(projects, IsValidProject, InsightTexts.ConfigInvalidProject);
                var normalizedNamespaces = NormalizeList(namespaces, IsValidNamespace, InsightTexts.ConfigInvalidNamespace);
                ClaimSelectors(normalizedPaths, pathOwners, id, "paths");
                ClaimSelectors(normalizedProjects, projectOwners, id, "projects");
                ClaimSelectors(normalizedNamespaces, namespaceOwners, id, "namespaces");

                modules.Add(new AnalysisModuleConfig(id, name, layer,
                    Array.AsReadOnly(normalizedPaths), Array.AsReadOnly(normalizedProjects), Array.AsReadOnly(normalizedNamespaces)));
            }

            modules.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            return new AnalysisConfig(Array.AsReadOnly(modules.ToArray()));
        }
    }

    /// <summary>Deterministic compact canonical JSON of the effective config.</summary>
    public string Canonical()
    {
        using var buffer = new MemoryStream();
        using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false }))
        {
            w.WriteStartObject();
            w.WriteStartArray("modules");
            foreach (var module in Modules)
            {
                w.WriteStartObject();
                w.WriteString("id", module.Id);
                w.WriteString("name", module.Name);
                w.WriteString("layer", module.Layer);
                WriteArray(w, "paths", module.Paths);
                WriteArray(w, "projects", module.Projects);
                WriteArray(w, "namespaces", module.Namespaces);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    /// <summary>SHA-256 of <see cref="Canonical"/>, lowercase hex.</summary>
    public string Hash() => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical())));

    internal (AnalysisModuleConfig Module, string Selector)? MatchPath(string path)
    {
        (AnalysisModuleConfig Module, string Selector)? best = null;
        var bestLength = -1;
        foreach (var module in Modules)
        {
            foreach (var selector in module.Paths)
            {
                if (path != selector && !path.StartsWith(selector + "/", StringComparison.Ordinal)) continue;
                if (selector.Length > bestLength)
                {
                    best = (module, selector);
                    bestLength = selector.Length;
                }
            }
        }
        return best;
    }

    internal (AnalysisModuleConfig Module, string Selector)? MatchNamespace(string fullName)
    {
        (AnalysisModuleConfig Module, string Selector)? best = null;
        var bestLength = -1;
        foreach (var module in Modules)
        {
            foreach (var selector in module.Namespaces)
            {
                if (fullName != selector && !fullName.StartsWith(selector + ".", StringComparison.Ordinal)) continue;
                if (selector.Length > bestLength)
                {
                    best = (module, selector);
                    bestLength = selector.Length;
                }
            }
        }
        return best;
    }

    internal AnalysisModuleConfig? FindConfiguredModule(string id)
    {
        foreach (var module in Modules)
            if (module.Id == id) return module;
        return null;
    }

    private static string RequiredString(JsonElement value, string field, int index)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigWrongFieldType(field, index));
        return value.GetString()!;
    }

    private static string OptionalString(JsonElement value, string field, int index)
    {
        if (value.ValueKind != JsonValueKind.String)
            throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigWrongFieldType(field, index));
        return value.GetString()!;
    }

    private static List<string> ReadList(JsonElement value, string field, int index)
    {
        if (value.ValueKind != JsonValueKind.Array)
            throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigWrongFieldType(field, index));
        var result = new List<string>();
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String)
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigWrongFieldType(field, index));
            result.Add(item.GetString()!);
            if (result.Count > MaxSelectorsPerModule)
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, InsightTexts.ConfigListTooLong(field, index));
        }
        return result;
    }

    private static string[] NormalizeList(List<string>? values, Func<string, bool> valid, string problem)
    {
        if (values is null) return [];
        var result = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var raw in values)
        {
            var value = raw.Normalize(NormalizationForm.FormC);
            if (!valid(value))
                throw new AnalysisConfigException(InsightTexts.ConfigInvalidFieldCode, problem);
            result.Add(value);
        }
        return result.ToArray();
    }

    private static void ClaimSelectors(IReadOnlyList<string> selectors, Dictionary<string, string> owners, string moduleId, string field)
    {
        foreach (var selector in selectors)
        {
            if (!owners.TryGetValue(selector, out var first))
                owners[selector] = moduleId;
            else if (first != moduleId)
                throw new AnalysisConfigException(InsightTexts.ConfigDuplicateSelectorCode, InsightTexts.ConfigDuplicateSelector(selector, first, moduleId));
        }
    }

    private static bool IsValidId(string value)
    {
        if (value.Length == 0 || value.Length > MaxIdLength) return false;
        if (!char.IsAsciiLetterOrDigit(value[0])) return false;
        foreach (var c in value)
            if (!(char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')) return false;
        return true;
    }

    private static bool IsValidDisplayString(string value, int maxLength)
    {
        if (value.Length == 0 || value.Length > maxLength) return false;
        foreach (var c in value)
            if (char.IsControl(c)) return false;
        return true;
    }

    private static bool IsValidPath(string value)
    {
        if (value.Length == 0 || value.StartsWith('/') || value.Contains('\\')) return false;
        var parts = value.Split('/');
        foreach (var part in parts)
            if (part.Length == 0 || part is "." or "..") return false;
        return true;
    }

    private static bool IsValidProject(string value) => IsValidDisplayString(value, MaxSelectorLength);

    private static bool IsValidNamespace(string value)
    {
        if (!IsValidDisplayString(value, MaxSelectorLength)) return false;
        var parts = value.Split('.');
        foreach (var part in parts)
            if (part.Length == 0) return false;
        return true;
    }

    private static string Shown(string key)
    {
        var shown = new string(key.Take(64).Select(c => char.IsControl(c) ? '?' : c).ToArray());
        return shown;
    }

    private static void WriteArray(Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WriteStartArray(name);
        foreach (var value in values) w.WriteStringValue(value);
        w.WriteEndArray();
    }
}
