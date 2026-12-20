using System.Diagnostics;
using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

public sealed class HistoryInsightsCommandTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    [Fact]
    public async Task Insights_with_a_local_git_repo_embeds_history_and_keeps_the_snapshot_immutable()
    {
        var snapshotDir = WriteSnapshot();
        var expectedSourceId = SnapshotReader.Read(snapshotDir).Manifest.Id.Value;
        var repo = CreateRepository();
        var graphBefore = File.ReadAllBytes(Path.Combine(snapshotDir, "graph.jsonl"));
        var manifestBefore = File.ReadAllBytes(Path.Combine(snapshotDir, "manifest.json"));

        var first = await CliHarness.Run("insights", snapshotDir, "--repo", repo);
        var second = await CliHarness.Run("insights", snapshotDir, "--repo", repo);

        Assert.Equal(0, first.Code);
        Assert.Equal(first.Out, second.Out);
        using (var doc = JsonDocument.Parse(first.Out))
        {
            var root = doc.RootElement;
            var sourceId = root.GetProperty("sourceSnapshotId").GetString();
            var insightId = root.GetProperty("insightId").GetString();
            Assert.Equal(expectedSourceId, sourceId);
            Assert.Equal(64, insightId!.Length);
            var history = root.GetProperty("history");
            Assert.Equal("history/1", history.GetProperty("schema").GetString());
            Assert.Equal(64, history.GetProperty("digest").GetString()!.Length);
            Assert.Equal(2, history.GetProperty("commits").GetInt32());
            Assert.Equal(["src/app/A.cs"], history.GetProperty("files").EnumerateArray().Select(f => f.GetProperty("path").GetString()));
            Assert.Equal("path:src", history.GetProperty("modules")[0].GetProperty("module").GetString());
            Assert.StartsWith("author:", history.GetProperty("files")[0].GetProperty("authors")[0].GetProperty("author").GetString());
            Assert.False(root.TryGetProperty("historyDiagnostics", out _));
        }

        WriteFile(repo, "src/app/A.cs", "one\ntwo\nthree\n");
        Git(repo, CommitEnv("Bob", "bob@example.com", "2026-02-01T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Bob", "bob@example.com", "2026-02-01T00:00:00+00:00"), "commit", "-q", "-m", "second");

        var after = await CliHarness.Run("insights", snapshotDir, "--repo", repo);
        Assert.Equal(0, after.Code);
        using (var firstDoc = JsonDocument.Parse(first.Out))
        using (var afterDoc = JsonDocument.Parse(after.Out))
        {
            Assert.Equal(firstDoc.RootElement.GetProperty("sourceSnapshotId").GetString(),
                afterDoc.RootElement.GetProperty("sourceSnapshotId").GetString());
            Assert.NotEqual(firstDoc.RootElement.GetProperty("insightId").GetString(),
                afterDoc.RootElement.GetProperty("insightId").GetString());
            Assert.NotEqual(firstDoc.RootElement.GetProperty("history").GetProperty("digest").GetString(),
                afterDoc.RootElement.GetProperty("history").GetProperty("digest").GetString());
        }

        Assert.Equal(graphBefore, File.ReadAllBytes(Path.Combine(snapshotDir, "graph.jsonl")));
        Assert.Equal(manifestBefore, File.ReadAllBytes(Path.Combine(snapshotDir, "manifest.json")));
    }

    [Fact]
    public async Task Insights_in_a_non_git_directory_still_exits_0_with_a_history_diagnostic()
    {
        var snapshotDir = WriteSnapshot();
        var expectedSourceId = SnapshotReader.Read(snapshotDir).Manifest.Id.Value;
        var plain = Path.Combine(CliHarness.TempDir(), "plain");
        Directory.CreateDirectory(plain);

        var result = await CliHarness.Run("insights", snapshotDir, "--repo", plain);

        Assert.Equal(0, result.Code);
        using var doc = JsonDocument.Parse(result.Out);
        var root = doc.RootElement;
        Assert.Equal("insights/1", root.GetProperty("schema").GetString());
        Assert.Equal(expectedSourceId, root.GetProperty("sourceSnapshotId").GetString());
        Assert.False(root.TryGetProperty("history", out _));
        Assert.Contains(root.GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("code").GetString() == "history.git-unavailable");
    }

    [Fact]
    public async Task Insights_with_history_config_and_out_writes_the_file()
    {
        var snapshotDir = WriteSnapshot();
        var repo = CreateRepository();
        var outFile = Path.Combine(CliHarness.TempDir(), "nested", "insights.json");
        var historyConfig = WriteTempFile("history.json", """
            {"schema":"history/1","authorMode":"name","maxCommits":10}
            """);

        var result = await CliHarness.Run("insights", snapshotDir, "--repo", repo,
            "--history-config", historyConfig, "--out", outFile);

        Assert.Equal(0, result.Code);
        Assert.Equal(Path.GetFullPath(outFile), result.Out.Trim());
        using var doc = JsonDocument.Parse(File.ReadAllText(outFile, Encoding.UTF8));
        Assert.Equal("Alice", doc.RootElement.GetProperty("history").GetProperty("files")[0]
            .GetProperty("authors")[0].GetProperty("author").GetString());
        Assert.Equal("\n", result.Out.EndsWith('\n') ? "\n" : "");
    }

    [Fact]
    public async Task Insights_rejects_invalid_history_config_and_bad_flag_combinations_with_exit_2()
    {
        var snapshotDir = WriteSnapshot();
        var repo = CreateRepository();
        var badConfig = WriteTempFile("bad-history.json", "{ not json");

        var invalid = await CliHarness.Run("insights", snapshotDir, "--repo", repo, "--history-config", badConfig);
        var requiresRepo = await CliHarness.Run("insights", snapshotDir, "--history-config", badConfig);
        var missingValue = await CliHarness.Run("insights", snapshotDir, "--repo");
        var unknown = await CliHarness.Run("insights", snapshotDir, "--unknown");

        Assert.Equal(2, invalid.Code);
        Assert.Equal("", invalid.Out);
        Assert.Contains("Invalid history config", invalid.Err, StringComparison.Ordinal);
        Assert.Equal(2, requiresRepo.Code);
        Assert.Equal("", requiresRepo.Out);
        Assert.NotEmpty(requiresRepo.Err);
        Assert.Equal(2, missingValue.Code);
        Assert.Equal(2, unknown.Code);
        Assert.Equal("", unknown.Out);
    }

    private static string WriteSnapshot()
    {
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var nodes = new[]
        {
            new Node("file:src/app/A.cs", NodeKinds.File, "A.cs", new SourceSpan("src/app/A.cs", 1, 1, 4, 1), "test", "1.0", NoFacets),
            new Node("callable:app", NodeKinds.Callable, "App.Run", new SourceSpan("src/app/A.cs", 2, 1, 2, 20), "test", "1.0", NoFacets),
        };
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes, [], []));
        var graph = builder.Build();
        var inputs = new SnapshotInputs(
            new SortedDictionary<string, string>(StringComparer.Ordinal) { ["test"] = "1.0" },
            "cfg-test", null);
        SnapshotWriter.Write(graph, inputs, dir);
        return dir;
    }

    private static string WriteTempFile(string name, string content)
    {
        var path = Path.Combine(CliHarness.TempDir(), name);
        File.WriteAllText(path, content, new UTF8Encoding(false));
        return path;
    }

    private static string CreateRepository()
    {
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(Path.Combine(repo, "src", "app"));
        Git(repo, null, "init", "-q");
        WriteFile(repo, "src/app/A.cs", "one\n");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-01T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-01T00:00:00+00:00"), "commit", "-q", "-m", "first");
        WriteFile(repo, "src/app/A.cs", "one\ntwo\n");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-02T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-02T00:00:00+00:00"), "commit", "-q", "-m", "second");
        return repo;
    }

    private static void WriteFile(string repo, string relative, string content) =>
        File.WriteAllText(Path.Combine(repo, relative), content, new UTF8Encoding(false));

    private static Dictionary<string, string> CommitEnv(string name, string email, string date) => new()
    {
        ["GIT_AUTHOR_NAME"] = name,
        ["GIT_AUTHOR_EMAIL"] = email,
        ["GIT_COMMITTER_NAME"] = name,
        ["GIT_COMMITTER_EMAIL"] = email,
        ["GIT_AUTHOR_DATE"] = date,
        ["GIT_COMMITTER_DATE"] = date,
    };

    private static void Git(string repo, Dictionary<string, string>? env, params string[] args)
    {
        var start = new ProcessStartInfo
        {
            FileName = "git",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(repo);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        foreach (var pair in env ?? new Dictionary<string, string>()) start.Environment[pair.Key] = pair.Value;
        using var process = Process.Start(start) ?? throw new InvalidOperationException("git did not start");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        Task.WaitAll(stdout, stderr);
        Assert.True(process.ExitCode == 0, $"git {string.Join(' ', args)} failed ({process.ExitCode}): {stderr.Result}");
    }
}
