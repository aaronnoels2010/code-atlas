using System.Globalization;
using CodeAtlas.Core;

namespace CodeAtlas.Rules;

/// <summary>All text, codes and rule metadata of the rules layer. Messages never contain absolute paths or raw exception text.</summary>
public static class RulesTexts
{
    public const string AuditSchema = "audit/1";
    public const string RulesSchema = "rules/1";
    public const string BaselineSchema = "baseline/1";

    public const string RulePackId = "codeatlas-architecture";
    public const string RulePackVersion = "1.2.0";
    public const string RuleVersion = "1.0.0";
    public const string RuleDebtVersion = "1.0.0";
    public const string RuleRiskVersion = "1.0.0";
    public const string CategoryStructure = "structure";
    public const string CategoryDebt = "debt";
    public const string CategorySecurity = "security";
    public const string CategoryPerformance = "performance";

    public const string ToolName = "CodeAtlas";
    public const string ToolVersion = "0.1.0";
    public const string SarifSchema = "https://docs.oasis-open.org/sarif/sarif/v2.1.0/cos02/schemas/sarif-schema-2.1.0.json";
    public const string SarifVersion = "2.1.0";
    public const string FingerprintKey = "codeAtlasFindingFingerprint";

    public const string RuleCycleId = "arch.cycle";
    public const string RuleForbiddenId = "arch.forbidden-dependency";
    public const string RuleLayerBypassId = "arch.layer-bypass";
    public const string RuleIsolatedId = "arch.isolated-component";

    public const string RuleUnreferencedId = "debt.unreferenced-candidate";
    public const string RuleUnresolvedLinkId = "debt.unresolved-link";
    public const string RuleHotspotId = "debt.hotspot";
    public const string RuleOwnershipId = "debt.ownership-concentration";

    public const string RuleEndpointInventoryId = "sec.endpoint-inventory-gap";
    public const string RuleSensitiveSinkId = "sec.endpoint-sensitive-sink";
    public const string RuleHighFanInId = "perf.high-fan-in";
    public const string RuleBlockingCallId = "perf.blocking-call";

    public const string RuleCycleName = "Dependency cycle";
    public const string RuleCycleShort = "Modules form a dependency cycle.";
    public const string RuleCycleFull =
        "Reports each strongly connected group of two or more modules that have a cyclic cross-module dependency.";
    public const string RuleCycleRemediation =
        "Break the cycle by removing or reversing one dependency, or introduce a lower-level module that both sides can depend on.";

    public const string RuleForbiddenName = "Forbidden dependency";
    public const string RuleForbiddenShort = "A module depends on a forbidden target module or layer.";
    public const string RuleForbiddenFull =
        "Reports each cross-module dependency pair that matches a forbiddenDependencies entry in the rules config.";
    public const string RuleForbiddenRemediation =
        "Remove the dependency, route it through an allowed layer, or update the forbiddenDependencies policy if the dependency is intended.";

    public const string RuleLayerBypassName = "Layer bypass";
    public const string RuleLayerBypassShort = "A module skips one or more configured layers in a downward dependency.";
    public const string RuleLayerBypassFull =
        "Reports each cross-module dependency that points downward in layerOrder but skips at least one intermediate layer.";
    public const string RuleLayerBypassRemediation =
        "Depend on the next allowed layer instead, or change layerOrder if the direct dependency is part of the intended architecture.";

    public const string RuleIsolatedName = "Isolated component";
    public const string RuleIsolatedShort = "A module has no cross-module dependencies.";
    public const string RuleIsolatedFull =
        "Reports each mapped module that has neither incoming nor outgoing dependency edges to other modules.";
    public const string RuleIsolatedRemediation =
        "Connect the module to the architecture, confirm it is intentionally standalone, or baseline or disable this note for accepted modules.";

    public const string RuleUnreferencedName = "Unreferenced candidate";
    public const string RuleUnreferencedShort = "A node has no incoming reference and is not reachable from a known entry point.";
    public const string RuleUnreferencedFull =
        "Reports each mapped callable, type, field or property that has no incoming reference, is not reachable from a known entry point, and is not excluded as a test, generated or exported node. The finding is a candidate for review, not proof of dead code.";
    public const string RuleUnreferencedRemediation =
        "Verify whether the node is used through reflection, configuration, an external entry point or an export before removing it, or add the matching entry point or export evidence.";
    public const string RuleUnresolvedName = "Unresolved link";
    public const string RuleUnresolvedShort = "A module has unresolved outgoing link evidence.";
    public const string RuleUnresolvedFull =
        "Reports each group of unresolved outgoing edges by source module, target node and edge kind. Unresolved links make candidate findings less certain.";
    public const string RuleUnresolvedRemediation =
        "Resolve the reference or analyzer gap so the graph can prove the link, or baseline the finding when the gap is accepted.";
    public const string RuleHotspotName = "Change hotspot";
    public const string RuleHotspotShort = "A file combines high change frequency with high graph connectivity.";
    public const string RuleHotspotFull =
        "Ranks history files matched to modules by commits times one plus cross-file fan-in and fan-out, and reports each ranked hotspot.";
    public const string RuleHotspotRemediation =
        "Review the hotspot for risky coupling, split responsibilities if useful, and use its local tests and ownership when planning changes.";
    public const string RuleOwnershipName = "Ownership concentration";
    public const string RuleOwnershipShort = "One author made most attributed commits in a module.";
    public const string RuleOwnershipFull =
        "Reports modules where at least two attributed commits exist and the top author made at least 60 percent of them.";
    public const string RuleOwnershipRemediation =
        "Share context and review duties with other maintainers, or baseline the note when single-owner knowledge is accepted.";

    public const string RuleEndpointInventoryName = "Endpoint inventory gap";
    public const string RuleEndpointInventoryShort = "An endpoint has no known handler.";
    public const string RuleEndpointInventoryFull =
        "Reports each non-test, non-generated endpoint that has no incoming exposes edge from a known handler in the graph.";
    public const string RuleEndpointInventoryRemediation =
        "Attach or link the endpoint handler in the analyzer, or register the endpoint as an intentional external entry point.";

    public const string RuleSensitiveSinkName = "Endpoint sensitive sink candidate";
    public const string RuleSensitiveSinkShort = "An endpoint handler reaches a name-matched sensitive external call.";
    public const string RuleSensitiveSinkFull =
        "Reports endpoints whose handler reaches an external call target matching a conservative sensitive-API name list. This is a heuristic name-based candidate, not taint or data-flow proof.";
    public const string RuleSensitiveSinkRemediation =
        "Review the chain to confirm whether untrusted input reaches a privileged operation; add authorization and input validation, or baseline the finding if the call is safe.";

    public const string RuleHighFanInName = "High fan-in";
    public const string RuleHighFanInShort = "A symbol has many distinct dependents.";
    public const string RuleHighFanInFull =
        "Reports callable and type nodes whose distinct incoming callers through calls, references, depends_on, inherits or implements edges meet or exceed the configured thresholds.highFanIn value.";
    public const string RuleHighFanInRemediation =
        "Review the high fan-in symbol as a critical path; add focused tests or split responsibilities when changes would have a wide blast radius.";

    public const string RuleBlockingCallName = "Blocking call candidate";
    public const string RuleBlockingCallShort = "A callable calls a name-matched blocking synchronous API.";
    public const string RuleBlockingCallFull =
        "Reports calls to external targets whose names match blocking synchronous wait or sleep APIs visible in the graph. This is a heuristic candidate, not a runtime measurement.";
    public const string RuleBlockingCallRemediation =
        "Review the call for asynchronous alternatives or a bounded timeout, and verify hot paths with runtime measurements.";

    public const string RequiresFactsStatus = "requires-facts";

    public const int DefaultHighFanIn = 10;
    public const int MinHighFanIn = 2;
    public const int MaxHighFanIn = 1000;

    public const string ConfigUnreadableCode = "rules.config-unreadable";
    public const string ConfigTooLargeCode = "rules.config-too-large";
    public const string ConfigInvalidJsonCode = "rules.config-invalid-json";
    public const string ConfigInvalidShapeCode = "rules.config-invalid-shape";
    public const string ConfigUnknownKeyCode = "rules.config-unknown-key";
    public const string ConfigInvalidFieldCode = "rules.config-invalid-field";
    public const string ConfigInvalidSelectorCode = "rules.config-invalid-selector";
    public const string ConfigDuplicateLayerCode = "rules.config-duplicate-layer";
    public const string ConfigDuplicateDependencyCode = "rules.config-duplicate-dependency";
    public const string ConfigUnknownRuleCode = "rules.config-unknown-rule";
    public const string ConfigDuplicateRuleCode = "rules.config-duplicate-rule";
    public const string ConfigTooManyLayersCode = "rules.config-too-many-layers";
    public const string ConfigTooManyDependenciesCode = "rules.config-too-many-dependencies";
    public const string ConfigTooManyRulesCode = "rules.config-too-many-rules";

    public const string ConfigUnreadable = "The rules config file cannot be read.";
    public const string ConfigTooLarge = "The rules config file is larger than 64 KiB.";
    public const string ConfigInvalidJson =
        "The rules config file is not a valid JSON object. Comments, trailing commas, duplicate keys and nesting deeper than 8 levels are not allowed.";
    public const string ConfigInvalidShape =
        "The rules config must be an object with optional 'schema' set to 'rules/1', 'layerOrder', 'forbiddenDependencies', 'disabledRules' and 'thresholds'.";
    public const string ConfigInvalidThresholdDetail =
        "thresholds must be an object with optional integer 'highFanIn' from 2 to 1000.";
    public const string ConfigInvalidFieldDetail =
        "layerOrder must contain at most 64 non-empty strings without control characters, each at most 128 characters.";
    public const string ConfigInvalidForbiddenDetail =
        "Each forbidden dependency must be an object with non-empty string fields 'from' and 'to' and an optional string 'reason' of at most 500 characters.";
    public const string ConfigInvalidDisabledDetail =
        "disabledRules must contain at most 64 known rule IDs as strings.";
    public const string ConfigTooManyDependencies = "The rules config has more than 1000 forbidden dependencies.";
    public const string ConfigTooManyLayers = "layerOrder has more than 64 entries.";
    public const string ConfigTooManyRules = "disabledRules has more than 64 entries.";

    public const string BaselineUnreadableCode = "rules.baseline-unreadable";
    public const string BaselineTooLargeCode = "rules.baseline-too-large";
    public const string BaselineInvalidJsonCode = "rules.baseline-invalid-json";
    public const string BaselineInvalidShapeCode = "rules.baseline-invalid-shape";
    public const string BaselineUnknownKeyCode = "rules.baseline-unknown-key";
    public const string BaselineInvalidFieldCode = "rules.baseline-invalid-field";
    public const string BaselineDuplicateEntryCode = "rules.baseline-duplicate-entry";
    public const string BaselineTooManyEntriesCode = "rules.baseline-too-many-entries";

    public const string BaselineUnreadable = "The baseline file cannot be read.";
    public const string BaselineTooLarge = "The baseline file is larger than 1 MiB.";
    public const string BaselineInvalidJson =
        "The baseline file is not a valid JSON object. Comments, trailing commas, duplicate keys and nesting deeper than 8 levels are not allowed.";
    public const string BaselineInvalidShape =
        "The baseline must be an object with optional 'schema' set to 'baseline/1' and a 'suppressed' array of {ruleId, fingerprint} objects.";
    public const string BaselineInvalidEntry =
        "Each suppressed entry must have a non-empty ruleId without control characters and a lowercase 64-character SHA-256 fingerprint.";
    public const string BaselineTooManyEntries = "The baseline has more than 100000 suppressed entries.";

    public static string Severity(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Error => "error",
        FindingSeverity.Warning => "warning",
        _ => "note",
    };

    public static string ConfidenceText(Confidence confidence) => confidence switch
    {
        Confidence.Exact => "exact",
        Confidence.Heuristic => "heuristic",
        _ => "unresolved",
    };

    public static string ConfigUnknownKey(string key) => $"The rules config file has an unknown key: {key}.";
    public static string ConfigUnknownModuleKey(string key) => $"A forbidden dependency has an unknown key: {key}.";
    public static string ConfigInvalidField(string detail) => $"The rules config has an invalid field: {detail}";
    public static string ConfigInvalidSelector(string field) => $"Field '{field}' must be a non-empty string without control characters, at most 512 characters; 'layer:' must name a non-empty layer.";
    public static string ConfigDuplicateLayer(string layer) => $"Layer '{layer}' appears more than once in layerOrder.";
    public static string ConfigDuplicateDependency(string from, string to) => $"The forbidden dependency '{from}' -> '{to}' appears more than once.";
    public static string ConfigUnknownRule(string id) => $"disabledRules names unknown rule '{id}'.";
    public static string ConfigDuplicateRule(string id) => $"disabledRules names rule '{id}' more than once.";
    public static string ConfigWrongFieldType(string field) => $"Field '{field}' has the wrong JSON type.";

    public static string BaselineUnknownKey(string key) => $"The baseline file has an unknown key: {key}.";
    public static string BaselineUnknownEntryKey(string key) => $"A baseline entry has an unknown key: {key}.";
    public static string BaselineInvalidField(string detail) => $"The baseline has an invalid field: {detail}";
    public static string BaselineDuplicateEntry(string ruleId, string fingerprint) =>
        $"The baseline suppresses '{ruleId}' with fingerprint '{fingerprint}' more than once.";

    public static string CycleMessage(string modules, int dependencyCount, string edgeKinds) =>
        $"Modules {modules} form a dependency cycle across {dependencyCount} dependency pair(s){(edgeKinds.Length == 0 ? "" : $" ({edgeKinds})")}.";

    public static string ForbiddenMessage(string from, string to, int edgeCount, string edgeKinds, string? reason) =>
        $"Module '{from}' depends on '{to}' through {edgeCount} forbidden dependency edge(s){(edgeKinds.Length == 0 ? "" : $" ({edgeKinds})")}.{(reason is null ? "" : $" Reason: {reason}")}";

    public static string LayerBypassMessage(string from, string fromLayer, string to, string toLayer, string skipped, string order) =>
        $"Module '{from}' ({fromLayer}) depends on '{to}' ({toLayer}), bypassing {skipped} in layer order {order}.";

    public static string IsolatedMessage(string module, int nodeCount, int fileCount) =>
        $"Module '{module}' has no cross-module dependencies ({nodeCount} node(s), {fileCount} file(s)).";

    public static string UnreferencedMessage(string name, string nodeId, string module, string reason) =>
        $"Unreferenced candidate '{name}' ({nodeId}) in module '{module}': {reason}";

    public static string UnresolvedLinkMessage(string module, string to, string edgeKind, int edgeCount) =>
        $"Module '{module}' has {edgeCount} unresolved '{edgeKind}' link(s) to '{to}'.";

    public static string HotspotMessage(int rank, string path, string module, int commits, int addedLines, int deletedLines,
        int fanIn, int fanOut, long score) =>
        $"Hotspot #{rank}: file '{path}' in module '{module}' has {commits} commit(s), +{addedLines}/-{deletedLines} lines, fan-in {fanIn}, fan-out {fanOut}, score {score}.";

    public static string OwnershipMessage(string module, string topAuthor, int topCommits, int commits,
        int shareBasisPoints, int authorCount)
    {
        var percent = (shareBasisPoints / 100m).ToString("0.##", CultureInfo.InvariantCulture);
        return $"Ownership of module '{module}' is concentrated: top author '{topAuthor}' made {topCommits} of {commits} commit(s) ({percent}%) across {authorCount} author(s).";
    }

    public static string EndpointInventoryMessage(string name, string nodeId) =>
        $"Endpoint '{name}' ({nodeId}) has no known handler.";

    public static string SensitiveSinkMessage(string endpointName, string endpointId, string targetName, string targetId) =>
        $"Endpoint '{endpointName}' ({endpointId}) reaches sensitive sink candidate '{targetName}' ({targetId}) by name; this is not data-flow proof.";

    public static string HighFanInMessage(string name, string nodeId, string module, int fanIn, int threshold) =>
        $"Symbol '{name}' ({nodeId}) in module '{module}' has fan-in {fanIn}, at or above threshold {threshold}.";

    public static string BlockingCallMessage(string callerName, string callerId, string targetName, string targetId) =>
        $"Callable '{callerName}' ({callerId}) calls blocking API candidate '{targetName}' ({targetId}).";

    public static bool IsSensitiveSink(string targetId)
    {
        var text = targetId.ToLowerInvariant();
        foreach (var marker in SensitiveSinkMarkers)
            if (text.Contains(marker, StringComparison.Ordinal)) return true;
        return false;
    }

    private static readonly string[] SensitiveSinkMarkers =
    [
        "process.start",
        "file.delete",
        "directory.delete",
        "file.writealltext",
        "file.appendalltext",
        "sqlcommand.executenonquery",
        "sqlitecommand.executenonquery",
        "assembly.load",
        "activator.createinstance",
    ];
}
