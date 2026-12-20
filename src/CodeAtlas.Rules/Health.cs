using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CodeAtlas.Rules;

public sealed class HealthConfigException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

public sealed record HealthBudget(int MaxErrors, int? MaxWarnings, int? MaxNotes);

public sealed record HealthCategoryCount(string Category, int Reported, int Suppressed, int Errors, int Warnings, int Notes);

public sealed record HealthRuleCount(string RuleId, string Category, string Version, int Reported, int Suppressed);

public sealed record HealthRequirement(string RuleId, string Category, string Status, IReadOnlyList<string> RequiredFacts, string Reason);

public sealed record HealthSummary(
    string SourceSnapshotId,
    string InsightId,
    string RulesConfigHash,
    string HealthConfigHash,
    string Status,
    IReadOnlyList<string> Basis,
    AuditSummary Summary,
    IReadOnlyList<HealthCategoryCount> Categories,
    IReadOnlyList<HealthRuleCount> Rules,
    int SecurityFindingCount,
    int PerformanceFindingCount,
    int RiskFindingCount,
    IReadOnlyList<HealthRequirement> RequiresFacts,
    HealthBudget Budget)
{
    public string Schema => HealthTexts.Schema;
    public string Method => HealthTexts.Method;
    public string ToJson() => HealthJson.Render(this);
}

public static class HealthTexts
{
    public const string Schema = "health/1";
    public const string Method = "rule-count-budgets";
    public const int MaxBytes = 64 * 1024;
    public const int MaxBudget = 100000;
    public const string StatusClear = "clear";
    public const string StatusAttention = "attention";
    public const string StatusCritical = "critical";

    public const string ConfigUnreadableCode = "health.config-unreadable";
    public const string ConfigTooLargeCode = "health.config-too-large";
    public const string ConfigInvalidJsonCode = "health.config-invalid-json";
    public const string ConfigInvalidShapeCode = "health.config-invalid-shape";
    public const string ConfigUnknownKeyCode = "health.config-unknown-key";
    public const string ConfigInvalidFieldCode = "health.config-invalid-field";

    public const string ConfigUnreadable = "The health config file cannot be read.";
    public const string ConfigTooLarge = "The health config file is larger than 64 KiB.";
    public const string ConfigInvalidJson =
        "The health config file is not a valid JSON object. Comments, trailing commas, duplicate keys and nesting deeper than 8 levels are not allowed.";
    public const string ConfigInvalidShape =
        "The health config must be an object with optional 'schema' set to 'health/1', 'maxErrors', 'maxWarnings' and 'maxNotes'.";
    public const string ConfigInvalidField =
        "Health budgets must be whole numbers from 0 to 100000; maxErrors defaults to 0 and maxWarnings/maxNotes are optional.";

    public static string ConfigUnknownKey(string key) => $"The health config file has an unknown key: {key}.";
}

/// <summary>Separate health/1 config. Counts are compared to explicit report budgets; there is no universal score.</summary>
public sealed class HealthConfig
{
    public static HealthConfig Empty { get; } = new(0, null, null);

    public int MaxErrors { get; }
    public int? MaxWarnings { get; }
    public int? MaxNotes { get; }

    private HealthConfig(int maxErrors, int? maxWarnings, int? maxNotes)
    {
        MaxErrors = maxErrors;
        MaxWarnings = maxWarnings;
        MaxNotes = maxNotes;
    }

    public static HealthConfig Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > HealthTexts.MaxBytes || info.LinkTarget is not null
                || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new HealthConfigException(
                    info.Exists && info.Length > HealthTexts.MaxBytes ? HealthTexts.ConfigTooLargeCode : HealthTexts.ConfigUnreadableCode,
                    info.Exists && info.Length > HealthTexts.MaxBytes ? HealthTexts.ConfigTooLarge : HealthTexts.ConfigUnreadable);
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > HealthTexts.MaxBytes)
                throw new HealthConfigException(HealthTexts.ConfigTooLargeCode, HealthTexts.ConfigTooLarge);
            ReadOnlySpan<byte> span = bytes;
            if (span.StartsWith(Encoding.UTF8.Preamble)) span = span[Encoding.UTF8.Preamble.Length..];
            try
            {
                return Parse(new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span));
            }
            catch (DecoderFallbackException)
            {
                throw new HealthConfigException(HealthTexts.ConfigInvalidJsonCode, HealthTexts.ConfigInvalidJson);
            }
        }
        catch (HealthConfigException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new HealthConfigException(HealthTexts.ConfigUnreadableCode, HealthTexts.ConfigUnreadable);
        }
    }

    public static HealthConfig Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > HealthTexts.MaxBytes)
            throw new HealthConfigException(HealthTexts.ConfigTooLargeCode, HealthTexts.ConfigTooLarge);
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
            throw new HealthConfigException(HealthTexts.ConfigInvalidJsonCode, HealthTexts.ConfigInvalidJson);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new HealthConfigException(HealthTexts.ConfigInvalidShapeCode, HealthTexts.ConfigInvalidShape);
            var maxErrors = 0;
            int? maxWarnings = null, maxNotes = null;
            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name)
                {
                    case "schema":
                        if (property.Value.ValueKind != JsonValueKind.String || property.Value.GetString() != HealthTexts.Schema)
                            throw new HealthConfigException(HealthTexts.ConfigInvalidShapeCode, HealthTexts.ConfigInvalidShape);
                        break;
                    case "maxErrors":
                        maxErrors = ReadBudget(property.Value);
                        break;
                    case "maxWarnings":
                        maxWarnings = ReadBudget(property.Value);
                        break;
                    case "maxNotes":
                        maxNotes = ReadBudget(property.Value);
                        break;
                    default:
                        throw new HealthConfigException(HealthTexts.ConfigUnknownKeyCode,
                            HealthTexts.ConfigUnknownKey(property.Name.Length > 64 ? property.Name[..64] : property.Name));
                }
            }
            return new HealthConfig(maxErrors, maxWarnings, maxNotes);
        }
    }

    private static int ReadBudget(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var number)
            || number < 0 || number > HealthTexts.MaxBudget)
            throw new HealthConfigException(HealthTexts.ConfigInvalidFieldCode, HealthTexts.ConfigInvalidField);
        return number;
    }

    public string Canonical()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions
               {
                   Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                   Indented = false,
               }))
        {
            w.WriteStartObject();
            w.WriteNumber("maxErrors", MaxErrors);
            if (MaxWarnings is { } warnings) w.WriteNumber("maxWarnings", warnings); else w.WriteNull("maxWarnings");
            if (MaxNotes is { } notes) w.WriteNumber("maxNotes", notes); else w.WriteNull("maxNotes");
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public string Hash() =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical())));
}

public static class HealthEvaluator
{
    public static HealthSummary Evaluate(AuditResult audit, HealthConfig? config = null)
    {
        ArgumentNullException.ThrowIfNull(audit);
        var healthConfig = config ?? HealthConfig.Empty;
        var summary = audit.Summary;
        var status = healthConfig.MaxErrors >= 0 && summary.ErrorCount > healthConfig.MaxErrors
            ? HealthTexts.StatusCritical
            : (healthConfig.MaxWarnings is { } maxWarnings && summary.WarningCount > maxWarnings)
              || (healthConfig.MaxNotes is { } maxNotes && summary.NoteCount > maxNotes)
                ? HealthTexts.StatusAttention
                : HealthTexts.StatusClear;
        var basis = new List<string>
        {
            $"reported errors {summary.ErrorCount} vs maxErrors {healthConfig.MaxErrors}",
            healthConfig.MaxWarnings is { } mw
                ? $"reported warnings {summary.WarningCount} vs maxWarnings {mw}"
                : $"reported warnings {summary.WarningCount}; maxWarnings not configured",
            healthConfig.MaxNotes is { } mn
                ? $"reported notes {summary.NoteCount} vs maxNotes {mn}"
                : $"reported notes {summary.NoteCount}; maxNotes not configured",
            "Status compares rule finding counts to report budgets; it is not a universal score.",
        };

        var categories = new List<HealthCategoryCount>();
        foreach (var category in new[]
                 {
                     RulesTexts.CategoryStructure, RulesTexts.CategoryDebt,
                     RulesTexts.CategorySecurity, RulesTexts.CategoryPerformance,
                 })
        {
            var reported = audit.Findings.Where(f => f.Category == category).ToList();
            var suppressed = audit.Suppressed.Where(f => f.Category == category).ToList();
            categories.Add(new HealthCategoryCount(
                category,
                reported.Count,
                suppressed.Count,
                reported.Count(f => f.Severity == FindingSeverity.Error),
                reported.Count(f => f.Severity == FindingSeverity.Warning),
                reported.Count(f => f.Severity == FindingSeverity.Note)));
        }

        var rules = ArchitectureRulePack.Rules
            .OrderBy(r => r.Id, StringComparer.Ordinal)
            .Select(r => new HealthRuleCount(
                r.Id,
                r.Category,
                r.Version,
                audit.Findings.Count(f => f.RuleId == r.Id),
                audit.Suppressed.Count(f => f.RuleId == r.Id)))
            .ToArray();

        var requirements = RuleBacklog.Rules
            .OrderBy(r => r.RuleId, StringComparer.Ordinal)
            .Select(r => new HealthRequirement(r.RuleId, r.Category, RulesTexts.RequiresFactsStatus, r.RequiredFacts, r.Reason))
            .ToArray();

        var security = audit.Findings.Count(f => f.Category == RulesTexts.CategorySecurity);
        var performance = audit.Findings.Count(f => f.Category == RulesTexts.CategoryPerformance);
        return new HealthSummary(
            audit.SourceSnapshotId,
            audit.InsightId,
            audit.RulesConfigHash,
            healthConfig.Hash(),
            status,
            basis,
            summary,
            categories,
            rules,
            security,
            performance,
            security + performance,
            requirements,
            new HealthBudget(healthConfig.MaxErrors, healthConfig.MaxWarnings, healthConfig.MaxNotes));
    }
}

public static class HealthJson
{
    private static readonly JsonWriterOptions Pretty = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
    };

    public static string Render(HealthSummary health)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, Pretty))
        {
            w.WriteStartObject();
            WriteProperties(w, health);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    public static void WriteProperties(Utf8JsonWriter w, HealthSummary health)
    {
        w.WriteString("schema", health.Schema);
        w.WriteString("sourceSnapshotId", health.SourceSnapshotId);
        w.WriteString("insightId", health.InsightId);
        w.WriteString("rulesConfigHash", health.RulesConfigHash);
        w.WriteString("healthConfigHash", health.HealthConfigHash);
        w.WriteString("status", health.Status);
        w.WriteString("method", health.Method);
        w.WritePropertyName("basis");
        w.WriteStartArray();
        foreach (var line in health.Basis) w.WriteStringValue(line);
        w.WriteEndArray();
        w.WritePropertyName("summary");
        w.WriteStartObject();
        w.WriteNumber("findingCount", health.Summary.FindingCount);
        w.WriteNumber("reportedCount", health.Summary.ReportedCount);
        w.WriteNumber("suppressedCount", health.Summary.SuppressedCount);
        w.WriteNumber("errorCount", health.Summary.ErrorCount);
        w.WriteNumber("warningCount", health.Summary.WarningCount);
        w.WriteNumber("noteCount", health.Summary.NoteCount);
        w.WriteEndObject();
        w.WritePropertyName("risk");
        w.WriteStartObject();
        w.WriteNumber("securityFindingCount", health.SecurityFindingCount);
        w.WriteNumber("performanceFindingCount", health.PerformanceFindingCount);
        w.WriteNumber("riskFindingCount", health.RiskFindingCount);
        w.WriteEndObject();
        w.WritePropertyName("categories");
        w.WriteStartArray();
        foreach (var category in health.Categories)
        {
            w.WriteStartObject();
            w.WriteString("category", category.Category);
            w.WriteNumber("reported", category.Reported);
            w.WriteNumber("suppressed", category.Suppressed);
            w.WriteNumber("errors", category.Errors);
            w.WriteNumber("warnings", category.Warnings);
            w.WriteNumber("notes", category.Notes);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WritePropertyName("rules");
        w.WriteStartArray();
        foreach (var rule in health.Rules)
        {
            w.WriteStartObject();
            w.WriteString("ruleId", rule.RuleId);
            w.WriteString("category", rule.Category);
            w.WriteString("version", rule.Version);
            w.WriteNumber("reported", rule.Reported);
            w.WriteNumber("suppressed", rule.Suppressed);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WritePropertyName("requiresFacts");
        WriteRequiresFacts(w, health.RequiresFacts);
        w.WritePropertyName("budget");
        w.WriteStartObject();
        w.WriteNumber("maxErrors", health.Budget.MaxErrors);
        if (health.Budget.MaxWarnings is { } mw) w.WriteNumber("maxWarnings", mw); else w.WriteNull("maxWarnings");
        if (health.Budget.MaxNotes is { } mn) w.WriteNumber("maxNotes", mn); else w.WriteNull("maxNotes");
        w.WriteEndObject();
    }

    internal static void WriteRequiresFacts(Utf8JsonWriter w, IReadOnlyList<HealthRequirement> requirements)
    {
        w.WriteStartArray();
        foreach (var requirement in requirements)
        {
            w.WriteStartObject();
            w.WriteString("ruleId", requirement.RuleId);
            w.WriteString("category", requirement.Category);
            w.WriteString("version", RulesTexts.RuleRiskVersion);
            w.WriteString("status", requirement.Status);
            w.WritePropertyName("requiredFacts");
            w.WriteStartArray();
            foreach (var fact in requirement.RequiredFacts) w.WriteStringValue(fact);
            w.WriteEndArray();
            w.WriteString("reason", requirement.Reason);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }
}
