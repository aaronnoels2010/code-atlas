namespace CodeAtlas.Analyzers.CSharp;

/// <summary>The runtime version in the analyzer version strings, so it is in the snapshot ID.</summary>
internal static class RuntimeVersion
{
    /// <summary>Overrides the runtime version text. Tests use it so that regression anchors hold on any installed runtime.</summary>
    internal const string Variable = "CODEATLAS_RUNTIME_VERSION";

    internal static string Current =>
        Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } pinned ? pinned : Environment.Version.ToString();
}
