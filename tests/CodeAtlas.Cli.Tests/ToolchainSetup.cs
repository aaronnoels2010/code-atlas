using System.Runtime.CompilerServices;

namespace CodeAtlas.Cli.Tests;

/// <summary>
/// Sets CODEATLAS_NODE_MODULES once for the whole test process. Nothing may change it afterwards (tests run in parallel).
/// A test that needs another value runs the CLI in a child process with its own environment.
/// </summary>
internal static class ToolchainSetup
{
    public const string InstallInstruction = "Run: npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node";
    private const string Variable = "CODEATLAS_NODE_MODULES";

    public static string? ModulesDir { get; } = FindModules();

    /// <summary>Forces the static initializer; the module initializer also calls it at startup.</summary>
    [ModuleInitializer]
    internal static void Install()
    {
        // The anchor hashes were made without framework reference assemblies. Child processes inherit this value.
        Environment.SetEnvironmentVariable("CODEATLAS_FRAMEWORK_REFERENCES", "off");
        // The anchors were made on runtime 10.0.8. The C# analyzer version carries the runtime, so pin it here.
        Environment.SetEnvironmentVariable("CODEATLAS_RUNTIME_VERSION", "10.0.8");
        if (ModulesDir is not null && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Environment.SetEnvironmentVariable(Variable, ModulesDir);
    }

    /// <summary>Fails the test (never skips) when node or the toolchain is missing.</summary>
    public static void Require()
    {
        if (FindNodeOnPath() is null)
            Assert.Fail("Node.js was not found on PATH. Install Node.js 18 or newer. " + InstallInstruction);
        var dir = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrWhiteSpace(dir) || !File.Exists(Path.Combine(dir, "typescript", "package.json")))
            Assert.Fail("The TypeScript toolchain was not found. " + InstallInstruction);
        if (!File.Exists(Path.Combine(dir, "@vue", "compiler-sfc", "package.json")))
            Assert.Fail("The Vue compiler was not found in the toolchain. " + InstallInstruction);
    }

    public static string? FindNodeOnPath() =>
        (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, OperatingSystem.IsWindows() ? "node.exe" : "node")).FirstOrDefault(File.Exists);

    private static string? FindModules()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "CodeAtlas.Analyzers.Frontend", "node", "node_modules");
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }
}
