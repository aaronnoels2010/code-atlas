using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

/// <summary>A fake node binary: a shell script in a temp dir. It answers --version and runs the given body otherwise.</summary>
internal sealed class FakeNode : IDisposable
{
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "atlas-fe-fake-" + Guid.NewGuid().ToString("N"));
    public string Path_ => System.IO.Path.Combine(Dir, "node");
    public string ToolchainDir { get; }

    public FakeNode(string body, string version = "v20.0.0", bool vueSfc = true)
    {
        Directory.CreateDirectory(Dir);
        File.WriteAllText(Path_, $"#!/bin/sh\nif [ \"$1\" = \"--version\" ]; then echo {version}; exit 0; fi\n{body}\n");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path_, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        ToolchainDir = System.IO.Path.Combine(Dir, "modules");
        Directory.CreateDirectory(System.IO.Path.Combine(ToolchainDir, "typescript"));
        File.WriteAllText(System.IO.Path.Combine(ToolchainDir, "typescript", "package.json"), """{"version":"5.9.3"}""");
        if (!vueSfc) return;
        Directory.CreateDirectory(System.IO.Path.Combine(ToolchainDir, "@vue", "compiler-sfc"));
        File.WriteAllText(System.IO.Path.Combine(ToolchainDir, "@vue", "compiler-sfc", "package.json"), """{"version":"3.5.47"}""");
    }

    public string File_(string name) => System.IO.Path.Combine(Dir, name);

    public FrontendOptions Options(long? max = null) => max is { } m ? new(Path_, ToolchainDir, "analyze.mjs", m) : new(Path_, ToolchainDir, "analyze.mjs");

    public WorkOrder Order(params string[] paths) => new(Dir,
        (paths.Length == 0 ? ["src/a.ts"] : paths).Select(p => new ScannedFile(p, p.EndsWith(".vue") ? "vue" : "typescript", "h", 1)).ToList(), []);

    public void Dispose() { try { Directory.Delete(Dir, true); } catch (IOException) { } }

    /// <summary>Body that prints a canned answer file and nothing else.</summary>
    public static string PrintsAnswer(string json) => $"cat > \"$(dirname \"$0\")/request.json\"\ncat <<'JSON_END'\n{json}\nJSON_END";
}
