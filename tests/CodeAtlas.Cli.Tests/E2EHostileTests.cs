using System.Diagnostics;
using System.Text;
using CodeAtlas.Analyzers.Frontend;
using CodeAtlas.Core;
using CodeAtlas.Isolation;

namespace CodeAtlas.Cli.Tests;

/// <summary>Hostile and broken input through the real CLI (default isolated scan, real Node unless a fake node is named).</summary>
public class E2EHostileTests
{
    private static async Task<(ChildResult Run, Graph Graph)> ScanRepo(Action<string> addFiles, Dictionary<string, string?>? env = null, params string[] flags)
    {
        ToolchainSetup.Require();
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        addFiles(repo);
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        var r = await E2ESupport.RunChild(["scan", repo, "--out", snap, .. flags], env);
        Assert.True(r.Code == 0, $"exit {r.Code}: {r.Err}");
        Assert.Matches("^[0-9a-f]{64}$", r.Out.Trim());
        return (r, E2ESupport.ReadGraph(snap));
    }

    private static void Write(string repo, string path, string text)
    {
        var full = Path.Combine(repo, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static void OtherFactsPresent(Graph g, bool frontend)
    {
        Assert.Contains(g.Nodes, n => n.Id == "endpoint::GET /api/orders"); // C# analyzer
        Assert.Contains(g.Nodes, n => n.Kind == "type" && n.Extractor == "csharp-roslyn");
        if (frontend) Assert.Contains(g.Nodes, n => n.Id == "ts::src/types.ts#Order");
    }

    [Fact]
    public async Task Syntax_error_file_gives_a_diagnostic_and_is_still_analyzed()
    {
        var (_, g) = await ScanRepo(r => Write(r, "gen/bad.ts", "export function ok() { return 1; }\nexport const x = ;\nclass {{{\n"));
        var d = Assert.Single(g.Diagnostics, d => d.Code == "frontend.syntax-error");
        Assert.Equal("gen/bad.ts", d.Span?.FilePath);
        Assert.Contains(g.Nodes, n => n.Id == "file::gen/bad.ts");
        OtherFactsPresent(g, true);
    }

    [Fact]
    public async Task File_over_one_mebibyte_is_skipped_with_a_diagnostic()
    {
        var (_, g) = await ScanRepo(r => Write(r, "gen/big.ts", "export const a = 1;\n" + new string(' ', 1024 * 1024 + 10)));
        var d = Assert.Single(g.Diagnostics, d => d.Code == "frontend.source-too-large");
        Assert.Equal("gen/big.ts", d.Span?.FilePath);
        Assert.DoesNotContain(g.Nodes, n => n.Id == "file::gen/big.ts");
        OtherFactsPresent(g, true);
    }

    [Fact]
    public async Task Declaration_file_gives_no_node_and_no_diagnostic()
    {
        var (_, g) = await ScanRepo(r => Write(r, "gen/extra.d.ts", "declare const legacy2: number;\n"));
        Assert.DoesNotContain(g.Nodes, n => n.Id.Contains("extra.d.ts"));
        Assert.DoesNotContain(g.Diagnostics, d => d.Code.StartsWith("frontend."));
        OtherFactsPresent(g, true);
    }

    [Fact]
    public async Task Vue_file_without_script_gives_a_component_and_vue_no_script()
    {
        var (_, g) = await ScanRepo(r => Write(r, "gen/Empty.vue", "<template><div>hi</div></template>\n"));
        var d = Assert.Single(g.Diagnostics, d => d.Code == "frontend.vue-no-script");
        Assert.Equal("gen/Empty.vue", d.Span?.FilePath);
        Assert.Contains(g.Nodes, n => n.Id == "vue::gen/Empty.vue");
        OtherFactsPresent(g, true);
    }

    [Fact]
    public async Task Vue_file_with_invalid_template_gives_a_parse_diagnostic_and_keeps_the_script()
    {
        var (_, g) = await ScanRepo(r => Write(r, "gen/Broken.vue", "<script setup lang=\"ts\">\nexport const keep = 1;\n</script>\n<template><div><span></div></template>\n"));
        var d = Assert.Single(g.Diagnostics, d => d.Code == "frontend.vue-parse-error");
        Assert.Equal("gen/Broken.vue", d.Span?.FilePath);
        Assert.Contains(g.Nodes, n => n.Id == "vue::gen/Broken.vue");
        OtherFactsPresent(g, true);
    }

    [Fact]
    public async Task Twenty_thousand_and_one_files_give_too_many_files_and_stay_fast()
    {
        var clock = Stopwatch.StartNew();
        var (_, g) = await ScanRepo(r =>
        {
            for (var i = 0; i < 20_001; i++) Write(r, $"many/d{i % 100}/f{i}.ts", $"export const v{i} = {i};\n");
        });
        var seconds = clock.Elapsed.TotalSeconds;
        Console.WriteLine($"20,001 files: {seconds:F1} s");
        Assert.Single(g.Diagnostics, d => d.Code == "frontend.too-many-files");
        OtherFactsPresent(g, false);
        Assert.True(seconds < 180, $"took {seconds:F1} s (over 180 s)");
    }

    [Theory]
    [InlineData("crash", "frontend.node-failed")]
    [InlineData("garbage", "frontend.node-protocol")]
    public async Task Fake_node_that_crashes_or_prints_garbage_gives_one_diagnostic(string kind, string code)
    {
        using var fake = new FakeNodeDir(kind);
        var (_, g) = await ScanRepo(_ => { }, new() { ["CODEATLAS_NODE"] = fake.NodePath });
        Assert.Single(g.Diagnostics, d => d.Code == code);
        Assert.DoesNotContain(g.Nodes, n => n.Extractor == "frontend-ts");
        OtherFactsPresent(g, false);
    }

    [Fact]
    public async Task Hanging_fake_node_is_killed_at_the_deadline_and_no_process_stays()
    {
        using var fake = new FakeNodeDir("hang");
        var (run, g) = await ScanRepo(_ => { }, new() { ["CODEATLAS_NODE"] = fake.NodePath }, "--deadline", "5");
        try
        {
            Assert.True(run.Seconds < 15, $"took {run.Seconds:F1} s");
            Assert.Contains(g.Diagnostics, d => d.Code == "isolation.worker-timeout" && d.Message.Contains("frontend-ts"));
            OtherFactsPresent(g, false);
            Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(fake.SleepPattern).Count == 0 && E2ESupport.Pids(Path.GetFileName(fake.Dir)).Count == 0, 3_000),
                "fake node or its sleep child is still alive");
        }
        finally { E2ESupport.KillAll(fake.SleepPattern); E2ESupport.KillAll(Path.GetFileName(fake.Dir)); }
    }

    [Fact]
    public async Task Cancel_through_cli_app_kills_the_hanging_node_and_returns_130()
    {
        ToolchainSetup.Require();
        using var fake = new FakeNodeDir("hang");
        var cli = Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll");
        // env sets CODEATLAS_NODE for the worker only; the test process environment stays untouched.
        var launcher = new WorkerLauncher("/usr/bin/env", ["CODEATLAS_NODE=" + fake.NodePath, Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet", cli]);
        var pipeline = new ScanPipeline([new ProcessAnalyzer(new FrontendAnalyzer(), launcher, new IsolationOptions(TimeSpan.FromSeconds(120)))], []);
        var repo = CliHarness.CopyOf(E2ESupport.VueTsRoot, "vue-ts");
        using var cts = new CancellationTokenSource();
        var run = Task.Run(() => CliApp.RunAsync(["scan", repo, "--out", Path.Combine(CliHarness.TempDir(), "s")], new StringReader(""), new StringWriter(), new StringWriter(), pipeline, cts.Token));
        try
        {
            Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(fake.SleepPattern).Count > 0, 60_000), "fake node never started");
            var clock = Stopwatch.StartNew();
            cts.Cancel();
            Assert.Equal(130, await run.WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.True(clock.Elapsed.TotalSeconds < 15);
            Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(fake.SleepPattern).Count == 0 && E2ESupport.Pids(Path.GetFileName(fake.Dir)).Count == 0, 5_000),
                "fake node or its sleep child is still alive");
        }
        finally { E2ESupport.KillAll(fake.SleepPattern); E2ESupport.KillAll(Path.GetFileName(fake.Dir)); }
    }
}
