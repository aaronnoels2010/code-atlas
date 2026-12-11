using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>Missing node, toolchain or Vue compiler: one diagnostic, exit 0, a snapshot. The CLI runs in a child process with its own environment.</summary>
public class E2EMissingPartsTests
{
    private static async Task<Graph> ScanChild(Dictionary<string, string?> env)
    {
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap], env);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.Matches("^[0-9a-f]{64}$", r.Out.Trim());
        var g = E2ESupport.ReadGraph(snap);
        // the other analyzers still report: C# endpoints and the linker run
        Assert.Contains(g.Nodes, n => n.Id == "endpoint::GET /api/orders");
        Assert.DoesNotContain(g.Nodes, n => n.Kind == "callsite");
        return g;
    }

    private static Diagnostic Single(Graph g, string code) =>
        Assert.Single(g.Diagnostics, d => d.Code.StartsWith("frontend.") && d.Code == code);

    [Fact]
    public async Task Missing_node_binary_gives_node_missing()
    {
        var g = await ScanChild(new() { ["CODEATLAS_NODE"] = Path.Combine(CliHarness.TempDir(), "no-such-node") });
        var d = Single(g, "frontend.node-missing");
        Assert.Equal("frontend-ts", d.Extractor);
        Assert.Single(g.Diagnostics, d => d.Code.StartsWith("frontend."));
        Assert.DoesNotContain(g.Nodes, n => n.Extractor == "frontend-ts");
    }

    [Fact]
    public async Task Empty_toolchain_folder_gives_toolchain_missing_with_the_install_instruction()
    {
        // No other candidate of the locator may hold typescript, or the empty env folder would not decide the result.
        var baseNodeModules = Path.Combine(AppContext.BaseDirectory, "node", "node_modules");
        Assert.False(File.Exists(Path.Combine(baseNodeModules, "typescript", "package.json")), "unexpected toolchain in " + baseNodeModules);
        var node = ToolchainSetup.FindNodeOnPath();
        Assert.NotNull(node);
        var global = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(node!))!, "..", "lib", "node_modules");
        Assert.False(File.Exists(Path.Combine(global, "typescript", "package.json")), "unexpected global typescript in " + global);

        var g = await ScanChild(new() { ["CODEATLAS_NODE_MODULES"] = Directory.CreateDirectory(Path.Combine(CliHarness.TempDir(), "empty")).FullName });
        var d = Single(g, "frontend.toolchain-missing");
        Assert.Contains(ToolchainSetup.InstallInstruction, d.Message);
        Assert.DoesNotContain(g.Nodes, n => n.Extractor == "frontend-ts");
    }

    [Fact]
    public async Task Toolchain_without_the_vue_compiler_gives_vue_file_nodes_only_and_typescript_still_works()
    {
        ToolchainSetup.Require();
        var typescriptOnly = Path.Combine(CliHarness.TempDir(), "node_modules") /* node resolves packages only in a folder named node_modules */;
        CliHarness.CopyDirectory(Path.Combine(ToolchainSetup.ModulesDir!, "typescript"), Path.Combine(typescriptOnly, "typescript"));
        Directory.CreateDirectory(typescriptOnly);

        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap], new Dictionary<string, string?> { ["CODEATLAS_NODE_MODULES"] = typescriptOnly });
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        var g = E2ESupport.ReadGraph(snap);

        Single(g, "frontend.vue-compiler-missing");
        var mine = g.Nodes.Where(n => n.Extractor == "frontend-ts" && n.Kind != "callsite").ToList();
        Assert.Contains(mine, n => n.Id == "file::src/App.vue");
        Assert.DoesNotContain(mine, n => n.Id.StartsWith("vue::")); // the analyzer gives file nodes only (CONTRACT section 4 is ambiguous: "file and component nodes")
        Assert.Contains(mine, n => n.Id == "ts::src/types.ts#Order");
        Assert.DoesNotContain(mine, n => n.Id == "ts::src/components/OrderList.vue#reload");
        Assert.Contains(g.Nodes, n => n.Id == "endpoint::GET /api/orders");
    }
}
