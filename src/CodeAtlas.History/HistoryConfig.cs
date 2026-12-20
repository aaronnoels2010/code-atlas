using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace CodeAtlas.History;

public sealed class HistoryConfigException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Bounded local history settings. Strict, canonical and independent from the L0 scan config.</summary>
public sealed class HistoryConfig
{
    public const int MaxBytes = 64 * 1024;
    public const int DefaultMaxCommits = 2000;
    public const int MaxCommitsLimit = 100_000;
    public const int DefaultMaxFiles = 50_000;
    public const int MaxFilesLimit = 200_000;
    public const int DefaultTimeoutSeconds = 30;
    public const int MaxTimeoutSeconds = 600;
    public const int MaxBotNames = 100;
    public const int MaxBotNameLength = 128;
    public const string DefaultAuthorMode = "hash";

    private static readonly JsonDocumentOptions Strict = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = false,
        CommentHandling = JsonCommentHandling.Disallow,
        MaxDepth = 8,
    };

    public static HistoryConfig Empty { get; } = new();

    public int MaxCommits { get; init; } = DefaultMaxCommits;
    public int MaxFiles { get; init; } = DefaultMaxFiles;
    public int TimeoutSeconds { get; init; } = DefaultTimeoutSeconds;
    public bool ExcludeBots { get; init; } = true;
    public string AuthorMode { get; init; } = DefaultAuthorMode;
    public IReadOnlyList<string> BotNames { get; init; } = [];

    public static HistoryConfig Parse(string json)
    {
        if (json is null) throw Error(HistoryTexts.ConfigInvalidJsonCode, HistoryTexts.ConfigInvalidJsonMessage);
        byte[] bytes;
        try { bytes = Encoding.UTF8.GetBytes(json); }
        catch (ArgumentException) { throw Error(HistoryTexts.ConfigInvalidJsonCode, HistoryTexts.ConfigInvalidJsonMessage); }
        if (bytes.Length > MaxBytes) throw Error(HistoryTexts.ConfigTooLargeCode, HistoryTexts.ConfigTooLargeMessage);

        JsonDocument doc;
        try { doc = JsonDocument.Parse(bytes, Strict); }
        catch (Exception e) when (e is JsonException or ArgumentException)
        {
            throw Error(HistoryTexts.ConfigInvalidJsonCode, HistoryTexts.ConfigInvalidJsonMessage);
        }
        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw Error(HistoryTexts.ConfigInvalidShapeCode, HistoryTexts.ConfigInvalidShapeMessage);

            foreach (var prop in root.EnumerateObject())
            {
                if (prop.Name is not ("schema" or "maxCommits" or "maxFiles" or "timeoutSeconds" or "excludeBots" or "botNames" or "authorMode"))
                    throw Error(HistoryTexts.ConfigUnknownKeyCode, HistoryTexts.ConfigUnknownKeyMessage(prop.Name));
            }

            if (root.TryGetProperty("schema", out var schema))
            {
                if (schema.ValueKind != JsonValueKind.String || schema.GetString() != HistoryTexts.ConfigSchema)
                    throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage("schema"));
            }

            var maxCommits = IntField(root, "maxCommits", DefaultMaxCommits, 1, MaxCommitsLimit);
            var maxFiles = IntField(root, "maxFiles", DefaultMaxFiles, 1, MaxFilesLimit);
            var timeout = IntField(root, "timeoutSeconds", DefaultTimeoutSeconds, 1, MaxTimeoutSeconds);
            var excludeBots = BoolField(root, "excludeBots", true);
            var authorMode = StringField(root, "authorMode", DefaultAuthorMode, HistoryTexts.AuthorModes);
            var botNames = BotNamesField(root);
            return new HistoryConfig
            {
                MaxCommits = maxCommits,
                MaxFiles = maxFiles,
                TimeoutSeconds = timeout,
                ExcludeBots = excludeBots,
                AuthorMode = authorMode,
                BotNames = botNames,
            };
        }
    }

    public static HistoryConfig Load(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw Error(HistoryTexts.ConfigUnreadableCode, HistoryTexts.ConfigUnreadableMessage);
            if (info.LinkTarget is not null || (info.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
                throw Error(HistoryTexts.ConfigUnreadableCode, HistoryTexts.ConfigUnreadableMessage);
            if (info.Length > MaxBytes) throw Error(HistoryTexts.ConfigTooLargeCode, HistoryTexts.ConfigTooLargeMessage);

            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length > MaxBytes) throw Error(HistoryTexts.ConfigTooLargeCode, HistoryTexts.ConfigTooLargeMessage);
            var start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
            string json;
            try { json = new UTF8Encoding(false, true).GetString(bytes, start, bytes.Length - start); }
            catch (DecoderFallbackException) { throw Error(HistoryTexts.ConfigUnreadableCode, HistoryTexts.ConfigUnreadableMessage); }
            return Parse(json);
        }
        catch (HistoryConfigException) { throw; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or System.Security.SecurityException)
        {
            throw Error(HistoryTexts.ConfigUnreadableCode, HistoryTexts.ConfigUnreadableMessage);
        }
    }

    public string Canonical()
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Indented = false }))
        {
            w.WriteStartObject();
            w.WriteString("schema", HistoryTexts.ConfigSchema);
            w.WriteNumber("maxCommits", MaxCommits);
            w.WriteNumber("maxFiles", MaxFiles);
            w.WriteNumber("timeoutSeconds", TimeoutSeconds);
            w.WriteBoolean("excludeBots", ExcludeBots);
            w.WriteStartArray("botNames");
            foreach (var name in BotNames.OrderBy(n => n, StringComparer.Ordinal)) w.WriteStringValue(name);
            w.WriteEndArray();
            w.WriteString("authorMode", AuthorMode);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    public string Hash() => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Canonical())));

    private static HistoryConfigException Error(string code, string message) => new(code, message);

    private static int IntField(JsonElement root, string name, int fallback, int min, int max)
    {
        if (!root.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var n) || n < min || n > max)
            throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage(name));
        return n;
    }

    private static bool BoolField(JsonElement root, string name, bool fallback)
    {
        if (!root.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage(name));
        return value.GetBoolean();
    }

    private static string StringField(JsonElement root, string name, string fallback, IReadOnlyCollection<string> allowed)
    {
        if (!root.TryGetProperty(name, out var value)) return fallback;
        if (value.ValueKind != JsonValueKind.String || value.GetString() is not { } text || !allowed.Contains(text, StringComparer.Ordinal))
            throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage(name));
        return text;
    }

    private static IReadOnlyList<string> BotNamesField(JsonElement root)
    {
        if (!root.TryGetProperty("botNames", out var value)) return [];
        if (value.ValueKind != JsonValueKind.Array) throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage("botNames"));
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.String || item.GetString() is not { } text
                || text.Length is 0 or > MaxBotNameLength || text.Any(char.IsControl) || !seen.Add(text))
                throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage("botNames"));
            names.Add(text);
            if (names.Count > MaxBotNames) throw Error(HistoryTexts.ConfigInvalidFieldCode, HistoryTexts.ConfigInvalidFieldMessage("botNames"));
        }
        names.Sort(StringComparer.Ordinal);
        return names;
    }
}
