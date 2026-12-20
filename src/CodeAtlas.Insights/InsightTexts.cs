namespace CodeAtlas.Insights;

/// <summary>Diagnostic codes and message text of the insights layer. Messages never contain absolute paths or raw exception text.</summary>
public static class InsightTexts
{
    public const string Schema = "insights/1";
    public const string Builder = "codeatlas-insights";
    public const string BuilderVersion = "0.4.0";

    public const string LayerUnclassified = "unclassified";
    public const string LayerTest = "test";

    public const string CodeNodeUnmapped = "insight.node-unmapped";
    public const string CodeNodeMultipleOwners = "insight.node-multiple-owners";
    public const string CodeModuleAmbiguous = "insight.module-ambiguous";
    public const string CodeReachabilityTruncated = "insight.reachability-truncated";
    public const string CodeHotspotsTruncated = "insight.hotspots-truncated";

    public const string ReachabilityTruncated = "Reachability stopped at the visited-node limit; unreferenced candidates use unresolved confidence.";
    public const string HotspotsTruncated = "The hotspot ranking was truncated at 100 files.";

    public const string ConfigUnreadableCode = "insight.config-unreadable";
    public const string ConfigTooLargeCode = "insight.config-too-large";
    public const string ConfigInvalidJsonCode = "insight.config-invalid-json";
    public const string ConfigInvalidShapeCode = "insight.config-invalid-shape";
    public const string ConfigInvalidModuleCode = "insight.config-invalid-module";
    public const string ConfigInvalidFieldCode = "insight.config-invalid-field";
    public const string ConfigUnknownKeyCode = "insight.config-unknown-key";
    public const string ConfigDuplicateModuleCode = "insight.config-duplicate-module";
    public const string ConfigDuplicateSelectorCode = "insight.config-duplicate-selector";
    public const string ConfigTooManyModulesCode = "insight.config-too-many-modules";

    public const string ConfigUnreadable = "The analysis config file cannot be read.";
    public const string ConfigTooLarge = "The analysis config file is larger than 64 KiB.";
    public const string ConfigInvalidJson = "The analysis config file is not a valid JSON object. Comments, trailing commas, duplicate keys and nesting deeper than 8 levels are not allowed.";
    public const string ConfigInvalidShape = "The analysis config must be an object with a 'modules' array and optional 'schema' set to 'analysis/1'.";
    public const string ConfigTooManyModules = "The analysis config has more than 200 modules.";
    public const string ConfigInvalidModule = "The 'modules' array must contain JSON objects only.";
    public const string ConfigInvalidField = "The analysis config has an invalid field value.";
    public const string ConfigInvalidId = "A module id must start with an ASCII letter or digit and contain only ASCII letters, digits, '.', '_' and '-', at most 128 characters.";
    public const string ConfigInvalidName = "A module name must be a non-empty string without control characters, at most 200 characters.";
    public const string ConfigInvalidLayer = "A module layer must be a non-empty string without control characters, at most 128 characters.";
    public const string ConfigInvalidPath = "A path selector must be a non-empty normalized repo-relative path without a leading '/', backslashes, empty segments, '.' or '..'.";
    public const string ConfigInvalidProject = "A project selector must be a non-empty string without control characters, at most 512 characters.";
    public const string ConfigInvalidNamespace = "A namespace selector must be a non-empty dotted name without control characters or empty segments, at most 512 characters.";
    public const string ConfigInvalidList = "A selector list must be an array of at most 1000 strings.";

    public const string ConfigSchema = "Unsupported analysis config schema. Expected 'analysis/1'.";

    public static string ConfigInvalidFieldFor(string field) => $"Field '{field}' has an invalid value.";
    public static string ConfigUnknownKey(string key) => $"The analysis config file has an unknown key: {key}.";
    public static string ConfigUnknownModuleKey(string key) => $"An analysis module has an unknown key: {key}.";
    public static string ConfigDuplicateModule(string id) => $"The analysis config defines module '{id}' more than once.";
    public static string ConfigDuplicateSelector(string selector, string firstModule, string secondModule) =>
        $"The selector '{selector}' is used by both module '{firstModule}' and module '{secondModule}'.";
    public static string ConfigRequiredField(string field, int moduleIndex) => $"Module {moduleIndex} is missing required field '{field}'.";
    public static string ConfigWrongFieldType(string field, int moduleIndex) => $"Module {moduleIndex} field '{field}' has the wrong JSON type.";
    public static string ConfigListTooLong(string field, int moduleIndex) => $"Module {moduleIndex} field '{field}' has more than 1000 entries.";
    public static string ModuleAmbiguous(string nodeId, string modules) =>
        $"Node '{nodeId}' matches more than one configured project module ({modules}); the first module id was used.";
    public const string UnreferencedReason = "No incoming reference; not reachable from a known entry point and not test, generated or exported.";
    public const string UnreferencedUnresolvedReason = "No incoming reference; not reached from a known entry point, but missing or unresolved facts mean it may still be used.";

    public static string NodeUnmapped(string nodeId) => $"Node '{nodeId}' matches no module.";
    public static string NodeMultipleOwners(string nodeId, int count) =>
        $"Node '{nodeId}' is contained by {count} projects; the first project id was used.";
}
