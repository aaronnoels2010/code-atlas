using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>
/// Round 2 (G-E2E): hostile NAMES in repo text through the real CLI with real Node. A dirty name, a long path or a lone
/// surrogate must never erase the other facts of the frontend analyzer.
/// </summary>
public class E2EHostileNamesTests
{
    private const string Good = "export function goodFunction(): number { return 1; }\n";

    private static async Task<Graph> Scan(Action<string> addFiles)
    {
        ToolchainSetup.Require();
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        Write(repo, "gen/a.ts", Good);
        addFiles(repo);
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap]);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.Matches("^[0-9a-f]{64}$", r.Out.Trim());
        var g = E2ESupport.ReadGraph(snap);
        Assert.DoesNotContain(g.Diagnostics, d => d.Code is "frontend.node-protocol" or "isolation.worker-crashed");
        Assert.Contains(g.Nodes, n => n.Id == "ts::gen/a.ts#goodFunction"); // the unrelated a.ts facts
        Assert.Contains(g.Nodes, n => n.Id == "file::gen/a.ts");
        Assert.Contains(g.Nodes, n => n.Id == "ts::src/types.ts#Order");
        Assert.Contains(g.Nodes, n => n.Kind == "type" && n.Extractor == "csharp-roslyn");
        Assert.Equal(g.Nodes.Count, g.Nodes.Select(n => n.Id).Distinct().Count());
        return g;
    }

    private static void Write(string repo, string path, string text)
    {
        var full = Path.Combine(repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text, new UTF8Encoding(false));
    }

    [Fact]
    public async Task Two_files_that_differ_only_in_a_control_character_stay_two_nodes()
    {
        if (OperatingSystem.IsWindows()) return; // Windows file names cannot hold control characters
        var g = await Scan(r =>
        {
            Write(r, "gen/a\u0001b.ts", "export const one = 1;\n");
            Write(r, "gen/a\u0002b.ts", "export const two = 2;\n");
        });
        Assert.Equal(2, g.Nodes.Count(n => n.Kind == "file" && n.Extractor == "frontend-ts" && n.Name.StartsWith("a�b", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Two_nested_paths_over_600_chars_that_differ_after_char_512_stay_two_nodes()
    {
        string Deep(char last) => string.Join("/", "gen", new string('d', 200), new string('e', 200), new string('f', 190) + new string(last, 10)) + "/x.ts";
        Assert.True(Deep('a').Length > 600);
        var g = await Scan(r =>
        {
            Write(r, Deep('a'), "export const one = 1;\n");
            Write(r, Deep('b'), "export const two = 2;\n");
        });
        Assert.Equal(2, g.Nodes.Count(n => n.Kind == "file" && n.Extractor == "frontend-ts" && n.Name == "x.ts"));
    }

    [Fact]
    public async Task Two_600_char_function_names_in_one_file_stay_two_nodes()
    {
        var a = new string('n', 590) + "AAAAAAAAAA";
        var b = new string('n', 590) + "BBBBBBBBBB";
        var g = await Scan(r => Write(r, "gen/long.ts", $"export function {a}() {{ return 1; }}\nexport function {b}() {{ return 2; }}\n"));
        Assert.Equal(2, g.Nodes.Count(n => n.Kind == "callable" && n.Id.StartsWith("ts::gen/long.ts#nnnnnn", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task A_lone_surrogate_in_a_string_literal_and_an_import_specifier_keeps_the_other_facts()
    {
        var g = await Scan(r =>
        {
            // "\ud800" (lone high surrogate) as a raw UTF-16 escape in the source text, plus a call that uses it.
            Write(r, "gen/lone.ts", "import { x } from \"./missing\\ud800name\";\nexport const s = \"a\\ud800b\";\nexport function usesIt() { return fetch(\"/api/x\\ud800y\"); }\n");
            Write(r, "gen/lone2.ts", "export const raw = \"" + "é" + "\";\nexport function member() { return 2; }\n");
        });
        Assert.Contains(g.Nodes, n => n.Id.StartsWith("ts::gen/lone.ts#usesIt", StringComparison.Ordinal));
        Assert.Contains(g.Nodes, n => n.Id == "ts::gen/lone2.ts#member");
    }

    [Fact]
    public async Task A_type_and_a_value_with_the_same_name_do_not_collide()
    {
        var g = await Scan(r => Write(r, "gen/same.ts", "export type Same = { a: number };\nexport const Same = 1;\nexport interface Twin { b: string }\nexport function Twin() { return 1; }\n"));
        // Node keeps the first declaration (the interface) and reports the dropped function; the answer stays valid.
        Assert.Single(g.Nodes, n => n.Id == "ts::gen/same.ts#Same");
        Assert.Single(g.Nodes, n => n.Id == "ts::gen/same.ts#Twin" && n.Kind == "type");
        Assert.Contains(g.Diagnostics, d => d.Code == "frontend.duplicate-symbol" && d.Span?.FilePath == "gen/same.ts");
    }
}
