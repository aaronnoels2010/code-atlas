using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Dialect;

/// <summary>
/// The parsed, validated section <c>analyzers.cobol</c>: strict parsing, canonical JSON and per-path override resolution.
/// Resolution order for one path: first matching <c>overrides</c> entry, then the global values, then the profile table.
/// KNOWN QUIRK of <see cref="GlobMatcher"/>: <c>**/x</c> does not match a root-level <c>x</c>. Write <c>legacy/**</c> for a folder at the root.
/// </summary>
internal sealed class CobolSettings
{
    public const int MaxBytes = 16 * 1024, MaxArray = 100, MaxString = 256, MaxOverrides = 50, MaxOverridePaths = 20, MaxDepth = 16;

    /// <summary>Entries kept in each resolve cache. When a cache is full, new answers are computed but not stored (never evicted), so a hostile repo cannot grow memory without limit.</summary>
    public const int MaxCacheEntries = 100_000;

    private sealed record FixedLayer(int? Sequence, int? Indicator, int? AreaAEnd, int? TextEnd);

    private sealed record Layer(string? Dialect, string? SourceFormat, FixedLayer? Fixed, int? TabStop, string? DebugLines, bool? CopyReplacing);

    private sealed record Global(Layer Layer, IReadOnlyList<string>? Extensions, IReadOnlyList<string>? CopybookExtensions,
        IReadOnlyList<string>? CopybookPaths, IReadOnlyList<string>? Add, IReadOnlyList<string>? Remove, IReadOnlyList<string>? ExecBlocks);

    private sealed record Entry(IReadOnlyList<string> Paths, IReadOnlyList<GlobMatcher> Matchers, Layer Layer);

    private static readonly string[] SourceFormats = ["auto", "fixed", "free"];
    private static readonly string[] DebugModes = ["code", "comment"];

    private readonly IReadOnlyList<Entry> _entries;
    private readonly HashSet<int> _timedOut = [];
    private readonly object _cacheGate = new();
    private readonly Dictionary<string, int> _dirCache = new(StringComparer.Ordinal);            // directory -> lowest override index matching it or an ancestor
    private readonly Dictionary<string, DialectProfile> _fileCache = new(StringComparer.Ordinal); // path -> resolved profile
    private readonly DialectProfile[] _profiles; // index 0 = global, i + 1 = override i

    private CobolSettings(string canonical, IReadOnlyList<Entry> entries, DialectProfile[] profiles)
    {
        CanonicalJson = canonical;
        _entries = entries;
        _profiles = profiles;
    }

    /// <summary>Compact JSON: keys sorted ordinally, set-like arrays sorted, ordered arrays as given. Only keys that the repo wrote.</summary>
    public string CanonicalJson { get; }

    /// <summary>The settings of an absent section: every value comes from the default profile.</summary>
    public static CobolSettings Empty => EmptyHolder.Value;

    private static class EmptyHolder { public static readonly CobolSettings Value = Parse("{}")!; }

    /// <summary>Extensions of COBOL source files (global value, else the profile's).</summary>
    public IReadOnlyList<string> Extensions => _profiles[0].Extensions;

    public bool IsCobolPath(string repoRelativePath) =>
        Extensions.Any(e => repoRelativePath.EndsWith(e, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The effective profile of one repo-relative path. A pattern matches when it matches the file or any ancestor directory of the path
    /// (<c>.gitignore</c> semantics), so <c>legacy/</c> and <c>legacy</c> cover the files inside. A match timeout counts as no match and is
    /// remembered in <see cref="TimedOutOverrides"/>.
    /// </summary>
    public DialectProfile Resolve(string repoRelativePath)
    {
        // Thread safety: the analyzer resolves on one thread per analysis, but the caches are cheap to guard, so one lock covers them.
        lock (_cacheGate)
        {
            if (_fileCache.TryGetValue(repoRelativePath, out var cached)) return cached;
            var none = _entries.Count;
            var dirMatch = ParentMatch(repoRelativePath);
            var winner = dirMatch;   // the lowest override index whose pattern matches an ancestor directory (none = entries.Count)
            for (var i = 0; i < winner; i++)
                if (EntryMatches(i, repoRelativePath, false)) { winner = i; break; }
            var profile = _profiles[winner == none ? 0 : winner + 1];
            if (_fileCache.Count < MaxCacheEntries) _fileCache[repoRelativePath] = profile;
            return profile;
        }
    }

    /// <summary>Lowest override index matching any proper ancestor directory of <paramref name="path"/> (isDirectory = true); entries.Count when none.</summary>
    private int ParentMatch(string path)
    {
        var none = _entries.Count;
        var slash = path.LastIndexOf('/');
        if (slash <= 0) return none;
        // Walk up to the first cached ancestor (or the root), then fill the chain top-down: each distinct directory costs its patterns once.
        var chain = new List<string>();
        var best = none;
        for (; slash > 0; slash = path.LastIndexOf('/', slash - 1))
        {
            var dir = path[..slash];
            if (_dirCache.TryGetValue(dir, out var known)) { best = known; break; }
            chain.Add(dir);
        }
        for (var k = chain.Count - 1; k >= 0; k--)
        {
            for (var i = 0; i < best; i++)
                if (EntryMatches(i, chain[k], true)) { best = i; break; }
            if (_dirCache.Count < MaxCacheEntries) _dirCache[chain[k]] = best;
        }
        return best;
    }

    private bool EntryMatches(int entry, string path, bool isDirectory)
    {
        foreach (var matcher in _entries[entry].Matchers)
        {
            try { if (Test(matcher, path, isDirectory)) return true; }
            catch (RegexMatchTimeoutException) { lock (_timedOut) _timedOut.Add(entry); }
        }
        return false;
    }

    private bool Test(GlobMatcher matcher, string path, bool isDirectory) =>
        MatchForTest is { } hook ? hook(matcher, path, isDirectory) : matcher.IsMatch(path, isDirectory);

    /// <summary>Test seam, set only by tests: replaces the glob match.</summary>
    internal Func<GlobMatcher, string, bool, bool>? MatchForTest { get; set; }

    /// <summary>Indexes of the overrides whose glob match timed out, ascending. The analyzer reports each one (<see cref="OverrideTimedOutMessage"/>).</summary>
    public IReadOnlyList<int> TimedOutOverrides
    {
        get { lock (_timedOut) return _timedOut.Order().ToArray(); }
    }

    public const string OverrideTimedOutMessage = "A path pattern of overrides[{0}] took too long to match. The override is not applied to the files where this happened.";

    public static bool TryParse(string json, out CobolSettings? settings, out IReadOnlyList<string> problems)
    {
        var list = new List<string>();
        settings = Parse(json, list);
        problems = list;
        return settings is not null;
    }

    private static CobolSettings? Parse(string json, List<string>? problems = null)
    {
        problems ??= [];
        if (Encoding.UTF8.GetByteCount(json) > MaxBytes)
        {
            problems.Add(string.Format(CobolTexts.SettingsTooLarge, MaxBytes));
            return null;
        }
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaxDepth }); }
        catch (JsonException)
        {
            problems.Add(string.Format(CobolTexts.SettingsNotJson, MaxDepth));
            return null;
        }
        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                problems.Add(CobolTexts.SettingsNotObject);
                return null;
            }
            var p = new Problems(problems);
            var global = ReadGlobal(doc.RootElement, p, out var overridesElement);
            var entries = ReadOverrides(overridesElement, p);
            if (!ValidateColumns(global, entries, p) || problems.Count > 0) return null;
            var profiles = new DialectProfile[entries.Count + 1];
            profiles[0] = Build(null, global);
            for (var i = 0; i < entries.Count; i++) profiles[i + 1] = Build(entries[i].Layer, global);
            return new CobolSettings(WriteCanonical(global, entries), entries, profiles);
        }
    }

    private sealed class Problems(List<string> list)
    {
        public void Add(string template, params object[] args) => list.Add(string.Format(template, args));
    }

    // reading

    private static bool KnownKeys(JsonElement obj, string prefix, HashSet<string> allowed, Problems p, out Dictionary<string, JsonElement> values)
    {
        values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var prop in obj.EnumerateObject())
        {
            var key = prefix + prop.Name;
            if (!allowed.Contains(prop.Name)) { p.Add(CobolTexts.SettingsUnknownKey, key); continue; }
            if (!values.TryAdd(prop.Name, prop.Value)) p.Add(CobolTexts.SettingsDuplicateKey, key);
        }
        return true;
    }

    private static string? ReadString(JsonElement e, string key, Problems p, string[]? allowed = null)
    {
        if (e.ValueKind != JsonValueKind.String) { p.Add(CobolTexts.SettingsWrongType, key, CobolTexts.TypeString); return null; }
        var s = e.GetString()!;
        if (s.Length > MaxString) { p.Add(CobolTexts.SettingsStringTooLong, key, MaxString); return null; }
        if (allowed is not null && !allowed.Contains(s, StringComparer.Ordinal))
        {
            p.Add(CobolTexts.SettingsUnknownValue, key, string.Join(", ", allowed));
            return null;
        }
        return s;
    }

    private static int? ReadInt(JsonElement e, string key, int min, int max, Problems p)
    {
        if (e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out var v)) { p.Add(CobolTexts.SettingsOutOfRange, key, min, max); return null; }
        if (v < min || v > max) { p.Add(CobolTexts.SettingsOutOfRange, key, min, max); return null; }
        return v;
    }

    private static bool? ReadBool(JsonElement e, string key, Problems p)
    {
        if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return e.GetBoolean();
        p.Add(CobolTexts.SettingsWrongType, key, CobolTexts.TypeBoolean);
        return null;
    }

    private static List<string>? ReadStrings(JsonElement e, string key, int min, int max, Func<string, bool>? valid, string invalidText, Problems p)
    {
        if (e.ValueKind != JsonValueKind.Array) { p.Add(CobolTexts.SettingsWrongType, key, CobolTexts.TypeArrayOfStrings); return null; }
        if (e.GetArrayLength() > max) { p.Add(CobolTexts.SettingsTooMany, key, max); return null; }
        if (e.GetArrayLength() < min) { p.Add(CobolTexts.SettingsTooFew, key, min); return null; }
        var result = new List<string>();
        var ok = true;
        var i = 0;
        foreach (var item in e.EnumerateArray())
        {
            var s = ReadString(item, key, p);
            if (s is null) { ok = false; break; }
            if (valid is not null && !valid(s)) { p.Add(CobolTexts.SettingsBadValue, $"{key}[{i}]", invalidText); ok = false; break; }
            result.Add(s);
            i++;
        }
        return ok ? result : null;
    }

    private static bool IsExtension(string s, bool allowEmpty)
    {
        if (s.Length == 0) return allowEmpty;
        if (s.Length < 2 || s[0] != '.') return false;
        return s.All(c => !char.IsWhiteSpace(c) && !char.IsControl(c) && c != '/' && c != '\\');
    }

    private static bool IsRepoRelativeFolder(string s)
    {
        if (s.Length == 0 || s[0] == '/' || s[0] == '\\' || s.Contains('\\') || s.Contains(':')) return false;
        if (s.Any(char.IsControl)) return false;
        return !s.Split('/').Any(seg => seg == ".." || seg == ".");
    }

    private static bool IsWord(string s) =>
        s.Length > 0 && char.IsAsciiLetterOrDigit(s[0]) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');

    private static List<string> SortedDistinct(List<string> items, bool upper) =>
        Ord.SortedDistinct(upper ? items.Select(Ord.Upper) : items);

    private static Layer ReadLayer(Dictionary<string, JsonElement> v, string prefix, Problems p)
    {
        string? dialect = null, format = null, debug = null;
        FixedLayer? fixedLayer = null;
        int? tab = null;
        bool? replacing = null;
        if (v.TryGetValue("dialect", out var e))
        {
            dialect = ReadString(e, prefix + "dialect", p);
            if (dialect is not null && !DialectProfiles.TryGet(dialect, out _))
            {
                p.Add(CobolTexts.SettingsUnknownValue, prefix + "dialect", string.Join(", ", DialectProfiles.Names));
                dialect = null;
            }
        }
        if (v.TryGetValue("sourceFormat", out e)) format = ReadString(e, prefix + "sourceFormat", p, SourceFormats);
        if (v.TryGetValue("debugLines", out e)) debug = ReadString(e, prefix + "debugLines", p, DebugModes);
        if (v.TryGetValue("tabStop", out e)) tab = ReadInt(e, prefix + "tabStop", 1, 16, p);
        if (v.TryGetValue("copyReplacing", out e)) replacing = ReadBool(e, prefix + "copyReplacing", p);
        if (v.TryGetValue("fixed", out e)) fixedLayer = ReadFixed(e, prefix + "fixed", p);
        return new Layer(dialect, format, fixedLayer, tab, debug, replacing);
    }

    private static FixedLayer? ReadFixed(JsonElement e, string key, Problems p)
    {
        if (e.ValueKind != JsonValueKind.Object) { p.Add(CobolTexts.SettingsWrongType, key, CobolTexts.TypeObject); return null; }
        KnownKeys(e, key + ".", ["sequenceArea", "indicatorColumn", "areaAEnd", "textEnd"], p, out var v);
        int? seq = null, ind = null, areaA = null, text = null;
        if (v.TryGetValue("sequenceArea", out var x)) seq = ReadInt(x, key + ".sequenceArea", 0, 12, p);
        if (v.TryGetValue("indicatorColumn", out x)) ind = ReadInt(x, key + ".indicatorColumn", 1, 80, p);
        if (v.TryGetValue("areaAEnd", out x)) areaA = ReadInt(x, key + ".areaAEnd", 1, 254, p);
        if (v.TryGetValue("textEnd", out x)) text = ReadInt(x, key + ".textEnd", 2, 255, p);
        return new FixedLayer(seq, ind, areaA, text);
    }

    private static readonly HashSet<string> LayerKeys = ["dialect", "sourceFormat", "fixed", "tabStop", "debugLines", "copyReplacing"];

    private static Global ReadGlobal(JsonElement root, Problems p, out JsonElement? overrides)
    {
        var allowed = new HashSet<string>(LayerKeys, StringComparer.Ordinal)
            { "extensions", "copybookExtensions", "copybookPaths", "reservedWords", "execBlocks", "overrides" };
        KnownKeys(root, "", allowed, p, out var v);
        var layer = ReadLayer(v, "", p);
        List<string>? extensions = null, copyExt = null, copyPaths = null, add = null, remove = null, exec = null;
        if (v.TryGetValue("extensions", out var e)) extensions = ReadStrings(e, "extensions", 0, MaxArray, s => IsExtension(s, false), CobolTexts.ValueExtension, p);
        if (v.TryGetValue("copybookExtensions", out e)) copyExt = ReadStrings(e, "copybookExtensions", 0, MaxArray, s => IsExtension(s, true), CobolTexts.ValueExtension, p);
        if (v.TryGetValue("copybookPaths", out e)) copyPaths = ReadStrings(e, "copybookPaths", 0, MaxArray, IsRepoRelativeFolder, CobolTexts.ValuePath, p);
        if (v.TryGetValue("execBlocks", out e)) exec = ReadStrings(e, "execBlocks", 0, MaxArray, IsWord, CobolTexts.ValueWord, p);
        if (v.TryGetValue("reservedWords", out e))
        {
            if (e.ValueKind != JsonValueKind.Object) p.Add(CobolTexts.SettingsWrongType, "reservedWords", CobolTexts.TypeObject);
            else
            {
                KnownKeys(e, "reservedWords.", ["add", "remove"], p, out var rw);
                if (rw.TryGetValue("add", out var a)) add = ReadStrings(a, "reservedWords.add", 0, MaxArray, IsWord, CobolTexts.ValueWord, p);
                if (rw.TryGetValue("remove", out a)) remove = ReadStrings(a, "reservedWords.remove", 0, MaxArray, IsWord, CobolTexts.ValueWord, p);
            }
        }
        overrides = v.TryGetValue("overrides", out var o) ? o : null;
        return new Global(layer,
            extensions is null ? null : SortedDistinct(extensions, false),
            copyExt, copyPaths,
            add is null ? null : SortedDistinct(add, true),
            remove is null ? null : SortedDistinct(remove, true),
            exec is null ? null : SortedDistinct(exec, true));
    }

    private static List<Entry> ReadOverrides(JsonElement? element, Problems p)
    {
        var entries = new List<Entry>();
        if (element is not { } e) return entries;
        if (e.ValueKind != JsonValueKind.Array) { p.Add(CobolTexts.SettingsWrongType, "overrides", CobolTexts.TypeArrayOfObjects); return entries; }
        if (e.GetArrayLength() > MaxOverrides) { p.Add(CobolTexts.SettingsTooMany, "overrides", MaxOverrides); return entries; }
        var i = 0;
        foreach (var item in e.EnumerateArray())
        {
            var prefix = $"overrides[{i}]";
            i++;
            if (item.ValueKind != JsonValueKind.Object) { p.Add(CobolTexts.SettingsWrongType, prefix, CobolTexts.TypeObject); continue; }
            var allowed = new HashSet<string>(LayerKeys, StringComparer.Ordinal) { "paths" };
            KnownKeys(item, prefix + ".", allowed, p, out var v);
            var layer = ReadLayer(v, prefix + ".", p);
            if (!v.TryGetValue("paths", out var pathsElement)) { p.Add(CobolTexts.SettingsTooFew, prefix + ".paths", 1); continue; }
            var paths = ReadStrings(pathsElement, prefix + ".paths", 1, MaxOverridePaths, null, "", p);
            if (paths is null) continue;
            var sorted = SortedDistinct(paths, false);
            var matchers = new List<GlobMatcher>();
            var ok = true;
            for (var k = 0; k < sorted.Count; k++)
            {
                if (GlobMatcher.TryCompile(sorted[k], out var m, out _)) matchers.Add(m!);
                else { p.Add(CobolTexts.SettingsBadGlob, $"{prefix}.paths[{paths.IndexOf(sorted[k])}]"); ok = false; }
            }
            if (ok) entries.Add(new Entry(sorted, matchers, layer));
        }
        return entries;
    }

    // validation of the effective columns

    private static bool ValidateColumns(Global global, List<Entry> entries, Problems p)
    {
        var ok = Check(null, global, "fixed", p);
        for (var i = 0; i < entries.Count; i++) ok &= Check(entries[i].Layer, global, $"overrides[{i}].fixed", p);
        return ok;
    }

    private static bool Check(Layer? entry, Global global, string key, Problems p)
    {
        var c = Columns(entry, global);
        if (c.SequenceArea < c.IndicatorColumn && c.IndicatorColumn <= c.AreaAEnd && c.AreaAEnd < c.TextEnd) return true;
        p.Add(CobolTexts.SettingsColumnOrder, key);
        return false;
    }

    private static FixedColumns Columns(Layer? entry, Global global)
    {
        var profile = DialectProfiles.Get(entry?.Dialect ?? global.Layer.Dialect ?? DialectProfiles.IbmEnterprise);
        return new FixedColumns(
            entry?.Fixed?.Sequence ?? global.Layer.Fixed?.Sequence ?? profile.Fixed.SequenceArea,
            entry?.Fixed?.Indicator ?? global.Layer.Fixed?.Indicator ?? profile.Fixed.IndicatorColumn,
            entry?.Fixed?.AreaAEnd ?? global.Layer.Fixed?.AreaAEnd ?? profile.Fixed.AreaAEnd,
            entry?.Fixed?.TextEnd ?? global.Layer.Fixed?.TextEnd ?? profile.Fixed.TextEnd);
    }

    private static DialectProfile Build(Layer? entry, Global g)
    {
        var profile = DialectProfiles.Get(entry?.Dialect ?? g.Layer.Dialect ?? DialectProfiles.IbmEnterprise);
        return profile with
        {
            SourceFormat = entry?.SourceFormat ?? g.Layer.SourceFormat ?? profile.SourceFormat,
            Fixed = Columns(entry, g),
            TabStop = entry?.TabStop ?? g.Layer.TabStop ?? profile.TabStop,
            DebugLines = entry?.DebugLines ?? g.Layer.DebugLines ?? profile.DebugLines,
            CopyReplacing = entry?.CopyReplacing ?? g.Layer.CopyReplacing ?? profile.CopyReplacing,
            Extensions = g.Extensions ?? profile.Extensions,
            CopybookExtensions = g.CopybookExtensions ?? profile.CopybookExtensions,
            CopybookPaths = g.CopybookPaths ?? profile.CopybookPaths,
            ExecBlocks = g.ExecBlocks ?? profile.ExecBlocks,
            ReservedWords = g.Add is null && g.Remove is null
                ? profile.ReservedWords
                : new ReservedWordChanges(g.Add ?? profile.ReservedWords.Add, g.Remove ?? profile.ReservedWords.Remove),
        };
    }

    // canonical writer: every object writes its keys in ordinal order

    private static string WriteCanonical(Global g, List<Entry> entries)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            WriteOptionalBool(w, "copyReplacing", g.Layer.CopyReplacing);
            WriteOptionalStrings(w, "copybookExtensions", g.CopybookExtensions);
            WriteOptionalStrings(w, "copybookPaths", g.CopybookPaths);
            WriteOptionalString(w, "debugLines", g.Layer.DebugLines);
            WriteOptionalString(w, "dialect", g.Layer.Dialect);
            WriteOptionalStrings(w, "execBlocks", g.ExecBlocks);
            WriteOptionalStrings(w, "extensions", g.Extensions);
            WriteFixed(w, g.Layer.Fixed);
            if (entries.Count > 0)
            {
                w.WriteStartArray("overrides");
                foreach (var entry in entries)
                {
                    w.WriteStartObject();
                    WriteOptionalBool(w, "copyReplacing", entry.Layer.CopyReplacing);
                    WriteOptionalString(w, "debugLines", entry.Layer.DebugLines);
                    WriteOptionalString(w, "dialect", entry.Layer.Dialect);
                    WriteFixed(w, entry.Layer.Fixed);
                    WriteOptionalStrings(w, "paths", entry.Paths);
                    WriteOptionalString(w, "sourceFormat", entry.Layer.SourceFormat);
                    WriteOptionalInt(w, "tabStop", entry.Layer.TabStop);
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            }
            if (g.Add is not null || g.Remove is not null)
            {
                w.WriteStartObject("reservedWords");
                WriteOptionalStrings(w, "add", g.Add);
                WriteOptionalStrings(w, "remove", g.Remove);
                w.WriteEndObject();
            }
            WriteOptionalString(w, "sourceFormat", g.Layer.SourceFormat);
            WriteOptionalInt(w, "tabStop", g.Layer.TabStop);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static void WriteFixed(Utf8JsonWriter w, FixedLayer? f)
    {
        if (f is null) return;
        w.WriteStartObject("fixed");
        WriteOptionalInt(w, "areaAEnd", f.AreaAEnd);
        WriteOptionalInt(w, "indicatorColumn", f.Indicator);
        WriteOptionalInt(w, "sequenceArea", f.Sequence);
        WriteOptionalInt(w, "textEnd", f.TextEnd);
        w.WriteEndObject();
    }

    private static void WriteOptionalString(Utf8JsonWriter w, string key, string? v) { if (v is not null) w.WriteString(key, v); }
    private static void WriteOptionalInt(Utf8JsonWriter w, string key, int? v) { if (v is { } n) w.WriteNumber(key, n); }
    private static void WriteOptionalBool(Utf8JsonWriter w, string key, bool? v) { if (v is { } b) w.WriteBoolean(key, b); }
    private static void WriteOptionalStrings(Utf8JsonWriter w, string key, IReadOnlyList<string>? v)
    {
        if (v is null) return;
        w.WriteStartArray(key);
        foreach (var s in v) w.WriteStringValue(s);
        w.WriteEndArray();
    }
}
