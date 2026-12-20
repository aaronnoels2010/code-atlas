namespace CodeAtlas.Rules;

/// <summary>A rule that is intentionally not evaluated yet because the required graph facts do not exist.</summary>
public sealed record RequiresFactsRule(
    string RuleId,
    string Version,
    string Category,
    IReadOnlyList<string> RequiredFacts,
    string Reason);

/// <summary>Explicit requires-facts backlog for rules that must not guess from incomplete facts.</summary>
public static class RuleBacklog
{
    public static IReadOnlyList<RequiresFactsRule> Rules { get; } =
    [
        new("sec.taint-data-flow", RulesTexts.RuleRiskVersion, RulesTexts.CategorySecurity,
            ["data-flow", "source-sink-taint"],
            "Requires data-flow and source/sink taint facts that the current analyzers do not extract."),
        new("sec.auth-bypass", RulesTexts.RuleRiskVersion, RulesTexts.CategorySecurity,
            ["authorization-policy", "route-auth-facts"],
            "Requires authorization policy and route/auth facts that the current graph does not model."),
        new("perf.n-plus-one", RulesTexts.RuleRiskVersion, RulesTexts.CategoryPerformance,
            ["datastore-query-facts", "runtime-call-log"],
            "Requires datastore query facts or runtime call logs that the current graph does not model."),
        new("perf.runtime-blocking", RulesTexts.RuleRiskVersion, RulesTexts.CategoryPerformance,
            ["runtime-timing", "thread-block-facts"],
            "Requires runtime timing or thread-block facts; the shipped blocking-call rule is a static name-based candidate only."),
    ];

    public static RequiresFactsRule? Find(string ruleId) =>
        Rules.FirstOrDefault(r => r.RuleId == ruleId);
}
