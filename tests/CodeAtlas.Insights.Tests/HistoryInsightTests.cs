using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.History;

namespace CodeAtlas.Insights.Tests;

public sealed class HistoryInsightTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();
    private const string AnalysisJson = """
        {"schema":"analysis/1","modules":[
          {"id":"app","name":"App","layer":"ui","paths":["src/app"]},
          {"id":"lib","name":"Lib","layer":"core","paths":["src/lib"]}
        ]}
        """;

    [Fact]
    public void History_adds_digest_file_entries_and_module_aggregates_without_changing_source_snapshot()
    {
        var (graph, manifest) = SampleGraph();
        var history = new HistoryReadResult(
            new HistorySnapshot(
                "history/1", "digest-1", "history-config-hash", 5, false,
                [
                    new HistoryFile("src/app/A.cs", 3, 10, 2, 100, 300, [new HistoryAuthor("Alice", 2), new HistoryAuthor("Bob", 1)]),
                    new HistoryFile("src/lib/B.cs", 1, 5, 0, 200, 200, [new HistoryAuthor("Alice", 1)]),
                    new HistoryFile("docs/README.md", 4, 8, 1, 50, 250, [new HistoryAuthor("Bob", 4)]),
                ]),
            [new HistoryDiagnostic("history.truncated", "History was truncated at the configured limit.")]);

        var insight = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson))
            .Build(graph, manifest, history);

        Assert.Equal("snap-history-source", manifest.Id.Value);
        Assert.Equal(manifest.Id.Value, insight.SourceSnapshotId);
        Assert.Equal("0.4.0", insight.BuilderVersion);
        Assert.Equal("digest-1", insight.History?.Digest);
        Assert.Equal(2, insight.HistoryModules.Count);
        Assert.Equal("app", insight.HistoryModules[0].Module);
        Assert.Equal(1, insight.HistoryModules[0].Files);
        Assert.Equal(3, insight.HistoryModules[0].Commits);
        Assert.Equal(10, insight.HistoryModules[0].AddedLines);
        Assert.Equal(2, insight.HistoryModules[0].DeletedLines);
        Assert.Equal(100, insight.HistoryModules[0].FirstChange);
        Assert.Equal(300, insight.HistoryModules[0].LastChange);
        Assert.Equal(["Alice", "Bob"], insight.HistoryModules[0].Authors.Select(a => a.Author));
        Assert.Equal([2, 1], insight.HistoryModules[0].Authors.Select(a => a.Commits));
        Assert.Equal("lib", insight.HistoryModules[1].Module);
        Assert.Equal(5, insight.HistoryModules[1].AddedLines);
        Assert.Contains(insight.Diagnostics, d => d.Code == "history.truncated");

        using var json = JsonDocument.Parse(insight.ToJson());
        var historyJson = json.RootElement.GetProperty("history");
        Assert.Equal("history/1", historyJson.GetProperty("schema").GetString());
        Assert.Equal("digest-1", historyJson.GetProperty("digest").GetString());
        Assert.Equal("history-config-hash", historyJson.GetProperty("configHash").GetString());
        Assert.Equal(5, historyJson.GetProperty("commits").GetInt32());
        Assert.Equal(3, historyJson.GetProperty("files").GetArrayLength());
        Assert.Equal("docs/README.md", historyJson.GetProperty("files")[2].GetProperty("path").GetString());
        Assert.Equal(2, historyJson.GetProperty("modules").GetArrayLength());
        Assert.Equal("app", historyJson.GetProperty("modules")[0].GetProperty("module").GetString());
        Assert.Equal(1, historyJson.GetProperty("modules")[0].GetProperty("files").GetInt32());
        Assert.Equal(3, historyJson.GetProperty("modules")[0].GetProperty("commits").GetInt32());
        Assert.Equal(JsonValueKind.Number, historyJson.GetProperty("files")[0].GetProperty("firstChange").ValueKind);
        Assert.Equal(4, json.RootElement.GetProperty("assignments").GetArrayLength());
    }

    [Fact]
    public void No_history_keeps_the_previous_insight_shape_and_report_is_deterministic()
    {
        var (graph, manifest) = SampleGraph();
        var builder = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson));

        var first = builder.Build(graph, manifest);
        var second = builder.Build(graph, manifest, cancellationToken: CancellationToken.None);

        Assert.Equal(first.InsightId, second.InsightId);
        Assert.Null(first.History);
        Assert.Empty(first.HistoryModules);
        using var json = JsonDocument.Parse(first.ToJson());
        Assert.False(json.RootElement.TryGetProperty("history", out _));
        Assert.Equal("0.4.0", json.RootElement.GetProperty("builderVersion").GetString());
    }

    [Fact]
    public void History_change_alters_insight_id_but_not_the_source_snapshot_id()
    {
        var (graph, manifest) = SampleGraph();
        var builder = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson));
        var one = History("digest-one", "src/app/A.cs", 1);
        var two = History("digest-two", "src/app/A.cs", 7);

        var first = builder.Build(graph, manifest, one);
        var second = builder.Build(graph, manifest, two);

        Assert.NotEqual(first.InsightId, second.InsightId);
        Assert.Equal(first.SourceSnapshotId, second.SourceSnapshotId);
        Assert.Equal(manifest.Id.Value, first.SourceSnapshotId);
    }

    [Fact]
    public void History_diagnostics_are_added_and_ids_differ_from_no_history()
    {
        var (graph, manifest) = SampleGraph();
        var builder = new InsightBuilder(AnalysisConfig.Parse(AnalysisJson));
        var clean = builder.Build(graph, manifest);
        var failed = builder.Build(graph, manifest,
            new HistoryReadResult(null, [new HistoryDiagnostic("history.git-unavailable", "Git history is unavailable.")]));

        Assert.NotEqual(clean.InsightId, failed.InsightId);
        Assert.Null(failed.History);
        Assert.Contains(failed.Diagnostics, d => d.Code == "history.git-unavailable");
        Assert.Equal(manifest.Id.Value, failed.SourceSnapshotId);
        using var json = JsonDocument.Parse(failed.ToJson());
        Assert.False(json.RootElement.TryGetProperty("history", out _));
        Assert.Contains(json.RootElement.GetProperty("diagnostics").EnumerateArray(),
            d => d.GetProperty("code").GetString() == "history.git-unavailable");
    }

    private static HistoryReadResult History(string digest, string path, int commits)
    {
        var snapshot = new HistorySnapshot(
            "history/1", digest, "config-hash", commits, false,
            [new HistoryFile(path, commits, commits * 2, 0, 100, 100 + commits, [new HistoryAuthor("Alice", commits)])]);
        return new HistoryReadResult(snapshot, []);
    }

    private static (Graph Graph, SnapshotManifest Manifest) SampleGraph()
    {
        var nodes = new[]
        {
            new Node("file:src/app/A.cs", NodeKinds.File, "A.cs", new SourceSpan("src/app/A.cs", 1, 1, 8, 1), "test", "1.0", NoFacets),
            new Node("callable:app", NodeKinds.Callable, "App.Run", new SourceSpan("src/app/A.cs", 2, 1, 2, 20), "test", "1.0", NoFacets),
            new Node("file:src/lib/B.cs", NodeKinds.File, "B.cs", new SourceSpan("src/lib/B.cs", 1, 1, 9, 1), "test", "1.0", NoFacets),
            new Node("callable:lib", NodeKinds.Callable, "Lib.Use", new SourceSpan("src/lib/B.cs", 2, 1, 2, 20), "test", "1.0", NoFacets),
        };
        var edges = new[]
        {
            new Edge("callable:app", "callable:lib", EdgeKinds.Calls, new SourceSpan("src/app/A.cs", 3, 1, 3, 20), "test", Confidence.Exact, NoFacets),
        };
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes, edges, []));
        var graph = builder.Build();
        var manifest = new SnapshotManifest(
            new SnapshotId("snap-history-source"), "ucg/1",
            new SortedDictionary<string, string>(StringComparer.Ordinal) { ["test"] = "1.0" },
            "cfg-test", null, nodes.Length, edges.Length);
        return (graph, manifest);
    }
}
