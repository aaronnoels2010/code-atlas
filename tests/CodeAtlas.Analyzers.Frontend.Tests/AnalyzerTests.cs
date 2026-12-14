using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend.Tests;

public class AnalyzerTests
{
    private static GraphFragment Run(FakeNode fake, params string[] paths) =>
        new FrontendAnalyzer(fake.Options()).Analyze(fake.Order(paths));

    private static string Code(GraphFragment f) => Assert.Single(f.Diagnostics).Code;

    private static readonly string Valid = MapperTests.Answer(nodes: MapperTests.N("file::src/a.ts"));

    [Fact]
    public void Valid_answer_maps_to_a_fragment()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var f = Run(fake);
        Assert.Empty(f.Diagnostics);
        var n = Assert.Single(f.Nodes);
        Assert.Equal("0.1.0+ts5.9.3+vue3.5.47", n.ExtractorVersion);
    }

    [Fact]
    public void Request_names_files_limits_and_toolchain_and_the_command_is_an_argument_list()
    {
        using var fake = new FakeNode("pwd > \"$(dirname \"$0\")/pwd.txt\"\nenv > \"$(dirname \"$0\")/env.txt\"\nfor a in \"$@\"; do echo \"$a\"; done > \"$(dirname \"$0\")/args.txt\"\n" + FakeNode.PrintsAnswer(Valid));
        var old = Environment.GetEnvironmentVariable("NODE_OPTIONS");
        Environment.SetEnvironmentVariable("NODE_OPTIONS", "--require /evil.js");
        try { Run(fake, "src/z.ts", "src/a.ts"); }
        finally { Environment.SetEnvironmentVariable("NODE_OPTIONS", old); }

        using var req = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fake.File_("request.json")));
        var root = req.RootElement;
        Assert.Equal(1, root.GetProperty("protocol").GetInt32());
        Assert.Equal(fake.Dir, root.GetProperty("repoRoot").GetString());
        Assert.Equal(fake.ToolchainDir, root.GetProperty("toolchainDir").GetString());
        Assert.Equal(new[] { "src/a.ts", "src/z.ts" }, root.GetProperty("files").EnumerateArray().Select(x => x.GetProperty("path").GetString()).ToArray());
        Assert.Equal("typescript", root.GetProperty("files")[0].GetProperty("language").GetString());
        var limits = root.GetProperty("limits");
        Assert.Equal(1048576, limits.GetProperty("maxFileBytes").GetInt32());
        Assert.Equal(20000, limits.GetProperty("maxFiles").GetInt32());
        Assert.Equal(20000, limits.GetProperty("maxCalls").GetInt32());
        Assert.Equal(200, limits.GetProperty("maxDiagnosticsPerCode").GetInt32());

        Assert.Equal(new[] { "--max-old-space-size=3072", Path.GetFullPath("analyze.mjs") }, File.ReadAllLines(fake.File_("args.txt"))); // the script path is absolute
        Assert.Equal(Path.GetFileName(fake.Dir), Path.GetFileName(File.ReadAllText(fake.File_("pwd.txt")).Trim())); // /var is a link to /private/var on macOS
        var env = File.ReadAllLines(fake.File_("env.txt"));
        Assert.DoesNotContain(env, l => l.StartsWith("NODE_OPTIONS="));
        Assert.Contains("NO_COLOR=1", env);
    }

    [Fact]
    public void Exit_code_not_zero_gives_node_failed_with_the_stderr()
    {
        using var fake = new FakeNode("cat >/dev/null\necho boom >&2\nexit 3");
        var f = Run(fake);
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("frontend.node-failed", d.Code);
        Assert.Contains("3", d.Message);
        Assert.Contains("boom", d.Message);
        Assert.Empty(f.Nodes);
    }

    [Fact]
    public void Garbage_on_stdout_gives_node_protocol()
    {
        using var fake = new FakeNode("cat >/dev/null\necho 'hello, this is not json'");
        Assert.Equal("frontend.node-protocol", Code(Run(fake)));
    }

    [Fact]
    public void Wrong_protocol_or_bad_element_gives_node_protocol_and_no_partial_facts()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(MapperTests.Answer(nodes: MapperTests.N("a") + "," + MapperTests.N("b", "weird"))));
        var f = Run(fake);
        Assert.Equal("frontend.node-protocol", Code(f));
        Assert.Empty(f.Nodes);
    }

    [Fact]
    public void Endless_output_over_the_cap_gives_node_protocol_and_the_process_is_killed()
    {
        using var fake = new FakeNode("cat >/dev/null &\nyes aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa");
        var sw = Stopwatch.StartNew();
        var f = new FrontendAnalyzer(fake.Options(max: 10_000)).Analyze(fake.Order());
        Assert.Equal("frontend.node-protocol", Code(f));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20));
    }

    [Fact]
    public void Output_exactly_at_the_cap_is_accepted_and_one_byte_more_is_not()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var size = Valid.Length + 1; // text plus newline, ASCII only
        Assert.Empty(new FrontendAnalyzer(fake.Options(max: size)).Analyze(fake.Order()).Diagnostics);
        Assert.Equal("frontend.node-protocol", Code(new FrontendAnalyzer(fake.Options(max: size - 1)).Analyze(fake.Order())));
    }

    [Fact]
    public void Long_stderr_is_capped_to_a_tail_and_an_ignored_request_does_not_block()
    {
        using var fake = new FakeNode("head -c 200000 /dev/zero | tr '\\0' 'e' >&2\necho TAIL_END >&2\nexit 4");
        var order = fake.Order();
        var big = new WorkOrder(order.RepoRoot, Enumerable.Range(0, 20000).Select(i => new ScannedFile($"src/long/path/to/file{i}.ts", "typescript", "h", 1)).ToList(), []);
        var d = Assert.Single(new FrontendAnalyzer(fake.Options()).Analyze(big).Diagnostics);
        Assert.Equal("frontend.node-failed", d.Code);
        Assert.Contains("TAIL_END", d.Message);
        Assert.True(d.Message.Length < 4096 + 200, d.Message.Length.ToString());
    }

    [Fact]
    public void Old_node_gives_node_too_old()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid), version: "v16.0.0");
        var f = Run(fake);
        Assert.Equal("frontend.node-too-old", Code(f));
        Assert.Contains("16", f.Diagnostics[0].Message);
        Assert.Empty(f.Nodes);
    }

    [Fact]
    public void Node_18_is_accepted()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid), version: "v18.0.0");
        Assert.Empty(Run(fake).Diagnostics);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Missing_or_unrunnable_node_gives_node_missing(bool exists)
    {
        using var fake = new FakeNode("exit 0", version: "banana");
        var path = exists ? fake.Path_ : Path.Combine(fake.Dir, "no-such-node");
        var f = new FrontendAnalyzer(new FrontendOptions(path, fake.ToolchainDir, "analyze.mjs")).Analyze(fake.Order());
        Assert.Equal("frontend.node-missing", Code(f));
    }

    [Fact]
    public void Toolchain_folder_without_typescript_gives_toolchain_missing()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var empty = Path.Combine(fake.Dir, "empty"); Directory.CreateDirectory(empty);
        var f = new FrontendAnalyzer(new FrontendOptions(fake.Path_, empty, "analyze.mjs")).Analyze(fake.Order());
        var d = Assert.Single(f.Diagnostics);
        Assert.Equal("frontend.toolchain-missing", d.Code);
        Assert.Contains("npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node", d.Message);
    }

    [Fact]
    public void Vue_files_without_compiler_sfc_give_file_nodes_only_and_typescript_is_still_analyzed()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(MapperTests.Answer(nodes: MapperTests.N("file::src/a.ts"), vue: "null")), vueSfc: false);
        var f = Run(fake, "src/a.ts", "src/B.vue");
        Assert.Equal("frontend.vue-compiler-missing", Code(f));
        var vue = f.Nodes.Single(n => n.Id == "file::src/B.vue");
        Assert.Equal((NodeKinds.File, "B.vue", "vue"), (vue.Kind, vue.Name, vue.Facets["core.language"]));
        Assert.Contains(f.Nodes, n => n.Id == "file::src/a.ts");
        Assert.DoesNotContain(f.Nodes, n => n.Id.StartsWith("vue::"));
        Assert.DoesNotContain("B.vue", File.ReadAllText(fake.File_("request.json")));
    }

    [Fact]
    public void Vue_files_when_the_answer_says_vueSfc_null_are_handled_the_same_way()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(MapperTests.Answer(nodes: MapperTests.N("file::src/a.ts"), vue: "null")));
        var f = Run(fake, "src/a.ts", "src/B.vue");
        Assert.Equal("frontend.vue-compiler-missing", Code(f));
        Assert.Contains(f.Nodes, n => n.Id == "file::src/B.vue");
    }

    [Fact]
    public void Only_vue_files_and_no_compiler_gives_no_node_run()
    {
        using var fake = new FakeNode("touch \"$(dirname \"$0\")/ran\"\nexit 9", vueSfc: false);
        var f = Run(fake, "src/B.vue");
        Assert.Equal("frontend.vue-compiler-missing", Code(f));
        Assert.False(File.Exists(fake.File_("ran")));
    }

    [Fact]
    public void CanAnalyze_needs_a_typescript_or_vue_file()
    {
        var a = new FrontendAnalyzer();
        ScannedFile F(string p, string l) => new(p, l, "h", 1);
        Assert.True(a.CanAnalyze(new WorkOrder("/r", [F("a.ts", "typescript")], [])));
        Assert.True(a.CanAnalyze(new WorkOrder("/r", [F("a.vue", "vue")], [])));
        Assert.False(a.CanAnalyze(new WorkOrder("/r", [F("a.js", "javascript"), F("a.cs", "csharp")], [])));
        Assert.Equal(("frontend-ts", "0.1.0"), (a.Id, a.Version));
    }

    [Fact]
    public void Files_of_an_extra_root_are_not_sent_to_node_and_give_one_diagnostic()
    {
        var order = new WorkOrder("/r", [new ScannedFile("share/a.ts", "typescript", "h", 1), new ScannedFile("share/b.vue", "vue", "h", 1)], [],
            Roots: new Dictionary<string, string> { ["share"] = "/srv/share" });
        var fragment = new FrontendAnalyzer().Analyze(order);

        Assert.Empty(fragment.Nodes);
        var d = Assert.Single(fragment.Diagnostics);
        Assert.Equal("frontend.extra-root-skipped", d.Code);
        Assert.Contains("2 TypeScript", d.Message);
    }

    [Fact]
    public void Cancel_kills_the_whole_process_tree_and_throws()
    {
        if (OperatingSystem.IsWindows()) return; // $$ and $! in an MSYS sh are not Windows process ids
        using var fake = new FakeNode("cat >/dev/null &\nsleep 300 &\necho $! > \"$(dirname \"$0\")/child.pid\"\necho $$ > \"$(dirname \"$0\")/self.pid\"\nwait");
        using var cts = new CancellationTokenSource();
        var task = Task.Run(() => new FrontendAnalyzer(fake.Options()).Analyze(fake.Order(), cts.Token));
        var pidFile = fake.File_("self.pid");
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while ((!File.Exists(pidFile) || !File.Exists(fake.File_("child.pid"))) && DateTime.UtcNow < deadline) Thread.Sleep(20);
        Thread.Sleep(100);
        var pids = new[] { "self.pid", "child.pid" }.Select(n => int.Parse(File.ReadAllText(fake.File_(n)).Trim())).ToArray();
        Assert.All(pids, p => Assert.True(Alive(p)));

        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => { try { task.Wait(); } catch (AggregateException e) { throw e.InnerException!; } });
        var gone = DateTime.UtcNow.AddSeconds(3);
        while (pids.Any(Alive) && DateTime.UtcNow < gone) Thread.Sleep(20);
        Assert.All(pids, p => Assert.False(Alive(p), $"process {p} is still alive"));
    }

    [Fact]
    public void Cancelled_token_before_start_throws_without_starting_node()
    {
        using var fake = new FakeNode("touch \"$(dirname \"$0\")/ran\"");
        using var cts = new CancellationTokenSource(); cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => new FrontendAnalyzer(fake.Options()).Analyze(fake.Order(), cts.Token));
        Assert.False(File.Exists(fake.File_("ran")));
    }

    private static bool Alive(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return !p.HasExited; }
        catch (ArgumentException) { return false; }
    }

    [Fact]
    public void Stderr_tail_in_node_failed_is_cleaned_and_capped_to_2048_chars_from_the_end()
    {
        using var fake = new FakeNode("printf 'head\\033]0;evil\\007\\n' >&2\nhead -c 3000 /dev/zero | tr '\\0' 'e' >&2\nprintf 'END\\033[31m' >&2\nexit 4");
        var d = Assert.Single(Run(fake).Diagnostics);
        Assert.Equal("frontend.node-failed", d.Code);
        Assert.DoesNotContain(d.Message, c => c < 0x20 || c == 0x7f);
        Assert.Contains("END�[31m", d.Message);
        Assert.True(d.Message.Length < 2048 + 200, d.Message.Length.ToString());
    }

    [Fact]
    public void Default_MaxOutputBytes_is_64_MiB()
    {
        Assert.Equal(64L * 1024 * 1024, new FrontendOptions().MaxOutputBytes);
        using var fake = new FakeNode("exit 0");
        Assert.Equal(64L * 1024 * 1024, fake.Options().MaxOutputBytes);
    }

    [Fact]
    public void Request_carries_the_deadline_and_the_total_source_budget()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        Run(fake);
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fake.File_("request.json")));
        var limits = doc.RootElement.GetProperty("limits");
        Assert.Equal(240_000, limits.GetProperty("deadlineMs").GetInt32());
        Assert.Equal(8_388_608L, limits.GetProperty("maxTotalBytes").GetInt64());
        Assert.Equal(64L * 1024 * 1024 * 3 / 4, limits.GetProperty("maxAnswerBytes").GetInt64());
        Assert.Equal(8_388_608L, new FrontendOptions().MaxTotalBytes);
        Assert.Equal(30_000, new FrontendOptions().NodeKillGraceMs);
        using var fake2 = new FakeNode(FakeNode.PrintsAnswer(Valid));
        new FrontendAnalyzer(fake2.Options() with { NodeDeadlineMs = 1234 }).Analyze(fake2.Order());
        using var doc2 = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fake2.File_("request.json")));
        Assert.Equal(1234, doc2.RootElement.GetProperty("limits").GetProperty("deadlineMs").GetInt32());
    }

    [Fact]
    public void A_failed_version_probe_is_not_cached_but_a_success_is()
    {
        var dir = Path.Combine(Path.GetTempPath(), "atlas-fe-ver-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var counter = Path.Combine(dir, "count");
        var node = FakeNode.WriteNodeScript(dir, $"#!/bin/sh\nif [ -e '{counter}' ]; then echo v20.1.0; echo x >> '{counter}'; exit 0; fi\ntouch '{counter}'\nexit 9\n");
        try
        {
            Assert.Null(NodeRunner.MajorVersion(node));
            Assert.Equal(20, NodeRunner.MajorVersion(node));
            File.Delete(counter); // a later failure must not matter: the success is cached
            Assert.Equal(20, NodeRunner.MajorVersion(node));
        }
        finally { Directory.Delete(dir, true); }
    }

    private static bool HasHostPid(FakeNode fake, FrontendOptions options, ToolchainLocator? locator = null)
    {
        _ = locator is null ? new FrontendAnalyzer(options).Analyze(fake.Order()) : new FrontendAnalyzer(options, locator).Analyze(fake.Order());
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fake.File_("request.json")));
        return doc.RootElement.TryGetProperty("hostPid", out _);
    }

    [Fact]
    public void Request_has_no_hostPid_when_CODEATLAS_NODE_names_the_binary()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var env = new Dictionary<string, string?> { ["CODEATLAS_NODE"] = fake.Path_ };
        var locator = new ToolchainLocator(n => env.GetValueOrDefault(n), AppContext.BaseDirectory);
        Assert.False(HasHostPid(fake, new FrontendOptions(ToolchainDir: fake.ToolchainDir, ScriptPath: "analyze.mjs"), locator));
    }

    [Fact]
    public void Request_has_no_hostPid_when_the_PATH_binary_is_a_script_shim()
    {
        if (OperatingSystem.IsWindows()) return; // a script cannot be named node.exe on Windows
        using var viaPath = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var env = new Dictionary<string, string?> { ["PATH"] = viaPath.Dir };
        var locator = new ToolchainLocator(n => env.GetValueOrDefault(n), AppContext.BaseDirectory);
        Assert.False(HasHostPid(viaPath, new FrontendOptions(ToolchainDir: viaPath.ToolchainDir, ScriptPath: "analyze.mjs"), locator));
    }

    [Fact]
    public void Request_has_no_hostPid_when_NodePath_is_set()
    {
        using var viaOptions = new FakeNode(FakeNode.PrintsAnswer(Valid));
        Assert.False(HasHostPid(viaOptions, viaOptions.Options()));
    }

    [Fact]
    public void Request_has_hostPid_when_the_PATH_binary_is_not_a_script()
    {
        if (OperatingSystem.IsWindows()) return;
        var real = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, "node")).FirstOrDefault(File.Exists);
        Assert.True(real is not null, "Node.js was not found on PATH.");
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var bin = Path.Combine(fake.Dir, "bin");
        Directory.CreateDirectory(bin);
        File.CreateSymbolicLink(Path.Combine(bin, "node"), real!);
        var echoScript = Path.Combine(fake.Dir, "dump.mjs");
        File.WriteAllText(echoScript, $"import fs from 'node:fs'; fs.writeFileSync({System.Text.Json.JsonSerializer.Serialize(fake.File_("request.json"))}, fs.readFileSync(0, 'utf8')); process.stdout.write({System.Text.Json.JsonSerializer.Serialize(Valid)});");
        var env = new Dictionary<string, string?> { ["PATH"] = bin };
        var locator = new ToolchainLocator(n => env.GetValueOrDefault(n), AppContext.BaseDirectory);
        Assert.True(HasHostPid(fake, new FrontendOptions(ToolchainDir: fake.ToolchainDir, ScriptPath: echoScript), locator));
    }

    private static System.Text.Json.JsonElement DeadlineRequest(FrontendOptions options, FakeNode fake, out System.Text.Json.JsonDocument doc)
    {
        var f = new FrontendAnalyzer(options).Analyze(fake.Order());
        doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(fake.File_("request.json")));
        return doc.RootElement.GetProperty("limits");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(int.MinValue)]
    public void An_invalid_NodeDeadlineMs_falls_back_to_the_default(int bad)
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        var limits = DeadlineRequest(fake.Options() with { NodeDeadlineMs = bad }, fake, out var doc);
        using (doc) Assert.Equal(240_000, limits.GetProperty("deadlineMs").GetInt32());
    }

    [Fact]
    public void A_negative_NodeKillGraceMs_falls_back_to_the_default_and_zero_is_allowed()
    {
        using var fake = new FakeNode(FakeNode.PrintsAnswer(Valid));
        Assert.Empty(new FrontendAnalyzer(fake.Options() with { NodeKillGraceMs = int.MinValue }).Analyze(fake.Order()).Diagnostics);
        Assert.Empty(new FrontendAnalyzer(fake.Options() with { NodeKillGraceMs = 0 }).Analyze(fake.Order()).Diagnostics);
    }

    [Fact]
    public void An_invalid_deadline_or_grace_uses_the_default_timeout_for_the_host_kill()
    {
        if (OperatingSystem.IsWindows()) return;
        // Deadline 0 would kill at once with a literal reading; the default gives the fake node time to answer after 1 s.
        using var fake = new FakeNode("sleep 1\n" + FakeNode.PrintsAnswer(Valid));
        var f = new FrontendAnalyzer(fake.Options() with { NodeDeadlineMs = 0, NodeKillGraceMs = int.MinValue }).Analyze(fake.Order());
        Assert.Empty(f.Diagnostics);
    }

    [Fact]
    public async Task A_node_that_outlives_deadline_plus_grace_is_killed_with_its_tree_and_reported()
    {
        if (OperatingSystem.IsWindows()) return;
        using var fake = new FakeNode("echo $$ > \"$(dirname \"$0\")/self.pid\"\nsleep 300 &\necho $! > \"$(dirname \"$0\")/child.pid\"\nwait");
        var options = fake.Options() with { NodeDeadlineMs = 300, NodeKillGraceMs = 300 };
        var clock = Stopwatch.StartNew();
        var task = Task.Run(() => new FrontendAnalyzer(options).Analyze(fake.Order()));
        try
        {
            Assert.True(await Task.WhenAny(task, Task.Delay(TimeSpan.FromSeconds(15))) == task, "the analyzer did not return after deadline + grace");
            var d = Assert.Single((await task).Diagnostics);
            Assert.Equal("frontend.node-timeout", d.Code);
            Assert.Contains("0.6 s", d.Message);
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), clock.Elapsed.ToString());
        }
        finally
        {
            var pids = new[] { "self.pid", "child.pid" }.Where(n => File.Exists(fake.File_(n))).Select(n => int.Parse(File.ReadAllText(fake.File_(n)).Trim())).ToArray();
            var gone = DateTime.UtcNow.AddSeconds(3);
            while (pids.Any(Alive) && DateTime.UtcNow < gone) Thread.Sleep(20);
            var leftover = pids.Where(Alive).ToArray();
            foreach (var p in leftover) { try { Process.GetProcessById(p).Kill(); } catch (ArgumentException) { } }
            Assert.True(leftover.Length == 0, "orphan processes: " + string.Join(",", leftover));
        }
    }
}
