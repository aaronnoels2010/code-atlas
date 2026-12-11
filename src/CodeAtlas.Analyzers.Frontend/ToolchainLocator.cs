using System.Text.Json;

namespace CodeAtlas.Analyzers.Frontend;

internal sealed record Toolchain(string Dir, string TypeScriptVersion, bool HasVueSfc);

/// <summary>
/// Finds the node binary and the TypeScript toolchain. Only tool-managed places count, never the scanned repo:
/// a hostile repo could carry its own node_modules/typescript and run code in the scan.
/// </summary>
internal sealed class ToolchainLocator
{
    public const string NodeVariable = "CODEATLAS_NODE";
    public const string ModulesVariable = "CODEATLAS_NODE_MODULES";

    private readonly Func<string, string?> _env;
    private readonly string _baseDirectory;

    public ToolchainLocator() : this(Environment.GetEnvironmentVariable, AppContext.BaseDirectory) { }

    public ToolchainLocator(Func<string, string?> env, string baseDirectory)
    {
        _env = env;
        _baseDirectory = baseDirectory;
    }

    /// <summary>
    /// The node binary named by CODEATLAS_NODE (no fallback when it is set), else the first one on PATH.
    /// Only absolute paths count: a relative name or PATH entry would resolve against the scanned repo (a planted bin/node).
    /// </summary>
    public string? FindNode()
    {
        var named = _env(NodeVariable);
        if (!string.IsNullOrWhiteSpace(named)) return Path.IsPathFullyQualified(named) && File.Exists(named) ? named : null;

        var names = OperatingSystem.IsWindows() ? new[] { "node.exe" } : new[] { "node" };
        foreach (var dir in (_env("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            foreach (var name in names)
            {
                if (!Path.IsPathFullyQualified(dir)) continue;
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
        return null;
    }

    /// <summary>
    /// True when CODEATLAS_NODE names the binary. It may be a wrapper script, so the Node process may not be the direct child of the host
    /// and the host pid must not be sent (Node checks that its parent is the host).
    /// </summary>
    public bool NodeIsNamedByVariable => !string.IsNullOrWhiteSpace(_env(NodeVariable));

    /// <summary>True when the file starts with <c>#!</c>: a script shim, so the Node process may not be the direct child of the host.</summary>
    public static bool IsScript(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> head = stackalloc byte[2];
            return stream.ReadAtLeast(head, 2, throwOnEndOfStream: false) == 2 && head[0] == (byte)'#' && head[1] == (byte)'!';
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true; // unknown: the safe answer is not to send the host pid
        }
    }

    /// <summary>First place in order: env variable, app base directory, global folder next to the node binary.</summary>
    public Toolchain? FindToolchain(string nodePath)
    {
        var global = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(nodePath)) ?? "", "..", "lib", "node_modules");
        string?[] candidates = [_env(ModulesVariable), Path.Combine(_baseDirectory, "node", "node_modules"), global];
        return candidates.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => Inspect(c!)).FirstOrDefault(t => t is not null);
    }

    /// <summary>A folder counts when typescript/package.json exists and has a version.</summary>
    public static Toolchain? Inspect(string dir)
    {
        var ts = PackageVersion(dir, "typescript");
        return ts is null ? null : new Toolchain(dir, ts, PackageVersion(dir, "@vue", "compiler-sfc") is not null);
    }

    private static string? PackageVersion(string dir, params string[] package)
    {
        try
        {
            var file = Path.Combine([dir, .. package, "package.json"]);
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
