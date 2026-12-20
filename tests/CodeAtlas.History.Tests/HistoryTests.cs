using System.Diagnostics;
using System.Text;
using CodeAtlas.History;

namespace CodeAtlas.History.Tests;

public sealed class HistoryConfigTests
{
    [Fact]
    public void Empty_config_has_documented_defaults()
    {
        var config = HistoryConfig.Empty;

        Assert.Equal(2000, config.MaxCommits);
        Assert.Equal(50000, config.MaxFiles);
        Assert.Equal(30, config.TimeoutSeconds);
        Assert.True(config.ExcludeBots);
        Assert.Equal("hash", config.AuthorMode);
        Assert.Empty(config.BotNames);
        Assert.Equal(64, config.Hash().Length);
    }

    [Fact]
    public void Parse_sets_values_and_canonicalizes_equivalent_json()
    {
        var a = HistoryConfig.Parse("""
            {"schema":"history/1","maxCommits":50,"maxFiles":100,"timeoutSeconds":7,"excludeBots":false,"botNames":["ci-bot","helper"],"authorMode":"name"}
            """);
        var b = HistoryConfig.Parse("""
            {"authorMode":"name","botNames":["helper","ci-bot"],"excludeBots":false,"timeoutSeconds":7,"maxFiles":100,"maxCommits":50}
            """);

        Assert.Equal(50, a.MaxCommits);
        Assert.Equal(100, a.MaxFiles);
        Assert.Equal(7, a.TimeoutSeconds);
        Assert.False(a.ExcludeBots);
        Assert.Equal(["ci-bot", "helper"], a.BotNames);
        Assert.Equal("name", a.AuthorMode);
        Assert.Equal(a.Canonical(), b.Canonical());
        Assert.Equal(a.Hash(), b.Hash());
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"schema\":\"history/2\"}")]
    [InlineData("{\"unknown\":true}")]
    [InlineData("{\"maxCommits\":0}")]
    [InlineData("{\"maxCommits\":100001}")]
    [InlineData("{\"maxFiles\":0}")]
    [InlineData("{\"maxFiles\":200001}")]
    [InlineData("{\"timeoutSeconds\":0}")]
    [InlineData("{\"timeoutSeconds\":601}")]
    [InlineData("{\"maxCommits\":\"10\"}")]
    [InlineData("{\"excludeBots\":\"yes\"}")]
    [InlineData("{\"authorMode\":\"email\"}")]
    [InlineData("{\"botNames\":[\"\"]}")]
    [InlineData("{\"botNames\":[\"ok\",\"ok\"]}")]
    [InlineData("{\"maxCommits\":1,\"maxCommits\":2}")]
    public void Invalid_config_is_rejected_with_a_safe_code(string json)
    {
        var error = Assert.Throws<HistoryConfigException>(() => HistoryConfig.Parse(json));

        Assert.StartsWith("history.config-", error.Code);
        Assert.DoesNotContain("\n", error.Message);
        Assert.DoesNotContain("not json", error.Message);
    }

    [Fact]
    public void Load_rejects_missing_and_oversized_files()
    {
        var dir = Directory.CreateTempSubdirectory("codeatlas-history-config-");
        try
        {
            var missing = Assert.Throws<HistoryConfigException>(() => HistoryConfig.Load(Path.Combine(dir.FullName, "missing.json")));
            Assert.Equal("history.config-unreadable", missing.Code);

            var tooLarge = Path.Combine(dir.FullName, "large.json");
            File.WriteAllText(tooLarge, new string(' ', HistoryConfig.MaxBytes + 1));
            var error = Assert.Throws<HistoryConfigException>(() => HistoryConfig.Load(tooLarge));
            Assert.Equal("history.config-too-large", error.Code);
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}

public sealed class GitHistoryReaderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("codeatlas-history-test-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Reader_reports_churn_ownership_and_dates_from_a_local_repository()
    {
        var repo = CreateRepository();
        var reader = new GitHistoryReader();
        var result = await reader.ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name"}
            """));

        Assert.Empty(result.Diagnostics);
        var snapshot = Assert.IsType<HistorySnapshot>(result.Snapshot);
        Assert.Equal("history/1", snapshot.Schema);
        Assert.Equal(64, snapshot.Digest.Length);
        Assert.Equal(3, snapshot.Commits);
        Assert.False(snapshot.Truncated);
        Assert.Equal(["src/a.txt", "src/b.txt", "src/c.txt"], snapshot.Files.Select(f => f.Path));

        var a = snapshot.Files[0];
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), a.FirstChange);
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 0, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds(), a.LastChange);
        Assert.Equal(2, a.Commits);
        Assert.Equal(2, a.AddedLines);
        Assert.Equal(1, a.DeletedLines);
        var alice = Assert.Single(a.Authors);
        Assert.Equal("Alice", alice.Author);
        Assert.Equal(2, alice.Commits);

        var b = snapshot.Files[1];
        Assert.Equal(2, b.Commits);
        Assert.Equal(3, b.AddedLines);
        Assert.Equal(0, b.DeletedLines);
        Assert.Equal(["Alice", "Bob"], b.Authors.Select(x => x.Author));
        Assert.Equal([1, 1], b.Authors.Select(x => x.Commits));

        var c = snapshot.Files[2];
        Assert.Equal(1, c.Commits);
        Assert.Equal(1, c.AddedLines);
        Assert.Equal("Bob", Assert.Single(c.Authors).Author);

        Assert.Equal(snapshot.Digest, HistoryJson.ComputeDigest(snapshot));
        Assert.Contains("\"digest\": \"" + snapshot.Digest + "\"", snapshot.ToJson(), StringComparison.Ordinal);
        Assert.Equal(snapshot.ToJson(), snapshot.ToJson());
    }

    [Fact]
    public async Task Reader_is_deterministic_and_digest_depends_on_config_and_history()
    {
        var repo = CreateRepository();
        var reader = new GitHistoryReader();
        var byName = HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name"}
            """);
        var byHash = HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"hash"}
            """);

        var first = await reader.ReadAsync(repo, byName);
        var second = await reader.ReadAsync(repo, byName);
        var hashed = await reader.ReadAsync(repo, byHash);

        Assert.NotNull(first.Snapshot);
        Assert.Equal(first.Snapshot.Digest, second.Snapshot!.Digest);
        Assert.Equal(first.Snapshot.ToJson(), second.Snapshot.ToJson());
        Assert.NotEqual(first.Snapshot.ConfigHash, hashed.Snapshot!.ConfigHash);
        Assert.NotEqual(first.Snapshot.Digest, hashed.Snapshot.Digest);
        Assert.All(hashed.Snapshot.Files.SelectMany(f => f.Authors), x => Assert.StartsWith("author:", x.Author));
    }

    [Fact]
    public async Task Bot_commits_are_excluded_by_default_but_configurable()
    {
        var repo = CreateRepository();
        var reader = new GitHistoryReader();
        var withBots = await reader.ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name","excludeBots":false}
            """));
        var customBotName = await reader.ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name","botNames":["Alice"]}
            """));

        Assert.Equal(4, withBots.Snapshot!.Commits);
        var a = withBots.Snapshot.Files.Single(f => f.Path == "src/a.txt");
        Assert.Equal(3, a.Commits);
        Assert.Equal(["Alice", "dependabot[bot]"], a.Authors.Select(x => x.Author));

        Assert.Equal(1, customBotName.Snapshot!.Commits);
        Assert.Equal(["src/b.txt", "src/c.txt"], customBotName.Snapshot.Files.Select(f => f.Path));
        Assert.All(customBotName.Snapshot.Files.SelectMany(f => f.Authors), x => Assert.Equal("Bob", x.Author));
    }

    [Fact]
    public async Task Reader_truncates_by_commit_and_path_limits_and_reports_it()
    {
        var repo = CreateRepository();
        var reader = new GitHistoryReader();
        var byCommits = await reader.ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name","maxCommits":2}
            """));
        var byFiles = await reader.ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"name","maxFiles":1}
            """));

        Assert.True(byCommits.Snapshot!.Truncated);
        Assert.Contains(byCommits.Diagnostics, d => d.Code == "history.truncated");
        Assert.Equal(["src/b.txt", "src/c.txt"], byCommits.Snapshot.Files.Select(f => f.Path));
        Assert.Equal(1, byCommits.Snapshot.Commits);

        Assert.True(byFiles.Snapshot!.Truncated);
        Assert.Contains(byFiles.Diagnostics, d => d.Code == "history.truncated");
        Assert.Equal(["src/b.txt"], byFiles.Snapshot.Files.Select(f => f.Path));
        var b = Assert.Single(byFiles.Snapshot.Files);
        Assert.Equal(2, b.Commits);
        Assert.Equal(3, b.AddedLines);
    }

    [Fact]
    public async Task Missing_repository_and_non_git_directory_degrade_with_a_diagnostic()
    {
        var reader = new GitHistoryReader();
        var missing = await reader.ReadAsync(Path.Combine(_root, "missing"), HistoryConfig.Empty);
        var plainDir = Path.Combine(_root, "plain");
        Directory.CreateDirectory(plainDir);
        var plain = await reader.ReadAsync(plainDir, HistoryConfig.Empty);

        Assert.Null(missing.Snapshot);
        Assert.Contains(missing.Diagnostics, d => d.Code == "history.unavailable");
        Assert.Null(plain.Snapshot);
        Assert.Contains(plain.Diagnostics, d => d.Code == "history.git-unavailable");
        Assert.All(missing.Diagnostics.Concat(plain.Diagnostics), d =>
        {
            Assert.DoesNotContain(_root, d.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("\n", d.Message);
        });
    }

    [Fact]
    public async Task Author_mode_omit_keeps_churn_without_author_names()
    {
        var repo = CreateRepository();
        var result = await new GitHistoryReader().ReadAsync(repo, HistoryConfig.Parse("""
            {"schema":"history/1","authorMode":"omit"}
            """));

        Assert.NotNull(result.Snapshot);
        Assert.All(result.Snapshot.Files, f => Assert.Empty(f.Authors));
        Assert.Equal(3, result.Snapshot.Commits);
    }

    private string CreateRepository()
    {
        var repo = Path.Combine(_root, "repo");
        Directory.CreateDirectory(repo);
        Git(repo, null, "init", "-q");
        Directory.CreateDirectory(Path.Combine(repo, "src"));

        WriteFile(repo, "src/a.txt", "a1\na2\n");
        WriteFile(repo, "src/b.txt", "b1\n");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-01T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-01T00:00:00+00:00"), "commit", "-q", "-m", "first");

        WriteFile(repo, "src/a.txt", "a2\n");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-02T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Alice", "alice@example.com", "2026-01-02T00:00:00+00:00"), "commit", "-q", "-m", "second");

        WriteFile(repo, "src/b.txt", "b1\nb2\nb3\n");
        WriteFile(repo, "src/c.txt", "c1\n");
        Git(repo, CommitEnv("Bob", "bob@example.com", "2026-01-03T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("Bob", "bob@example.com", "2026-01-03T00:00:00+00:00"), "commit", "-q", "-m", "third");

        WriteFile(repo, "src/a.txt", "bot\n");
        Git(repo, CommitEnv("dependabot[bot]", "dependabot[bot]@users.noreply.github.com", "2026-01-04T00:00:00+00:00"), "add", "-A");
        Git(repo, CommitEnv("dependabot[bot]", "dependabot[bot]@users.noreply.github.com", "2026-01-04T00:00:00+00:00"), "commit", "-q", "-m", "bot");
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
