using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>Fix run B: hostile tsconfig nesting, a BOM, and a long import chain, through the real CLI with real Node.</summary>
public class E2EFixRunBTests
{
    private const string Ok = "export function ok(): number { return 1; }\n";

    private static string NewRepo(params (string Path, string Text)[] files) => NewRepo(new UTF8Encoding(false), files);

    private static string NewRepo(Encoding encoding, params (string Path, string Text)[] files)
    {
        ToolchainSetup.Require();
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(repo);
        foreach (var (path, text) in files)
        {
            var full = Path.Combine(repo, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text, encoding);
        }
        return repo;
    }

    private static async Task<Graph> Scan(string repo)
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap], null, 120_000);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        var g = E2ESupport.ReadGraph(snap);
        Assert.DoesNotContain(g.Diagnostics, d => d.Code is "frontend.node-protocol" or "frontend.node-failed" or "frontend.node-timeout" or "isolation.worker-crashed");
        return g;
    }

    [Fact]
    public async Task A_tsconfig_of_3000_open_brackets_keeps_every_fact()
    {
        var repo = NewRepo(("a.ts", Ok), ("tsconfig.json", new string('[', 3000)));
        var g = await Scan(repo);
        Assert.Contains(g.Nodes, n => n.Id == "ts::a.ts#ok");
    }

    [Fact]
    public async Task A_BOM_does_not_shift_spans_or_callsite_ids()
    {
        const string text = "export function f() { return fetch(\"/api/x\"); }\n";
        var repo = NewRepo(("plain.ts", text));
        File.WriteAllText(Path.Combine(repo, "bom.ts"), text, new UTF8Encoding(true));
        Assert.Equal(0xEF, File.ReadAllBytes(Path.Combine(repo, "bom.ts"))[0]);
        var g = await Scan(repo);
        var bom = g.Nodes.Single(n => n.Id == "ts::bom.ts#f").Span!;
        var plain = g.Nodes.Single(n => n.Id == "ts::plain.ts#f").Span!;
        Assert.Equal(1, bom.StartLine);
        Assert.Equal(1, bom.StartColumn);
        Assert.Equal(plain with { FilePath = "bom.ts" }, bom);
        var bomCall = Assert.Single(g.Nodes, n => n.Id.StartsWith("callsite::bom.ts#", StringComparison.Ordinal));
        var plainCall = Assert.Single(g.Nodes, n => n.Id.StartsWith("callsite::plain.ts#", StringComparison.Ordinal));
        Assert.Equal(plainCall.Id["callsite::plain.ts#".Length..], bomCall.Id["callsite::bom.ts#".Length..]);
    }

    [Fact]
    public async Task A_long_import_chain_keeps_the_calls_edge()
    {
        const int length = 6000;
        var files = new List<(string, string)>
        {
            ("a.ts", "import './f0';\nexport function ok(): number { return 1; }\nexport function g() { return ok(); }\n"),
        };
        for (var i = 0; i < length; i++)
            files.Add(($"f{i}.ts", i + 1 < length ? $"import './f{i + 1}';\n" : "export {};\n"));
        var repo = NewRepo([.. files]);
        var g = await Scan(repo);
        Assert.Contains(g.Nodes, n => n.Id == "ts::a.ts#ok");
        Assert.Contains(g.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "ts::a.ts#g" && e.To == "ts::a.ts#ok");
    }
}
