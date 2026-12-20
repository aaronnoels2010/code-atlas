namespace CodeAtlas.Rules;

public sealed record BaselineEntry(string RuleId, string Fingerprint);

/// <summary>
/// Separate baseline/1 suppression list. Entries match an exact rule ID and finding fingerprint,
/// so accepting one finding never suppresses another rule, module pair or changed fingerprint.
/// </summary>
public sealed class Baseline
{
    public const int MaxBytes = 1024 * 1024;
    public const int MaxEntries = 100000;
    private const int MaxRuleIdLength = 128;
    private readonly HashSet<(string RuleId, string Fingerprint)> _entries;

    public static Baseline Empty { get; } = new(Array.Empty<BaselineEntry>());

    public IReadOnlyList<BaselineEntry> Suppressed { get; }

    private Baseline(IReadOnlyList<BaselineEntry> entries)
    {
        Suppressed = entries;
        _entries = entries.Select(e => (e.RuleId, e.Fingerprint)).ToHashSet();
    }

    public bool Suppresses(Finding finding) => _entries.Contains((finding.RuleId, finding.Fingerprint));

    public static Baseline Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length > MaxBytes || info.LinkTarget is not null || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new BaselineException(
                    info.Exists && info.Length > MaxBytes ? RulesTexts.BaselineTooLargeCode : RulesTexts.BaselineUnreadableCode,
                    info.Exists && info.Length > MaxBytes ? RulesTexts.BaselineTooLarge : RulesTexts.BaselineUnreadable);
            var bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxBytes)
                throw new BaselineException(RulesTexts.BaselineTooLargeCode, RulesTexts.BaselineTooLarge);
            ReadOnlySpan<byte> span = bytes;
            if (span.StartsWith(System.Text.Encoding.UTF8.Preamble)) span = span[System.Text.Encoding.UTF8.Preamble.Length..];
            try
            {
                return Parse(new System.Text.UTF8Encoding(false, throwOnInvalidBytes: true).GetString(span));
            }
            catch (System.Text.DecoderFallbackException)
            {
                throw new BaselineException(RulesTexts.BaselineInvalidJsonCode, RulesTexts.BaselineInvalidJson);
            }
        }
        catch (BaselineException)
        {
            throw;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new BaselineException(RulesTexts.BaselineUnreadableCode, RulesTexts.BaselineUnreadable);
        }
    }

    public static Baseline Parse(string json)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new BaselineException(RulesTexts.BaselineTooLargeCode, RulesTexts.BaselineTooLarge);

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
            throw new BaselineException(RulesTexts.BaselineInvalidJsonCode, RulesTexts.BaselineInvalidJson);
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
                throw new BaselineException(RulesTexts.BaselineInvalidShapeCode, RulesTexts.BaselineInvalidShape);
            System.Text.Json.JsonElement? suppressedElement = null;
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name == "schema")
                {
                    if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String
                        || property.Value.GetString() != RulesTexts.BaselineSchema)
                        throw new BaselineException(RulesTexts.BaselineInvalidShapeCode, RulesTexts.BaselineInvalidShape);
                }
                else if (property.Name == "suppressed")
                {
                    suppressedElement = property.Value;
                }
                else
                {
                    throw new BaselineException(RulesTexts.BaselineUnknownKeyCode, RulesTexts.BaselineUnknownKey(Shown(property.Name)));
                }
            }
            if (suppressedElement is not { ValueKind: System.Text.Json.JsonValueKind.Array } array)
                throw new BaselineException(RulesTexts.BaselineInvalidShapeCode, RulesTexts.BaselineInvalidShape);
            if (array.GetArrayLength() > MaxEntries)
                throw new BaselineException(RulesTexts.BaselineTooManyEntriesCode, RulesTexts.BaselineTooManyEntries);
            var entries = new List<BaselineEntry>();
            var seen = new HashSet<(string RuleId, string Fingerprint)>();
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != System.Text.Json.JsonValueKind.Object)
                    throw new BaselineException(RulesTexts.BaselineInvalidFieldCode, RulesTexts.BaselineInvalidEntry);
                string? ruleId = null, fingerprint = null;
                foreach (var property in item.EnumerateObject())
                {
                    switch (property.Name)
                    {
                        case "ruleId":
                            if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String)
                                throw new BaselineException(RulesTexts.BaselineInvalidFieldCode, RulesTexts.BaselineInvalidEntry);
                            ruleId = property.Value.GetString()!;
                            break;
                        case "fingerprint":
                            if (property.Value.ValueKind != System.Text.Json.JsonValueKind.String)
                                throw new BaselineException(RulesTexts.BaselineInvalidFieldCode, RulesTexts.BaselineInvalidEntry);
                            fingerprint = property.Value.GetString()!;
                            break;
                        default:
                            throw new BaselineException(RulesTexts.BaselineInvalidFieldCode, RulesTexts.BaselineUnknownEntryKey(Shown(property.Name)));
                    }
                }
                if (ruleId is null || fingerprint is null
                    || ruleId.Length == 0 || ruleId.Length > MaxRuleIdLength || ruleId.Any(char.IsControl)
                    || fingerprint.Length != 64 || !fingerprint.All(IsLowerHex))
                    throw new BaselineException(RulesTexts.BaselineInvalidFieldCode, RulesTexts.BaselineInvalidEntry);
                if (!seen.Add((ruleId, fingerprint)))
                    throw new BaselineException(RulesTexts.BaselineDuplicateEntryCode, RulesTexts.BaselineDuplicateEntry(ruleId, fingerprint));
                entries.Add(new BaselineEntry(ruleId, fingerprint));
            }
            entries.Sort((a, b) =>
            {
                var c = string.CompareOrdinal(a.RuleId, b.RuleId);
                return c != 0 ? c : string.CompareOrdinal(a.Fingerprint, b.Fingerprint);
            });
            return new Baseline(Array.AsReadOnly(entries.ToArray()));
        }
    }

    private static bool IsLowerHex(char c) => c is >= '0' and <= '9' or >= 'a' and <= 'f';

    private static string Shown(string text)
    {
        var trimmed = text.Length > 64 ? text[..64] : text;
        return new string(trimmed.Select(c => char.IsControl(c) ? '?' : c).ToArray());
    }
}
