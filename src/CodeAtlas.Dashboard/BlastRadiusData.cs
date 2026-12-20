using System.Text.Json;
using CodeAtlas.Insights;

namespace CodeAtlas.Dashboard;

/// <summary>Server-built blast-radius panel payload derived from the shared change-impact report.</summary>
internal static class BlastRadiusData
{
    public const int MaxChangedSymbols = 50;
    public const int MaxAffectedSymbols = 100;
    public const int MaxGroups = 50;
    public const int MaxGroupItems = 50;
    public const int MaxGaps = 50;

    public static void Write(Utf8JsonWriter w, ChangeImpactReport? report)
    {
        w.WritePropertyName("blastRadius");
        w.WriteStartObject();
        if (report is null)
        {
            w.WriteBoolean("available", false);
            w.WriteString("schema", ChangeImpactAnalyzer.Schema);
            w.WriteEndObject();
            return;
        }

        var changed = report.ChangedSymbols.Take(MaxChangedSymbols).ToList();
        var affected = report.AffectedSymbols.Take(MaxAffectedSymbols).ToList();
        var files = CapGroups(report.Groups.Files);
        var modules = CapGroups(report.Groups.Modules);
        var endpoints = CapGroups(report.Groups.Endpoints);
        var jobs = CapGroups(report.Groups.Jobs);
        var tests = CapGroups(report.Groups.Tests);
        var gaps = report.UnresolvedGaps.Take(MaxGaps).ToList();

        var capped = report with
        {
            ChangedSymbols = changed,
            AffectedSymbols = affected,
            Groups = new ChangeImpactGroups(files, modules, endpoints, jobs, tests),
            UnresolvedGaps = gaps,
        };

        w.WriteBoolean("available", true);
        ChangeImpactJson.WriteProperties(w, capped);

        var anyCapped = changed.Count < report.ChangedSymbols.Count
            || affected.Count < report.AffectedSymbols.Count
            || files.Count < report.Groups.Files.Count
            || modules.Count < report.Groups.Modules.Count
            || endpoints.Count < report.Groups.Endpoints.Count
            || jobs.Count < report.Groups.Jobs.Count
            || tests.Count < report.Groups.Tests.Count
            || gaps.Count < report.UnresolvedGaps.Count
            || GroupItemsCapped(report.Groups.Files);

        w.WritePropertyName("caps");
        w.WriteStartObject();
        w.WriteBoolean("truncated", anyCapped);
        WriteCap(w, "changedSymbols", MaxChangedSymbols, report.ChangedSymbols.Count, changed.Count);
        WriteCap(w, "affectedSymbols", MaxAffectedSymbols, report.AffectedSymbols.Count, affected.Count);
        WriteCap(w, "unresolvedGaps", MaxGaps, report.UnresolvedGaps.Count, gaps.Count);
        WriteCap(w, "files", MaxGroups, report.Groups.Files.Count, files.Count);
        WriteCap(w, "modules", MaxGroups, report.Groups.Modules.Count, modules.Count);
        WriteCap(w, "endpoints", MaxGroups, report.Groups.Endpoints.Count, endpoints.Count);
        WriteCap(w, "jobs", MaxGroups, report.Groups.Jobs.Count, jobs.Count);
        WriteCap(w, "tests", MaxGroups, report.Groups.Tests.Count, tests.Count);
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static List<ChangeImpactGroup> CapGroups(IReadOnlyList<ChangeImpactGroup> groups) =>
        groups.Take(MaxGroups)
            .Select(g => g with { Items = g.Items.Take(MaxGroupItems).ToList() })
            .ToList();

    private static bool GroupItemsCapped(IReadOnlyList<ChangeImpactGroup> groups) =>
        groups.Any(g => g.Items.Count > MaxGroupItems);

    private static void WriteCap(Utf8JsonWriter w, string name, int limit, int total, int shown)
    {
        w.WritePropertyName(name);
        w.WriteStartObject();
        w.WriteNumber("limit", limit);
        w.WriteNumber("total", total);
        w.WriteNumber("shown", shown);
        w.WriteBoolean("truncated", shown < total);
        w.WriteEndObject();
    }
}
