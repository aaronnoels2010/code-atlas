namespace CodeAtlas.Analyzers.Frontend;

/// <summary>Overrides for tests and hosts. Null values mean: locate with <see cref="ToolchainLocator"/>.</summary>
public sealed record FrontendOptions(string? NodePath = null, string? ToolchainDir = null, string? ScriptPath = null, long MaxOutputBytes = 64L * 1024 * 1024, int NodeDeadlineMs = 240_000, long MaxTotalBytes = 8L * 1024 * 1024, int NodeKillGraceMs = 30_000);
