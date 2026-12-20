namespace CodeAtlas.Rules;

/// <summary>The built-in deterministic architecture and debt rule pack. Rules are versioned data; evaluators live in RuleEngine.</summary>
public static class ArchitectureRulePack
{
    public static IReadOnlyList<RuleDefinition> Rules { get; } =
    [
        new(RulesTexts.RuleCycleId, RulesTexts.RuleVersion, RulesTexts.CategoryStructure, FindingSeverity.Error,
            RulesTexts.RuleCycleName, RulesTexts.RuleCycleShort, RulesTexts.RuleCycleFull, RulesTexts.RuleCycleRemediation),
        new(RulesTexts.RuleForbiddenId, RulesTexts.RuleVersion, RulesTexts.CategoryStructure, FindingSeverity.Error,
            RulesTexts.RuleForbiddenName, RulesTexts.RuleForbiddenShort, RulesTexts.RuleForbiddenFull, RulesTexts.RuleForbiddenRemediation),
        new(RulesTexts.RuleIsolatedId, RulesTexts.RuleVersion, RulesTexts.CategoryStructure, FindingSeverity.Note,
            RulesTexts.RuleIsolatedName, RulesTexts.RuleIsolatedShort, RulesTexts.RuleIsolatedFull, RulesTexts.RuleIsolatedRemediation),
        new(RulesTexts.RuleLayerBypassId, RulesTexts.RuleVersion, RulesTexts.CategoryStructure, FindingSeverity.Warning,
            RulesTexts.RuleLayerBypassName, RulesTexts.RuleLayerBypassShort, RulesTexts.RuleLayerBypassFull, RulesTexts.RuleLayerBypassRemediation),
        new(RulesTexts.RuleUnreferencedId, RulesTexts.RuleDebtVersion, RulesTexts.CategoryDebt, FindingSeverity.Warning,
            RulesTexts.RuleUnreferencedName, RulesTexts.RuleUnreferencedShort, RulesTexts.RuleUnreferencedFull, RulesTexts.RuleUnreferencedRemediation),
        new(RulesTexts.RuleUnresolvedLinkId, RulesTexts.RuleDebtVersion, RulesTexts.CategoryDebt, FindingSeverity.Warning,
            RulesTexts.RuleUnresolvedName, RulesTexts.RuleUnresolvedShort, RulesTexts.RuleUnresolvedFull, RulesTexts.RuleUnresolvedRemediation),
        new(RulesTexts.RuleHotspotId, RulesTexts.RuleDebtVersion, RulesTexts.CategoryDebt, FindingSeverity.Note,
            RulesTexts.RuleHotspotName, RulesTexts.RuleHotspotShort, RulesTexts.RuleHotspotFull, RulesTexts.RuleHotspotRemediation),
        new(RulesTexts.RuleOwnershipId, RulesTexts.RuleDebtVersion, RulesTexts.CategoryDebt, FindingSeverity.Note,
            RulesTexts.RuleOwnershipName, RulesTexts.RuleOwnershipShort, RulesTexts.RuleOwnershipFull, RulesTexts.RuleOwnershipRemediation),
        new(RulesTexts.RuleEndpointInventoryId, RulesTexts.RuleRiskVersion, RulesTexts.CategorySecurity, FindingSeverity.Warning,
            RulesTexts.RuleEndpointInventoryName, RulesTexts.RuleEndpointInventoryShort, RulesTexts.RuleEndpointInventoryFull, RulesTexts.RuleEndpointInventoryRemediation),
        new(RulesTexts.RuleSensitiveSinkId, RulesTexts.RuleRiskVersion, RulesTexts.CategorySecurity, FindingSeverity.Warning,
            RulesTexts.RuleSensitiveSinkName, RulesTexts.RuleSensitiveSinkShort, RulesTexts.RuleSensitiveSinkFull, RulesTexts.RuleSensitiveSinkRemediation),
        new(RulesTexts.RuleHighFanInId, RulesTexts.RuleRiskVersion, RulesTexts.CategoryPerformance, FindingSeverity.Note,
            RulesTexts.RuleHighFanInName, RulesTexts.RuleHighFanInShort, RulesTexts.RuleHighFanInFull, RulesTexts.RuleHighFanInRemediation),
        new(RulesTexts.RuleBlockingCallId, RulesTexts.RuleRiskVersion, RulesTexts.CategoryPerformance, FindingSeverity.Note,
            RulesTexts.RuleBlockingCallName, RulesTexts.RuleBlockingCallShort, RulesTexts.RuleBlockingCallFull, RulesTexts.RuleBlockingCallRemediation),
    ];

    internal static IReadOnlySet<string> KnownRuleIds { get; } =
        Rules.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);

    internal static RuleDefinition? Find(string id) =>
        Rules.FirstOrDefault(r => r.Id == id);
}
