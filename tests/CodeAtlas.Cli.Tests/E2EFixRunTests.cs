using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>
/// Fix run: the defects of the blocked review rounds, through the real CLI with real Node (S-1 surrogate, B-1 deep import,
/// Q-F1 default export, Q-F2 decorators, S-3 wrapper script as CODEATLAS_NODE).
/// </summary>
public class E2EFixRunTests
{
    private const string Ok = "export function ok(): number { return 1; }\n";

    private static string NewRepo(params (string Path, string Text)[] files)
    {
        ToolchainSetup.Require();
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(repo);
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(repo, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text, new UTF8Encoding(false));
        }
        return repo;
    }

    private static async Task<Graph> Scan(string repo, IReadOnlyDictionary<string, string?>? env = null)
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap], env);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.Matches("^[0-9a-f]{64}$", r.Out.Trim());
        var g = E2ESupport.ReadGraph(snap);
        Assert.DoesNotContain(g.Diagnostics, d => d.Code is "frontend.node-protocol" or "frontend.node-failed" or "frontend.node-timeout" or "isolation.worker-crashed");
        return g;
    }

    [Fact]
    public async Task S1_a_lone_surrogate_in_a_method_string_keeps_every_other_fact()
    {
        var repo = NewRepo(
            ("a.ts", Ok),
            ("b.ts", "export function bad() { return fetch(\"/x\", { method: \"P\\ud800\" }); }\nexport function usesPath() { return fetch(\"/y\\ud800z\"); }\n"));
        var g = await Scan(repo);
        Assert.Contains(g.Nodes, n => n.Id == "ts::a.ts#ok");
        Assert.Contains(g.Nodes, n => n.Id == "ts::b.ts#bad");
        Assert.Contains(g.Nodes, n => n.Id == "ts::b.ts#usesPath");
    }

    [Fact]
    public async Task B1_a_file_deeper_than_the_limit_that_another_file_imports_does_not_stop_the_checker()
    {
        var repo = NewRepo(
            ("a.ts", "import \"./deep\";\nexport function f() { return 1; }\nexport function g() { return f(); }\n"),
            ("deep.ts", "const x: any = {};\nexport const v = x" + string.Concat(Enumerable.Repeat(".b()", 50_000)) + ";\n"));
        var g = await Scan(repo);
        Assert.Contains(g.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "ts::a.ts#g" && e.To == "ts::a.ts#f");
        Assert.DoesNotContain(g.Diagnostics, d => d.Code == "frontend.checker-failed");
        Assert.Contains(g.Diagnostics, d => d.Code == "frontend.too-deep");
    }

    [Theory]
    [InlineData("ts")]
    [InlineData("tsx")]
    public async Task QF1_export_default_of_a_local_identifier_is_exported(string ext)
    {
        var repo = NewRepo(
            ("tsconfig.json", "{ \"compilerOptions\": { \"jsx\": \"preserve\" } }\n"),
            ("c." + ext, "function Comp() { return 1; }\nclass Svc { run() { return 2; } }\nexport default Comp;\nexport { Svc };\n"),
            ("d." + ext, "class Svc2 { }\nexport default Svc2;\n"),
            ("e." + ext, "function Hidden() { return 1; }\nexport function shown() { return Hidden(); }\n"));
        var g = await Scan(repo);
        Assert.Equal("true", g.Nodes.Single(n => n.Id == $"ts::c.{ext}#Comp").Facets["ts.exported"]);
        Assert.Equal("true", g.Nodes.Single(n => n.Id == $"ts::d.{ext}#Svc2").Facets["ts.exported"]);
        Assert.Equal("false", g.Nodes.Single(n => n.Id == $"ts::e.{ext}#Hidden").Facets["ts.exported"]);
    }

    [Fact]
    public async Task QF2_a_decorator_on_a_method_property_or_parameter_gives_no_calls_edge_from_that_member()
    {
        var repo = NewRepo(
            ("tsconfig.json", "{ \"compilerOptions\": { \"experimentalDecorators\": true } }\n"),
            ("d.ts", """
                function deco(..._a: any[]): any { return () => {}; }
                function helper() { return 1; }
                export class K {
                  @deco() prop = 1;
                  @deco() m(@deco() p: number) { return helper(); }
                  n(@deco() q: number) { return 2; }
                }
                """));
        var g = await Scan(repo);
        Assert.Contains(g.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "ts::d.ts#K.m" && e.To == "ts::d.ts#helper"); // control: real calls stay
        Assert.DoesNotContain(g.Edges, e => e.Kind == EdgeKinds.Calls && e.To == "ts::d.ts#deco" && e.From.StartsWith("ts::d.ts#K.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task S3_a_non_exec_wrapper_script_as_CODEATLAS_NODE_gives_a_normal_answer()
    {
        if (OperatingSystem.IsWindows()) return;
        var repo = NewRepo(("a.ts", Ok), ("b.ts", "export function other() { return ok(); }\nimport { ok } from \"./a\";\n"));
        var wrapper = Path.Combine(CliHarness.TempDir(), "node-wrapper.sh");
        // No exec: the shell stays between the host and the real node, so the parent of node is not the host.
        File.WriteAllText(wrapper, $"#!/bin/bash\n\"{ToolchainSetup.FindNodeOnPath()}\" \"$@\"\n");
        File.SetUnixFileMode(wrapper, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        var g = await Scan(repo, new Dictionary<string, string?> { ["CODEATLAS_NODE"] = wrapper });
        Assert.Contains(g.Nodes, n => n.Id == "ts::a.ts#ok");
        Assert.Contains(g.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "ts::b.ts#other" && e.To == "ts::a.ts#ok");
    }
}
