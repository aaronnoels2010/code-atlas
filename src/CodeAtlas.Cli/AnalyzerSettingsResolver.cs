using CodeAtlas.Core;
using CodeAtlas.Isolation;
using CodeAtlas.Scanner;

namespace CodeAtlas.Cli;

/// <summary>
/// Checks the <c>analyzers</c> section of the repository config against the pipeline, before any scan work.
/// Each configurable analyzer with a section validates it; its canonical JSON replaces the raw value in the config hash and goes into its work order only.
/// </summary>
internal sealed record AnalyzerSettings(
    IReadOnlyList<string> Problems,
    IReadOnlyDictionary<string, string> Canonical,
    IReadOnlyList<string> UnknownIds)
{
    internal const int MaxProblemsPerAnalyzer = 20, MaxProblemLength = 300;

    public static AnalyzerSettings None { get; } = new([], new Dictionary<string, string>(), []);

    /// <summary>The analyzer behind an isolation wrapper, because the host checks the settings (the child only receives them).</summary>
    private static IAnalyzer Unwrap(IAnalyzer analyzer) => analyzer is ProcessAnalyzer p ? p.Inner : analyzer;

    public static string? KeyOf(IAnalyzer analyzer) => Unwrap(analyzer) is IConfigurableAnalyzer c ? c.SettingsKey : null;

    public static AnalyzerSettings Resolve(RepoConfig? config, IReadOnlyList<IAnalyzer> analyzers)
    {
        if (config is null || config.Analyzers.Count == 0) return None;
        var problems = new List<string>();
        var canonical = new Dictionary<string, string>(StringComparer.Ordinal);
        var configurable = analyzers.Select(Unwrap).OfType<IConfigurableAnalyzer>()
            .GroupBy(a => a.SettingsKey, StringComparer.Ordinal).Select(g => g.First())
            .OrderBy(a => a.SettingsKey, StringComparer.Ordinal);
        foreach (var analyzer in configurable)
        {
            if (!config.Analyzers.TryGetValue(analyzer.SettingsKey, out var raw)) continue;
            var messages = Check(analyzer, raw, out var ok);
            if (ok is not null) canonical[analyzer.SettingsKey] = ok;
            else problems.AddRange(Report(analyzer.SettingsKey, messages));
        }
        var unknown = config.Analyzers.Keys.Where(id => !configurable.Any(a => a.SettingsKey == id)).Order(StringComparer.Ordinal).ToList();
        return new AnalyzerSettings(problems, canonical, unknown);
    }

    private static IReadOnlyList<string> Check(IConfigurableAnalyzer analyzer, string raw, out string? canonical)
    {
        canonical = null;
        try
        {
            var check = analyzer.CheckSettings(raw);
            if (check is { IsOk: true, CanonicalJson: { } json }) { canonical = json; return []; }
            return check?.ProblemMessages ?? [];
        }
        catch (Exception)
        {
            // An analyzer defect must not crash the scan and its exception text must not reach the user.
            return [CliTexts.SettingsCheckFailed];
        }
    }

    private static IEnumerable<string> Report(string id, IReadOnlyList<string> messages)
    {
        if (messages.Count == 0) messages = [CliTexts.SettingsRejected];
        foreach (var m in messages.Take(MaxProblemsPerAnalyzer)) yield return CliTexts.SettingsProblem(id, Clean(m));
        if (messages.Count > MaxProblemsPerAnalyzer) yield return CliTexts.SettingsProblem(id, CliTexts.SettingsProblemsMore(messages.Count - MaxProblemsPerAnalyzer));
    }

    /// <summary>One line, no control characters, bounded, no split surrogate pair.</summary>
    private static string Clean(string? message)
    {
        var text = new string((message ?? "").Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Trim();
        if (text.Length > MaxProblemLength)
        {
            var cut = MaxProblemLength;
            if (char.IsHighSurrogate(text[cut - 1])) cut--;
            text = text[..cut];
        }
        return text.Length == 0 ? CliTexts.SettingsRejected : text;
    }

    /// <summary>The config with the analyzers' canonical JSON in place of the raw values. This is what enters the hash.</summary>
    public RepoConfig? ApplyTo(RepoConfig? config)
    {
        if (config is null || Canonical.Count == 0) return config;
        var merged = config.Analyzers.ToDictionary(kv => kv.Key, kv => Canonical.GetValueOrDefault(kv.Key, kv.Value), StringComparer.Ordinal);
        return config with { AnalyzerSettings = merged };
    }

    /// <summary>The order for one analyzer: only its own settings, or none.</summary>
    public WorkOrder OrderFor(IAnalyzer analyzer, WorkOrder order) =>
        KeyOf(analyzer) is { } key && Canonical.TryGetValue(key, out var json)
            ? order with { Settings = new Dictionary<string, string>(StringComparer.Ordinal) { [key] = json } }
            : order;
}
