namespace CodeAtlas.Core;

public static class ProjectKinds
{
    public const string ClassLibrary = "ClassLibrary", Console = "Console", AspNetCore = "AspNetCore",
        AspNetWebForms = "AspNetWebForms", AspNetMvcLegacy = "AspNetMvcLegacy", Blazor = "Blazor", WinForms = "WinForms",
        Wpf = "Wpf", MauiOrXamarin = "MauiOrXamarin", AzureFunctions = "AzureFunctions", WorkerService = "WorkerService",
        WcfService = "WcfService", Unity = "Unity", Test = "Test", Unknown = "Unknown";
}

public sealed record ScannedFile(string Path, string Language, string ContentHash, long Size);

public sealed record ProjectInfo(string Path, string Name, string Kind, bool Legacy,
    IReadOnlyList<string> SourceFiles, IReadOnlyList<string> ProjectReferences, IReadOnlyList<string> PackageReferences,
    IReadOnlyDictionary<string, string> Facets,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<string>? AssemblyReferences = null);
// AssemblyReferences: the simple names of the <Reference Include="..."> items of the project file. Null when there are none.

/// <summary>
/// Assembly files that analyzers add to the compilations, as absolute paths.
/// Framework: for each legacy target framework (for example "v4.8") the reference assemblies of that framework, used instead of the running runtime.
/// Extra: assemblies the user supplied, added to every project.
/// </summary>
public sealed record ReferenceSet(IReadOnlyDictionary<string, IReadOnlyList<string>> Framework, IReadOnlyList<string> Extra);

public sealed record WorkOrder(string RepoRoot, IReadOnlyList<ScannedFile> Files, IReadOnlyList<ProjectInfo> Projects,
    IReadOnlyDictionary<string, string>? DiskPaths = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string>? Settings = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    ReferenceSet? References = null)
{
    // Settings: key = the analyzer's SettingsKey, value = the canonical settings JSON text. Null when no analyzer has settings.
    /// <summary>Full on-disk path of an NFC repo-relative path, using the on-disk name when it differs.</summary>
    public string ResolvePath(string repoRelative) =>
        Path.Combine(RepoRoot, (DiskPaths?.GetValueOrDefault(repoRelative) ?? repoRelative).Replace('/', Path.DirectorySeparatorChar));
}

public interface IAnalyzer
{
    string Id { get; }
    string Version { get; }
    bool CanAnalyze(WorkOrder order);
    /// <summary>Analyzes the work order. Throws <see cref="OperationCanceledException"/> soon after the token is cancelled.</summary>
    GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default);
}

/// <summary>The result of <see cref="IConfigurableAnalyzer.CheckSettings"/>: canonical JSON, or a list of problems. Messages never contain an absolute path.</summary>
public sealed record SettingsCheck
{
    private SettingsCheck(string? canonicalJson, IReadOnlyList<string> problems) { CanonicalJson = canonicalJson; ProblemMessages = problems; }

    public bool IsOk => CanonicalJson is not null;
    public string? CanonicalJson { get; }
    public IReadOnlyList<string> ProblemMessages { get; }

    public static SettingsCheck Ok(string canonicalJson) => new(canonicalJson ?? throw new ArgumentNullException(nameof(canonicalJson)), []);
    public static SettingsCheck Problems(IReadOnlyList<string> messages) => new(null, messages);
}

/// <summary>An analyzer that reads a section <c>analyzers.&lt;SettingsKey&gt;</c> of the repository config.</summary>
public interface IConfigurableAnalyzer : IAnalyzer
{
    /// <summary>The id of the config section, matching <c>^[a-z][a-z0-9-]{0,31}$</c>.</summary>
    string SettingsKey { get; }

    /// <summary>Validates the raw JSON object text of the section. Never throws for bad settings; returns the problems instead.</summary>
    SettingsCheck CheckSettings(string settingsJson);
}
