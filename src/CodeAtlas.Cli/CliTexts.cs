using CodeAtlas.Scanner;

namespace CodeAtlas.Cli;

/// <summary>All text the CLI shows to a user.</summary>
public static class CliTexts
{
    public const string ScannerVersion = "0.1.0";
    public const string ScannerKey = "scanner";

    /// <summary>Fixed description of the phase 2 scan options. The SHA-256 of this string is the snapshot config hash.</summary>
    public const string CanonicalOptions = "phase2;ignore=bin,obj,node_modules,.git,.vs;gitignore=basic;analyzers=csharp-roslyn,webforms-markup,js-http-stub;linkers=http-routes";

    public static string ConfigInvalid(string code, string message) => $"Invalid {RepoConfig.FileName}: {code} {message}";

    public const string SettingsCheckFailed = "the analyzer could not check its settings.";
    public const string SettingsRejected = "the analyzer rejected its settings.";
    public static string SettingsProblem(string id, string problem) => $"analyzers.{id}: {problem}";
    public static string SettingsProblemsMore(int count) => $"{count} more problems are not shown.";
    public const string UnknownAnalyzerCode = "scan.config-unknown-analyzer";
    public static string UnknownAnalyzer(string id) =>
        $"The analyzers section '{id}' of {RepoConfig.FileName} matches no analyzer that takes settings. It is ignored.";

    public const string Usage =
        "Usage:\n" +
        "  codeatlas scan <repo> [--out <dir>] [--in-process] [--deadline <seconds>] [--references <dir|file>]... [--root [<name>=]<dir>]... [--prescan] [--io-threads <n>]\n" +
        "  codeatlas search <text> --snapshot <dir>\n" +
        "  codeatlas callers <symbol> --snapshot <dir>\n" +
        "  codeatlas callees <symbol> --snapshot <dir>\n" +
        "  codeatlas diff <snapshotA> <snapshotB> [--ignore-moves]\n" +
        "  codeatlas impact <base> <head> [--config <file>] [--max-depth N] [--max-nodes N] [--max-gaps N] [--out <file>]\n" +
        "  codeatlas insights <snapshot> [--config <file>] [--repo <dir> [--history-config <file>]] [--out <file>]\n" +
        "  codeatlas audit <snapshot> [--config <file>] [--rules <file>] [--baseline <file>] [--format json|sarif] [--out <file>] [--fail-on error|warning|note|never]\n" +
        "  codeatlas health <snapshot> [--config <file>] [--rules <file>] [--baseline <file>] [--health-config <file>] [--out <file>]\n" +
        "  codeatlas graph <snapshot> --out <file.html> [--config <file>] [--rules <file>] [--baseline <file>] [--health-config <file>] [--base <snapshot>]\n" +
        "  codeatlas mcp [--snapshot <dir>]\n" +
        "  (scan runs each analyzer in its own process; --deadline is the limit in seconds for each one, default 300)\n" +
        "  (scan reads an optional .codeatlas.json in <repo>: extra ignore rules, extension to language names, analyzer settings, extra scan roots and the directory links to follow)\n" +
        "  (--root adds another directory, a local folder or a UNC share, read in place. Its files appear as <name>/<path>. Repeat it for more. A root is also set in the roots section of .codeatlas.json)\n" +
        "  (--prescan reads only the directory listings and prints what a scan would read: files, bytes, location, extensions, workers, estimated memory and output size. It writes nothing)\n" +
        "  (--io-threads sets how many files the scanner reads and hashes at once, 1 to 64. Default: the CPU count (at most 8) for a local root, 8 for a network root)\n" +
        "  (a directory link is not scanned unless followLinks in .codeatlas.json lists it. Ignored links are reported as SCAN003)\n" +
        "  (insights builds a deterministic insights/1 architecture artifact; without --out it prints JSON, with --out it writes the file and prints its path)\n" +
        "  (impact compares <base> with <head> over one repository and prints a change-impact/1 report with changed symbols, reverse impact grouped by file/module/endpoint/job/test, unresolved gaps and truncation flags)\n" +
        "  (insights --repo reads bounded local Git history for churn and ownership; --history-config reads history/1 settings; missing history is a diagnostic, not a failure)\n" +
        "  (--config reads a separate analysis/1 JSON object with modules [{id, name, layer, paths, projects, namespaces}]; it does not change snapshot IDs)\n" +
        "  (audit evaluates the built-in architecture rule pack over insights/1 and prints audit/1 JSON; --format sarif prints SARIF 2.1.0; with --out it writes the file and prints its path)\n" +
        "  (--rules reads a separate rules/1 JSON object with optional layerOrder, forbiddenDependencies, disabledRules and thresholds {highFanIn}; --baseline reads baseline/1 and suppresses only matching ruleId + fingerprint)\n" +
        "  (health prints health/1, a counts-based summary compared with optional health-config budgets maxErrors, maxWarnings and maxNotes; it never invents a universal score; graph embeds the same health summary)\n" +
        "  (--fail-on sets the lowest reported severity that exits 1: error, warning (default), note, or never; suppressed findings do not count)\n" +
        "  (without --out, scan writes to <root>/<repo folder name>, where <root> is the environment variable CODEATLAS_SNAPSHOTS)\n" +
        "  (--references adds the assemblies in a folder, or one assembly file, to every C# project; repeat it for more. Legacy .NET Framework projects bind against the reference assemblies of their framework when found; CODEATLAS_FRAMEWORK_REFERENCES=off turns that off or names another folder)\n" +
        "  (mcp serves one snapshot directory, or every snapshot in a root directory; without --snapshot it uses CODEATLAS_SNAPSHOT, then CODEATLAS_SNAPSHOTS)\n" +
        "  (graph embeds the insights/1 architecture payload and built-in architecture rule pack findings; --config/--rules/--baseline do not change snapshot IDs; --base adds the blast-radius panel for base to this snapshot)\n" +
        "Exit codes: 0 ok (diff: no difference; audit: no finding at/above --fail-on), 1 not found, error, difference or audit finding at/above --fail-on, 2 ambiguous, config or usage.";

    public const string InProcessOption = "--in-process";
    public const string PreScanOption = "--prescan";
    public const string IoThreadsOption = "--io-threads";
    public static string InvalidIoThreads(string value, int max) => $"'{IoThreadsOption}' must be a whole number from 1 to {max}, not '{value}'.";
    public const string RootOption = "--root";
    public const string RootNeedsPath = "'--root' needs a directory after '='.";
    public static string RootNameInvalid(string text) =>
        $"'--root {text}' has no usable name. Write --root <name>=<dir>, where the name has 1 to 64 letters, digits, '.', '_' or '-' and starts with a letter or digit.";
    public static string RootNameDuplicate(string name) => $"The scan root name '{name}' is used twice (--root or the roots section of {RepoConfig.FileName}).";
    public static string RootNotFound(string name) => $"Scan root '{name}' not found or not a directory.";
    public static string IgnoredLinks(int count) =>
        $"Ignored {count} directory link(s) and did not scan their targets. List them in followLinks of {RepoConfig.FileName} to scan them; see diagnostic SCAN003.";

    private static readonly System.Globalization.CultureInfo Invariant = System.Globalization.CultureInfo.InvariantCulture;

    public static string Bytes(long bytes)
    {
        string[] units = ["B", "KiB", "MiB", "GiB", "TiB"];
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return unit == 0 ? string.Create(Invariant, $"{bytes} B") : string.Create(Invariant, $"{value:0.#} {units[unit]}");
    }

    private static string LocationName(RootLocation location) => location switch
    {
        RootLocation.NetworkShare => "network share",
        RootLocation.NetworkDrive => "network drive",
        _ => "local",
    };

    /// <summary>The pre-scan report, one line each. Sizes marked with ~ are estimates.</summary>
    public static IEnumerable<string> PreScanLines(PreScanReport r)
    {
        yield return "Pre-scan report";
        yield return string.Create(Invariant, $"Files: {r.FileCount}");
        yield return string.Create(Invariant, $"Total size: {Bytes(r.TotalBytes)} ({r.TotalBytes} bytes)");
        yield return string.Create(Invariant, $"Roots: {r.Roots.Count}");
        foreach (var root in r.Roots)
        {
            var name = root.Name.Length == 0 ? "(main)" : root.Name;
            yield return string.Create(Invariant, $"  {name}: {LocationName(root.Location)}, {root.Path}, {root.Files} files, {Bytes(root.Bytes)}");
        }
        var network = r.Roots.Where(x => x.Location != RootLocation.Local).ToList();
        yield return network.Count == 0
            ? "Network location: none"
            : string.Create(Invariant, $"Network location: {network.Count} of {r.Roots.Count} roots ({string.Join(", ", network.Select(x => LocationName(x.Location)).Distinct())})");
        yield return string.Create(Invariant, $"Selected extensions: {(r.Extensions.Count == 0 ? "none" : string.Join(", ", r.Extensions.Select(e => $"{e.Extension} ({e.Language}) {e.Files} file(s) {Bytes(e.Bytes)}")))}");
        yield return string.Create(Invariant, $"Files read by analyzers: {r.AnalyzedFileCount} ({Bytes(r.AnalyzedBytes)})");
        yield return r.WorkerCount == 0
            ? "Workers: 0 (analyzers run in this process)"
            : string.Create(Invariant, $"Workers: {r.WorkerCount} analyzer processes, one at a time");
        yield return string.Create(Invariant, $"Estimated memory: ~{Bytes(r.EstimatedMemoryBytes)}");
        yield return string.Create(Invariant, $"Expected output size: ~{Bytes(r.ExpectedOutputBytes)}");
        if (r.IgnoredLinkCount > 0)
            yield return string.Create(Invariant, $"Ignored directory links: {r.IgnoredLinkCount} (list them in followLinks of {RepoConfig.FileName} to scan them)");
    }
    public const string DeadlineOption = "--deadline";
    public const string DeadlineWithInProcess = "'--deadline' cannot be used with '--in-process': the deadline applies to worker processes only.";
    public static string InvalidDeadline(string value, int max) => $"'{DeadlineOption}' must be a whole number of seconds from 1 to {max}, not '{value}'.";

    public const string IgnoreMovesOption = "--ignore-moves";
    public const string ReferencesOption = "--references";
    public static string ReferencesNotFound(string path) => $"'{ReferencesOption}' path not found: {path}";
    public static string FrameworkReferencesUsed(string tfm, string directory, int count) =>
        $"Framework {tfm}: binding legacy projects against {count} reference assemblies from {directory}.";
    public static string FrameworkReferencesMissing(string tfm, int projects) =>
        $"Framework {tfm}: no reference assemblies found, so {projects} legacy project(s) bind against the current .NET runtime and framework types stay unresolved. Install the targeting pack, or set CODEATLAS_FRAMEWORK_REFERENCES to a folder that holds {tfm}.";
    public static string ExtraReferencesUsed(int count) => $"Adding {count} assemblies from --references to every C# project.";
    public const string LinkerKeyPrefix = "link.";

    public const string NoLocation = "-";

    public static string UnknownCommand(string command) => $"Unknown command '{command}'.";
    public static string MissingArgument(string command, string what) => $"'{command}' needs {what}.";
    public static string UnknownOption(string command, string option) => $"'{command}' does not accept '{option}'.";
    public static string RepositoryNotFound(string path) => $"Repository directory not found: {path}";
    private const string CorePrefix = "Cannot read snapshot: ";
    public static string OutputNotWritable(string path, string detail) => $"Cannot write '{path}': {detail}";
    public static string SnapshotUnreadable(string path, string detail) =>
        $"Cannot read snapshot '{path}': {(detail.StartsWith(CorePrefix, StringComparison.Ordinal) ? detail[CorePrefix.Length..] : detail)}";
    public static string InsightConfigInvalid(string code, string message) => $"Invalid analysis config: {code} {message}";
    public static string HistoryConfigInvalid(string code, string message) => $"Invalid history config: {code} {message}";
    public const string HistoryConfigRequiresRepo = "'insights' needs --repo <dir> when --history-config is used.";
    public static string RulesConfigInvalid(string code, string message) => $"Invalid rules config: {code} {message}";
    public static string BaselineInvalid(string code, string message) => $"Invalid baseline: {code} {message}";
    public static string HealthConfigInvalid(string code, string message) => $"Invalid health config: {code} {message}";
    public static string InvalidAuditFormat(string value) => $"Invalid --format '{value}': expected json or sarif.";
    public static string InvalidAuditFailOn(string value) => $"Invalid --fail-on '{value}': expected error, warning, note or never.";
    public const string DanglingEdgeCode = "scan.dangling-edge-dropped";
    public const string DanglingEdgeMoreCode = "scan.dangling-edge-dropped-more";
    public const string Extractor = "codeatlas-cli";
    public const string ElementDroppedCode = "scan.element-dropped", ElementDroppedMoreCode = "scan.element-dropped-more";
    public const string ElementRepairedCode = "scan.element-repaired", ElementRepairedMoreCode = "scan.element-repaired-more";
    public const string NodeConflictCode = "scan.node-conflict", NodeConflictMoreCode = "scan.node-conflict-more";
    public static string DanglingEdgeDropped(string edge, string detail) => $"Dropped edge '{edge}': {detail}";
    public static string RepairNoteMessage(string code, string subject, string detail) => $"{code} '{subject}': {detail}";
    public static string NodeConflict(string id) => $"Node ID '{id}' was added with different content. The first node was kept.";
    public static string RepairsMore(int count) => $"{count} more elements in this category were repaired or dropped. Their diagnostics are not listed.";
    public static string Repaired(int count) => $"Repaired {count} element(s); see diagnostics scan.*.";
    public static string ScanFailed(string detail) => $"Scan failed: {detail}";
    public static string NoSymbolFound(string text) => $"No symbol matches '{text}'.";
    public static string NoSearchResults(string text) => $"No symbols found for '{text}'.";
    public static string Ambiguous(string text, int count) => $"'{text}' matches {count} symbols. Use one of these IDs:";
    public static string SchemaIssue(string code, string subject, string message) => $"{code} {subject}: {message}";
    public static string DiffNeedsTwoSnapshots(string command) => $"'{command}' needs <snapshotA> and <snapshotB>.";
    public static string ImpactNeedsTwoSnapshots => "'impact' needs <base> and <head> snapshots.";
    public static string ImpactInvalidInteger(string option, string value, int min, int max) => $"'{option}' must be a whole number from {min} to {max}, not '{value}'.";
    public static string ScanSummary(int files, int projects, int nodes, int edges, int diagnostics) =>
        $"Scanned {files} files, {projects} projects. Graph: {nodes} nodes, {edges} edges, {diagnostics} diagnostics.";
}
