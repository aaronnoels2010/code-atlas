using CodeAtlas.Insights;

namespace CodeAtlas.Rules;

public sealed record ForbiddenDependencyRule(string From, string To, string Reason);

/// <summary>
/// Separate rules/1 policy config. It never changes L0 facts or the insights/1 ID. Canonical JSON
/// sorts forbidden dependencies and disabled rules, but preserves layerOrder because order is semantic.
/// </summary>
public sealed class RulesConfig
{
    public const int MaxBytes = 64 * 1024;
    public const int MaxLayerOrder = 64;
    public const int MaxForbiddenDependencies = 1000;
    public const int MaxDisabledRules = 64;
    private const int MaxLayerLength = 128;
    private const int MaxSelectorLength = 512;
    private const int MaxReasonLength = 500;

    public static RulesConfig Empty { get; } = new(
        Array.Empty<string>(), Array.Empty<ForbiddenDependencyRule>(), Array.Empty<string>(), RulesTexts.DefaultHighFanIn);

    public IReadOnlyList<string> LayerOrder { get; }
    public IReadOnlyList<ForbiddenDependencyRule> ForbiddenDependencies { get; }
    public IReadOnlyList<string> DisabledRules { get; }
    public int HighFanIn { get; }
    private readonly HashSet<string> _disabled;

    private RulesConfig(
        IReadOnlyList<string> layerOrder,
        IReadOnlyList<ForbiddenDependencyRule> forbiddenDependencies,
        IReadOnlyList<string> disabledRules,
        int highFanIn)
    {
        LayerOrder = layerOrder;
        ForbiddenDependencies = forbiddenDependencies;
        DisabledRules = disabledRules;
        HighFanIn = highFanIn;
        _disabled = disabledRules.ToHashSet(StringComparer.Ordinal);
    }

    public bool IsRuleDisabled(string ruleId) => _disabled.Contains(ruleId);

    public static RulesConfig Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes || info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new RulesConfigException(
                    info.Exists && info.Length > MaxBytes ? RulesTexts.ConfigTooLargeCode : RulesTexts.ConfigUnreadableCode,
                    info.Exists && info.Length > MaxBytes ? RulesTexts.ConfigTooLarge : RulesTexts.ConfigUnreadable);
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxBytes)
                throw new RulesConfigException(RulesTexts.ConfigTooLargeCode, RulesTexts.ConfigTooLarge);
            ReadOnlySpan<byte> span = bytes;
            if (span.StartsWith(System.Text.Encoding.UTF8.Preamble)) span = span[System.Text.Encoding.UTF8.Preamble.Length..];
            try
            {
                return Parse(new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span));
            }
            catch (System.Text.DecoderFallbackException)
            {
                throw new RulesConfigException(RulesTexts.ConfigInvalidJsonCode, RulesTexts.ConfigInvalidJson);
            }
        }
        catch (RulesConfigException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new RulesConfigException(RulesTexts.ConfigUnreadableCode, RulesTexts.ConfigUnreadable);
        }
    }

    public static RulesConfig Parse(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new RulesConfigException(RulesTexts.ConfigTooLargeCode, RulesTexts.ConfigTooLarge);

        System.Text.Json.JsonDocument doc;
        try
        {
            doc = System.Text.Json.JsonDocument.Parse(json, new System.Text.Json.JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                AllowTrailingCommas = false,
                CommentHandling = System.Text.Json.JsonCommentHandling.Disallow,
                MaxDepth = 8,
            });
        }
        catch (System.Text.Json.JsonException)
        {
            throw new RulesConfigException(RulesTexts.ConfigInvalidJsonCode, RulesTexts.ConfigInvalidJson);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new RulesConfigException(RulesTexts.ConfigInvalidShapeCode, RulesTexts.ConfigInvalidShape);

            List<string>? layerOrder = null;
            List<ForbiddenDependencyRule>? forbidden = null;
            List<string>? disabled = null;
            var highFanIn = RulesTexts.DefaultHighFanIn;
            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "schema":
                        if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String
                            || property.Value.GetString() != RulesTexts.RulesSchema)
                            throw new RulesConfigException(RulesTexts.ConfigInvalidShapeCode, RulesTexts.ConfigInvalidShape);
                        break;
                    case "layerOrder":
                        layerOrder = ReadLayerOrder(property.Value);
                        break;
                    case "forbiddenDependencies":
                        forbidden = ReadForbiddenDependencies(property.Value);
                        break;
                    case "disabledRules":
                        disabled = ReadDisabledRules(property.Value);
                        break;
                    case "thresholds":
                        highFanIn = ReadThresholds(property.Value);
                        break;
                    default:
                        throw new RulesConfigException(RulesTexts.ConfigUnknownKeyCode, RulesTexts.ConfigUnknownKey(Shown(property.Name)));
                }
            }

            var normalizedLayers = layerOrder ?? new List<string>();
            var normalizedForbidden = forbidden ?? new List<ForbiddenDependencyRule>();
            var normalizedDisabled = disabled ?? new List<string>();
            normalizedForbidden.Sort((a, b) =>
            {
                var c = string.CompareOrdinal(a.From, b.From);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.To, b.To);
                return c != 0 ? c : string.CompareOrdinal(a.Reason, b.Reason);
            });
            normalizedDisabled.Sort(StringComparer.Ordinal);
            return new RulesConfig(
                Array.AsReadOnly(normalizedLayers.ToArray()),
                Array.AsReadOnly(normalizedForbidden.ToArray()),
                Array.AsReadOnly(normalizedDisabled.ToArray()),
                highFanIn);
        }
    }

    /// <summary>Deterministic compact canonical JSON, including layerOrder's semantic order.</summary>
    public string Canonical()
    {
        using var stream = new MemoryStream();
        using (var w = new System.Text.Json.Utf8JsonWriter(stream, new System.Text.Json.JsonWriterOptions
               {
                   Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   Indented = false,
               }))
        {
            w.WriteStartObject();
            WriteStrings(w, "layerOrder", LayerOrder);
            w.WritePropertyName("forbiddenDependencies");
            w.WriteStartArray();
            foreach (var rule in ForbiddenDependencies)
            {
                w.WriteStartObject();
                w.WriteString("from", rule.From);
                w.WriteString("to", rule.To);
                w.WriteString("reason", rule.Reason);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            WriteStrings(w, "disabledRules", DisabledRules);
            w.WritePropertyName("thresholds");
            w.WriteStartObject();
            w.WriteNumber("highFanIn", HighFanIn);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    public string Hash() =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(Canonical())));

    internal static bool Matches(string selector, InsightModule module) =>
        selector.StartsWith("layer:", StringComparison.Ordinal)
            ? module.Layer == selector[6..]
            : module.Id == selector;

    private static List<string> ReadLayerOrder(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigWrongFieldType("layerOrder"));
        if (value.GetArrayLength() > MaxLayerOrder)
            throw new RulesConfigException(RulesTexts.ConfigTooManyLayersCode, RulesTexts.ConfigTooManyLayers);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigWrongFieldType("layerOrder"));
            var layer = item.GetString()!;
            if (layer.Length == 0 || layer.Length > MaxLayerLength || layer.Any(char.IsControl))
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidFieldDetail);
            if (!seen.Add(layer))
                throw new RulesConfigException(RulesTexts.ConfigDuplicateLayerCode, RulesTexts.ConfigDuplicateLayer(Shown(layer)));
            result.Add(layer);
        }
        return result;
    }

    private static List<ForbiddenDependencyRule> ReadForbiddenDependencies(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigWrongFieldType("forbiddenDependencies"));
        if (value.GetArrayLength() > MaxForbiddenDependencies)
            throw new RulesConfigException(RulesTexts.ConfigTooManyDependenciesCode, RulesTexts.ConfigTooManyDependencies);
        var result = new List<ForbiddenDependencyRule>();
        var seen = new HashSet<(string From, string To)>();
        var index = 0;
        foreach (var item in value.EnumerateArray())
        {
            index++;
            if (item.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidForbiddenDetail);
            string? from = null, to = null, reason = null;
            foreach (var property in item.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "from":
                        from = RequiredString(property.Value, "from");
                        break;
                    case "to":
                        to = RequiredString(property.Value, "to");
                        break;
                    case "reason":
                        reason = RequiredString(property.Value, "reason");
                        break;
                    default:
                        throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigUnknownModuleKey(Shown(property.Name)));
                }
            }
            if (from is null || to is null)
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidField($"forbiddenDependencies[{index}] requires 'from' and 'to'."));
            ValidateSelector(from, "forbiddenDependencies.from");
            ValidateSelector(to, "forbiddenDependencies.to");
            reason ??= "";
            if (reason.Length > MaxReasonLength || reason.Any(char.IsControl))
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidForbiddenDetail);
            if (!seen.Add((from, to)))
                throw new RulesConfigException(RulesTexts.ConfigDuplicateDependencyCode, RulesTexts.ConfigDuplicateDependency(Shown(from), Shown(to)));
            result.Add(new ForbiddenDependencyRule(from, to, reason));
        }
        return result;
    }

    private static List<string> ReadDisabledRules(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.Array)
            throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigWrongFieldType("disabledRules"));
        if (value.GetArrayLength() > MaxDisabledRules)
            throw new RulesConfigException(RulesTexts.ConfigTooManyRulesCode, RulesTexts.ConfigTooManyRules);
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != System.Text.Json.JsonValueKind.String)
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidDisabledDetail);
            var id = item.GetString()!;
            if (!ArchitectureRulePack.KnownRuleIds.Contains(id))
                throw new RulesConfigException(RulesTexts.ConfigUnknownRuleCode, RulesTexts.ConfigUnknownRule(Shown(id)));
            if (!seen.Add(id))
                throw new RulesConfigException(RulesTexts.ConfigDuplicateRuleCode, RulesTexts.ConfigDuplicateRule(id));
            result.Add(id);
        }
        return result;
    }

    private static int ReadThresholds(System.Text.Json.JsonElement value)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.Object)
            throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidThresholdDetail);
        var highFanIn = RulesTexts.DefaultHighFanIn;
        foreach (var property in value.EnumerateObject())
        {
            if (property.Name != "highFanIn")
                throw new RulesConfigException(RulesTexts.ConfigUnknownKeyCode, RulesTexts.ConfigUnknownKey(Shown(property.Name)));
            if (property.Value.ValueKind != System.Text.Json.JsonValueKind.Number || !property.Value.TryGetInt32(out var number)
                || number < RulesTexts.MinHighFanIn || number > RulesTexts.MaxHighFanIn)
                throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigInvalidThresholdDetail);
            highFanIn = number;
        }
        return highFanIn;
    }

    private static string RequiredString(System.Text.Json.JsonElement value, string field)
    {
        if (value.ValueKind != System.Text.Json.JsonValueKind.String)
            throw new RulesConfigException(RulesTexts.ConfigInvalidFieldCode, RulesTexts.ConfigWrongFieldType(field));
        return value.GetString()!;
    }

    private static void ValidateSelector(string selector, string field)
    {
        if (selector.Length == 0 || selector.Length > MaxSelectorLength || selector.Any(char.IsControl))
            throw new RulesConfigException(RulesTexts.ConfigInvalidSelectorCode, RulesTexts.ConfigInvalidSelector(field));
        if (selector.StartsWith("layer:", StringComparison.Ordinal))
        {
            var layer = selector[6..];
            if (layer.Length == 0 || layer.Length > MaxLayerLength || layer.Any(char.IsControl))
                throw new RulesConfigException(RulesTexts.ConfigInvalidSelectorCode, RulesTexts.ConfigInvalidSelector(field));
        }
    }

    private static string Shown(string text)
    {
        var trimmed = text.Length > 64 ? text[..64] : text;
        return new string(trimmed.Select(c => char.IsControl(c) ? '?' : c).ToArray());
    }

    private static void WriteStrings(System.Text.Json.Utf8JsonWriter w, string name, IReadOnlyList<string> values)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var value in values) w.WriteStringValue(value);
        w.WriteEndArray();
    }
}
