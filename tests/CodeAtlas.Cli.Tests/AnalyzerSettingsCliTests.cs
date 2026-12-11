using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Isolation;

namespace CodeAtlas.Cli.Tests;

public class AnalyzerSettingsCliTests
{
    /// <summary>A configurable analyzer. Input with a "bad" key gives two problems, "boom" throws, "hostile" gives hostile messages.
    /// Else the canonical JSON is {"keys":N} (it differs from the input).</summary>
    private sealed class FakeConfigurable(string id) : IConfigurableAnalyzer
    {
        public List<IReadOnlyDictionary<string, string>?> Received { get; } = [];
        public List<string> Checked { get; } = [];
        public string Id => id;
        public string Version => "1";
        public string SettingsKey => id;
        public bool CanAnalyze(WorkOrder order) => true;

        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
        {
            Received.Add(order.Settings);
            return new GraphFragment([], [], []);
        }

        public SettingsCheck CheckSettings(string settingsJson)
        {
            Checked.Add(settingsJson);
            using var doc = JsonDocument.Parse(settingsJson);
            var names = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            if (names.Contains("boom")) throw new InvalidOperationException("secret detail /Users/someone/path");
            if (names.Contains("bad")) return SettingsCheck.Problems(["unknown key 'bad'", "second problem"]);
            if (names.Contains("hostile"))
                return SettingsCheck.Problems(["line1\nline2\u0000\u001b[31m", new string('x', 5000), .. Enumerable.Range(0, 100).Select(i => $"p{i}")]);
            if (names.Contains("empty")) return SettingsCheck.Problems([]);
            return SettingsCheck.Ok($"{{\"keys\":{names.Count}}}");
        }
    }

    private sealed class Plain(string id) : IAnalyzer
    {
        public List<IReadOnlyDictionary<string, string>?> Received { get; } = [];
        public string Id => id;
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
        {
            Received.Add(order.Settings);
            return new GraphFragment([], [], []);
        }
    }

    private sealed record Run(int Code, string Out, string Err, string Snapshot);

    private static string Repo(string? config)
    {
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(repo);
        File.WriteAllText(Path.Combine(repo, "a.txt"), "x");
        if (config is not null) File.WriteAllText(Path.Combine(repo, ".codeatlas.json"), config);
        return repo;
    }

    private static async Task<Run> Scan(string? config, params IAnalyzer[] analyzers)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", Repo(config), "--out", dir], new StringReader(""), o, e, new ScanPipeline(analyzers, []), CancellationToken.None);
        return new Run(code, o.ToString(), e.ToString(), dir);
    }

    private static IReadOnlyList<Diagnostic> Diagnostics(Run r) => SnapshotReader.Read(r.Snapshot).Graph.Diagnostics;

    [Fact]
    public async Task No_section_gives_no_settings_and_no_check()
    {
        var a = new FakeConfigurable("alpha");
        var r = await Scan("""{"ignore":["zzz"]}""", a);
        Assert.Equal(0, r.Code);
        Assert.Empty(a.Checked);
        Assert.Null(Assert.Single(a.Received));
    }

    [Fact]
    public async Task The_canonical_json_of_the_analyzer_goes_to_that_analyzer_only()
    {
        var alpha = new FakeConfigurable("alpha");
        var beta = new FakeConfigurable("beta");
        var plain = new Plain("plain");
        var r = await Scan("""{"analyzers":{"beta":{"y":1,"z":2,"w":3},"alpha":{"q":1}}}""", alpha, beta, plain);
        Assert.Equal(0, r.Code);
        var a = Assert.Single(alpha.Received);
        var b = Assert.Single(beta.Received);
        Assert.Equal(new Dictionary<string, string> { ["alpha"] = """{"keys":1}""" }, a);
        Assert.Equal(new Dictionary<string, string> { ["beta"] = """{"keys":3}""" }, b);
        Assert.Null(Assert.Single(plain.Received));
        Assert.Equal("""{"q":1}""", Assert.Single(alpha.Checked));
    }

    [Fact]
    public async Task An_analyzer_without_a_section_gets_no_settings_while_another_has_one()
    {
        var alpha = new FakeConfigurable("alpha");
        var beta = new FakeConfigurable("beta");
        await Scan("""{"analyzers":{"alpha":{}}}""", alpha, beta);
        Assert.NotNull(Assert.Single(alpha.Received));
        Assert.Null(Assert.Single(beta.Received));
        Assert.Empty(beta.Checked);
    }

    [Fact]
    public async Task Problems_give_CFG008_with_all_messages_and_exit_2_before_any_scan_work()
    {
        var a = new FakeConfigurable("alpha");
        var r = await Scan("""{"analyzers":{"alpha":{"bad":1}}}""", a);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG008 analyzers.alpha: unknown key 'bad'", r.Err);
        Assert.Contains("CFG008 analyzers.alpha: second problem", r.Err);
        Assert.Empty(a.Received);
        Assert.Equal("", r.Out);
        Assert.False(Directory.Exists(r.Snapshot));
    }

    [Fact]
    public async Task Problems_of_two_analyzers_are_all_reported()
    {
        var r = await Scan("""{"analyzers":{"alpha":{"bad":1},"beta":{"bad":1}}}""", new FakeConfigurable("alpha"), new FakeConfigurable("beta"));
        Assert.Equal(2, r.Code);
        Assert.Contains("analyzers.alpha: unknown key", r.Err);
        Assert.Contains("analyzers.beta: unknown key", r.Err);
    }

    [Fact]
    public async Task A_throwing_CheckSettings_gives_a_safe_CFG008_not_a_crash()
    {
        var a = new FakeConfigurable("alpha");
        var r = await Scan("""{"analyzers":{"alpha":{"boom":1}}}""", a);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG008 analyzers.alpha:", r.Err);
        Assert.DoesNotContain("secret detail", r.Err);
        Assert.DoesNotContain("/Users/someone", r.Err);
        Assert.DoesNotContain("InvalidOperationException", r.Err);
        Assert.Empty(a.Received);
    }

    [Fact]
    public async Task Hostile_problem_messages_are_cleaned_and_capped()
    {
        var r = await Scan("""{"analyzers":{"alpha":{"hostile":1}}}""", new FakeConfigurable("alpha"));
        Assert.Equal(2, r.Code);
        Assert.DoesNotContain("\u0000", r.Err, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", r.Err, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('x', 600), r.Err);
        var lines = r.Err.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.All(lines, l => Assert.StartsWith("Invalid .codeatlas.json: CFG008 analyzers.alpha: ", l));
        Assert.True(lines.Length <= 51, $"{lines.Length} lines");
    }

    [Fact]
    public async Task A_rejection_without_any_message_still_gives_a_CFG008_line()
    {
        var r = await Scan("""{"analyzers":{"alpha":{"empty":1}}}""", new FakeConfigurable("alpha"));
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG008 analyzers.alpha:", r.Err);
    }

    [Fact]
    public async Task A_shape_problem_in_the_file_gives_CFG007_and_exit_2()
    {
        var a = new FakeConfigurable("alpha");
        var r = await Scan("""{"analyzers":["alpha"]}""", a);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG007", r.Err);
        Assert.Empty(a.Checked);
    }

    [Fact]
    public async Task An_unknown_section_id_gives_one_warning_diagnostic_and_the_scan_goes_on()
    {
        var a = new FakeConfigurable("alpha");
        var r = await Scan("""{"analyzers":{"ghost":{"k":1},"alpha":{"q":1},"phantom":{}}}""", a);
        Assert.Equal(0, r.Code);
        var d = Diagnostics(r).Where(x => x.Code == "scan.config-unknown-analyzer").OrderBy(x => x.Message, StringComparer.Ordinal).ToList();
        Assert.Equal(2, d.Count);
        Assert.Contains("ghost", d[0].Message);
        Assert.Contains("phantom", d[1].Message);
        Assert.All(d, x => Assert.Equal("codeatlas-cli", x.Extractor));
        Assert.NotNull(Assert.Single(a.Received));
    }

    [Fact]
    public async Task A_section_for_an_analyzer_that_takes_no_settings_is_unknown_too_and_that_analyzer_gets_none()
    {
        var p = new Plain("plain");
        var r = await Scan("""{"analyzers":{"plain":{"k":1}}}""", p);
        Assert.Equal(0, r.Code);
        Assert.Single(Diagnostics(r), x => x.Code == "scan.config-unknown-analyzer");
        Assert.Null(Assert.Single(p.Received));
    }

    [Fact]
    public async Task No_unknown_section_gives_no_diagnostic()
    {
        var r = await Scan("""{"analyzers":{"alpha":{}}}""", new FakeConfigurable("alpha"));
        Assert.DoesNotContain(Diagnostics(r), x => x.Code == "scan.config-unknown-analyzer");
    }

    [Fact]
    public async Task The_canonical_json_not_the_raw_input_enters_the_hash()
    {
        // Same canonical ({"keys":2}) from different raw input: same ID. Other canonical: other ID.
        var one = await Scan("""{"analyzers":{"alpha":{"a":1,"b":2}}}""", new FakeConfigurable("alpha"));
        var two = await Scan("""{"analyzers":{"alpha":{"x":"long value","y":[1,2,3]}}}""", new FakeConfigurable("alpha"));
        var three = await Scan("""{"analyzers":{"alpha":{"a":1}}}""", new FakeConfigurable("alpha"));
        Assert.Equal(one.Out, two.Out);
        Assert.NotEqual(one.Out, three.Out);
    }

    [Fact]
    public async Task Key_order_and_whitespace_do_not_change_the_snapshot_id()
    {
        var a = await Scan("""{"ignore":["zzz","yyy"],"analyzers":{"alpha":{"a":1,"b":{"d":1,"c":2}},"ghost":{"k":[1,2],"j":1}}}""", new FakeConfigurable("alpha"));
        var b = await Scan("{\n \"analyzers\" : {\"ghost\":{ \"j\":1, \"k\":[ 1,2 ] },\n  \"alpha\":{\"b\":{\"c\":2,\"d\":1},\"a\":1}},\n \"ignore\":[\"yyy\",\"zzz\",\"zzz\"] }\n", new FakeConfigurable("alpha"));
        Assert.Equal(0, a.Code);
        Assert.Equal(a.Out, b.Out);
    }

    [Theory]
    [InlineData("""{"analyzers":{}}""")]
    [InlineData("""{"ignore":[],"languages":{},"analyzers":{}}""")]
    [InlineData("{}")]
    public async Task No_or_empty_analyzers_gives_the_same_id_as_no_config(string config)
    {
        var none = await Scan(null, new FakeConfigurable("alpha"));
        var r = await Scan(config, new FakeConfigurable("alpha"));
        Assert.Equal(none.Out, r.Out);
    }

    [Fact]
    public async Task A_section_changes_the_id_against_no_section()
    {
        var none = await Scan(null, new FakeConfigurable("alpha"));
        var r = await Scan("""{"analyzers":{"alpha":{"a":1}}}""", new FakeConfigurable("alpha"));
        Assert.NotEqual(none.Out, r.Out);
    }

    [Fact]
    public async Task The_default_pipeline_warns_about_an_unknown_section_and_still_scans()
    {
        var repo = Repo("""{"analyzers":{"no-such-analyzer":{"k":1}}}""");
        var o = new StringWriter();
        var e = new StringWriter();
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var code = await CliApp.RunAsync(["scan", repo, "--out", dir, "--in-process"], new StringReader(""), o, e, CancellationToken.None);
        Assert.Equal(0, code);
        Assert.Single(SnapshotReader.Read(dir).Graph.Diagnostics, d => d.Code == "scan.config-unknown-analyzer");
    }

    [Fact]
    public async Task Bad_settings_are_found_through_the_isolation_wrapper_before_any_process_starts()
    {
        var inner = new FakeConfigurable("alpha");
        var launcher = new WorkerLauncher("/nonexistent/never-started", []);
        var wrapped = new ProcessAnalyzer(inner, launcher, new IsolationOptions(TimeSpan.FromSeconds(5)));
        var r = await Scan("""{"analyzers":{"alpha":{"bad":1}}}""", wrapped);
        Assert.Equal(2, r.Code);
        Assert.Contains("CFG008 analyzers.alpha: unknown key 'bad'", r.Err);
        Assert.Empty(inner.Received);
    }
}
