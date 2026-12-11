namespace CodeAtlas.Analyzers.Frontend.Tests;

public sealed class ToolchainLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "atlas-fe-loc-" + Guid.NewGuid().ToString("N"));
    private static readonly string NodeName = OperatingSystem.IsWindows() ? "node.exe" : "node";

    public void Dispose() => Directory.Delete(_root, true);

    private string Make(params string[] parts)
    {
        var dir = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Install(string modules, string version = "5.9.3", bool vue = false)
    {
        Directory.CreateDirectory(Path.Combine(modules, "typescript"));
        File.WriteAllText(Path.Combine(modules, "typescript", "package.json"), $$$"""{"name":"typescript","version":"{{{version}}}"}""");
        if (!vue) return;
        Directory.CreateDirectory(Path.Combine(modules, "@vue", "compiler-sfc"));
        File.WriteAllText(Path.Combine(modules, "@vue", "compiler-sfc", "package.json"), """{"name":"@vue/compiler-sfc","version":"3.5.47"}""");
    }

    private static ToolchainLocator With(string baseDir, params (string, string)[] env)
    {
        var map = env.ToDictionary(e => e.Item1, e => e.Item2);
        return new ToolchainLocator(n => map.GetValueOrDefault(n), baseDir);
    }

    [Fact]
    public void Env_variable_wins_over_base_directory_and_global_folder()
    {
        var env = Make("env"); Install(env, "1.0.0");
        var baseDir = Make("app"); Install(Path.Combine(baseDir, "node", "node_modules"), "2.0.0");
        var bin = Make("g", "bin"); Install(Make("g", "lib", "node_modules"), "3.0.0");
        var t = With(baseDir, ("CODEATLAS_NODE_MODULES", env)).FindToolchain(Path.Combine(bin, "node"));
        Assert.Equal(("1.0.0", env), (t!.TypeScriptVersion, t.Dir));
    }

    [Fact]
    public void Base_directory_wins_over_global_folder()
    {
        var baseDir = Make("app"); var modules = Path.Combine(baseDir, "node", "node_modules"); Install(modules, "2.0.0", vue: true);
        var bin = Make("g", "bin"); Install(Make("g", "lib", "node_modules"), "3.0.0");
        var t = With(baseDir).FindToolchain(Path.Combine(bin, "node"));
        Assert.Equal(("2.0.0", modules, true), (t!.TypeScriptVersion, t.Dir, t.HasVueSfc));
    }

    [Fact]
    public void Global_folder_next_to_the_node_binary_is_the_last_place()
    {
        var bin = Make("g", "bin"); var modules = Make("g", "lib", "node_modules"); Install(modules, "3.0.0");
        var t = With(Make("app")).FindToolchain(Path.Combine(bin, "node"));
        Assert.Equal(("3.0.0", false), (t!.TypeScriptVersion, t.HasVueSfc));
        Assert.Equal(Path.GetFullPath(modules), Path.GetFullPath(t.Dir));
    }

    [Fact]
    public void Env_folder_without_typescript_falls_through_to_the_next_place()
    {
        var env = Make("env");
        var baseDir = Make("app"); Install(Path.Combine(baseDir, "node", "node_modules"));
        Assert.NotNull(With(baseDir, ("CODEATLAS_NODE_MODULES", env)).FindToolchain(Path.Combine(_root, "bin", "node")));
    }

    [Fact]
    public void Package_json_without_version_does_not_count()
    {
        var baseDir = Make("app"); var modules = Make("app", "node", "node_modules", "typescript");
        File.WriteAllText(Path.Combine(modules, "package.json"), """{"name":"typescript"}""");
        Assert.Null(With(baseDir).FindToolchain(Path.Combine(_root, "bin", "node")));
        File.WriteAllText(Path.Combine(modules, "package.json"), "not json");
        Assert.Null(With(baseDir).FindToolchain(Path.Combine(_root, "bin", "node")));
    }

    [Fact]
    public void Only_tool_managed_places_are_searched_never_the_scanned_repo()
    {
        var repo = Make("repo"); Install(Path.Combine(repo, "node_modules"));
        var baseDir = Make("app");
        Assert.Null(With(baseDir).FindToolchain(Path.Combine(repo, "node")));
        Assert.Null(With(baseDir).FindToolchain(Path.Combine(repo, "bin", "node")));
    }

    [Fact]
    public void Node_binary_from_env_variable_is_used_without_path_fallback()
    {
        var bin = Make("bin"); var node = Path.Combine(bin, "node"); File.WriteAllText(node, "");
        Assert.Equal(node, With(_root, ("CODEATLAS_NODE", node), ("PATH", bin)).FindNode());
        Assert.Null(With(_root, ("CODEATLAS_NODE", Path.Combine(bin, "nope")), ("PATH", bin)).FindNode());
    }

    [Fact]
    public void Node_binary_is_found_by_scanning_PATH()
    {
        var a = Make("a"); var b = Make("b"); var node = Path.Combine(b, NodeName); File.WriteAllText(node, "");
        Assert.Equal(node, With(_root, ("PATH", a + Path.PathSeparator + b)).FindNode());
        Assert.Null(With(_root, ("PATH", a)).FindNode());
        Assert.Null(With(_root).FindNode());
    }

    [Fact]
    public void Relative_PATH_entries_are_skipped_even_when_they_hold_node()
    {
        var old = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Make("cwd");
        try
        {
            Directory.CreateDirectory("bin"); File.WriteAllText(Path.Combine("bin", NodeName), "");
            Assert.Null(With(_root, ("PATH", "bin")).FindNode());
            Assert.Null(With(_root, ("PATH", "." + Path.PathSeparator + "bin" + Path.PathSeparator + "")).FindNode());
            var good = Make("good"); File.WriteAllText(Path.Combine(good, NodeName), "");
            Assert.Equal(Path.Combine(good, NodeName), With(_root, ("PATH", "bin" + Path.PathSeparator + good)).FindNode());
        }
        finally { Environment.CurrentDirectory = old; }
    }

    [Fact]
    public void Relative_CODEATLAS_NODE_counts_as_missing()
    {
        var old = Environment.CurrentDirectory;
        Environment.CurrentDirectory = Make("cwd2");
        try
        {
            File.WriteAllText("node", "");
            var good = Make("good2"); File.WriteAllText(Path.Combine(good, "node"), "");
            Assert.Null(With(_root, ("CODEATLAS_NODE", "node"), ("PATH", good)).FindNode());
            Assert.Null(With(_root, ("CODEATLAS_NODE", "./node")).FindNode());
        }
        finally { Environment.CurrentDirectory = old; }
    }
}

public sealed class ToolchainLocatorFullyQualifiedTests
{
    [Fact]
    public void A_relative_node_name_or_path_entry_is_never_used()
    {
        var map = new Dictionary<string, string> { ["CODEATLAS_NODE"] = Path.Combine("bin", "node") };
        Assert.Null(new ToolchainLocator(n => map.GetValueOrDefault(n), AppContext.BaseDirectory).FindNode());
        var pathOnly = new Dictionary<string, string> { ["PATH"] = "bin" + Path.PathSeparator + "." };
        Assert.Null(new ToolchainLocator(n => pathOnly.GetValueOrDefault(n), AppContext.BaseDirectory).FindNode());
    }

    [Fact]
    public void On_Windows_a_root_relative_or_drive_relative_name_is_not_fully_qualified()
    {
        if (!OperatingSystem.IsWindows()) return; // IsPathRooted and IsPathFullyQualified agree on Unix: no red is possible there.
        var map = new Dictionary<string, string> { ["CODEATLAS_NODE"] = @"\node.exe" };
        Assert.Null(new ToolchainLocator(n => map.GetValueOrDefault(n), AppContext.BaseDirectory).FindNode());
    }
}
