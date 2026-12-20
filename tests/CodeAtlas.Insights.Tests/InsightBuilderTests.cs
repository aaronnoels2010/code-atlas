using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Insights.Tests;

public class InsightBuilderTests
{
    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    private static Node N(string id, string kind, string name, string? file = null, params (string, string)[] facets)
    {
        var span = file is null ? null : new SourceSpan(file, 1, 1, 1, 2);
        return new Node(id, kind, name, span, "test", "1.0", facets.ToDictionary(f => f.Item1, f => f.Item2, StringComparer.Ordinal));
    }

    private static Edge E(string from, string to, string kind = EdgeKinds.Calls, string? file = null, int line = 1,
        Confidence confidence = Confidence.Exact)
    {
        var span = file is null ? null : new SourceSpan(file, line, 1, line, 2);
        return new Edge(from, to, kind, span, "test", confidence, NoFacets);
    }

    private static Graph G(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var builder = new GraphBuilder();
        builder.Add(new GraphFragment(nodes.ToList(), edges.ToList(), []));
        return builder.Build();
    }

    private static SnapshotManifest M(string id = "snap-1") =>
        new(new SnapshotId(id), "ucg/1", new Dictionary<string, string> { ["test"] = "1.0" }, "cfg", null, 0, 0);

    private static InsightSnapshot Build(Graph graph, string? configJson = null, string manifestId = "snap-1") =>
        new InsightBuilder(configJson is null ? null : AnalysisConfig.Parse(configJson)).Build(graph, M(manifestId));

    private static JsonDocument Json(InsightSnapshot snapshot) => JsonDocument.Parse(snapshot.ToJson());

    [Fact]
    public void Repeated_builds_have_the_same_id_and_json_and_empty_config_equals_no_config()
    {
        var graph = G(
            [N("proj::src/Api/Api.csproj", NodeKinds.Project, "Api"), N("file::src/Api/Program.cs", NodeKinds.File, "Program.cs"),
             N("cs:Api:Program", NodeKinds.Type, "Program", "src/Api/Program.cs")],
            [E("proj::src/Api/Api.csproj", "file::src/Api/Program.cs", EdgeKinds.Contains),
             E("file::src/Api/Program.cs", "cs:Api:Program", EdgeKinds.Declares)]);

        var a = Build(graph);
        var b = Build(graph);
        var empty = Build(graph, "{\"modules\":[]}");

        Assert.Equal(a.InsightId, b.InsightId);
        Assert.Equal(a.ToJson(), b.ToJson());
        Assert.Equal(a.InsightId, empty.InsightId);
        Assert.Equal(64, a.InsightId.Length);
        Assert.Matches("^[0-9a-f]{64}$", a.InsightId);
        Assert.Equal("snap-1", a.SourceSnapshotId);
        Assert.Contains("\"schema\": \"insights/1\"", a.ToJson());
        Assert.EndsWith("\n", a.ToJson());
        Assert.DoesNotContain("\r", a.ToJson());
    }

    [Fact]
    public void Configuration_order_does_not_change_the_config_hash_or_insight_id()
    {
        var graph = G(
            [N("file::src/Web/App.cs", NodeKinds.File, "App.cs")],
            []);
        var configA = """
            {"modules":[
              {"id":"b","layer":"domain","paths":["lib"]},
              {"id":"a","layer":"presentation","paths":["src/Web","src/App"]}
            ]}
            """;
        var configB = """
            {"modules":[
              {"id":"a","paths":["src/App","src/Web"],"layer":"presentation"},
              {"id":"b","paths":["lib"],"layer":"domain"}
            ]}
            """;
        var a = Build(graph, configA);
        var b = Build(graph, configB);
        Assert.Equal(AnalysisConfig.Parse(configA).Canonical(), AnalysisConfig.Parse(configB).Canonical());
        Assert.Equal(AnalysisConfig.Parse(configA).Hash(), AnalysisConfig.Parse(configB).Hash());
        Assert.Equal(a.InsightId, b.InsightId);
    }

    [Fact]
    public void Inferred_modules_use_projects_paths_and_layer_inference_with_evidence_roots()
    {
        var graph = G(
            [
                N("proj::src/Api/Api.csproj", NodeKinds.Project, "Api", facets: [("dotnet.projectKind", "AspNetCore")]),
                N("proj::tests/Api.Tests/Api.Tests.csproj", NodeKinds.Project, "Api.Tests", facets: [("dotnet.projectKind", "Test")]),
                N("file::src/Api/Program.cs", NodeKinds.File, "Program.cs"),
                N("file::tests/Api.Tests/Tests.cs", NodeKinds.File, "Tests.cs"),
                N("file::web/App.tsx", NodeKinds.File, "App.tsx"),
                N("cs:Api:Program", NodeKinds.Type, "Program", "src/Api/Program.cs"),
                N("cs:Api:Program/<Main>", NodeKinds.Callable, "Main", "src/Api/Program.cs"),
                N("ts::web/App.tsx#App", NodeKinds.Callable, "App", "web/App.tsx"),
            ],
            [
                E("proj::src/Api/Api.csproj", "file::src/Api/Program.cs", EdgeKinds.Contains),
                E("file::src/Api/Program.cs", "cs:Api:Program", EdgeKinds.Declares),
                E("cs:Api:Program", "cs:Api:Program/<Main>", EdgeKinds.Declares),
                E("proj::tests/Api.Tests/Api.Tests.csproj", "file::tests/Api.Tests/Tests.cs", EdgeKinds.Contains),
            ]);

        var snapshot = Build(graph);
        var modules = snapshot.Modules.ToDictionary(m => m.Id);
        Assert.Equal(["path:web", "project:Api", "project:Api.Tests"], modules.Keys.Order(StringComparer.Ordinal).ToArray());

        var api = modules["project:Api"];
        Assert.Equal("Api", api.Name);
        Assert.Equal("unclassified", api.Layer);
        Assert.Equal("inferred-project", api.Basis);
        Assert.Equal(["project:src/Api/Api.csproj"], api.Roots);
        Assert.Equal(1, api.FileCount);

        var tests = modules["project:Api.Tests"];
        Assert.Equal("test", tests.Layer);
        Assert.Equal("inferred-project", tests.Basis);
        Assert.Equal(["project:tests/Api.Tests/Api.Tests.csproj"], tests.Roots);

        var web = modules["path:web"];
        Assert.Equal("web", web.Name);
        Assert.Equal("inferred-path", web.Basis);
        Assert.Equal(["path:web"], web.Roots);
        Assert.Equal(2, web.NodeCount);
        Assert.Equal(1, web.FileCount);

        var assignment = snapshot.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId);
        Assert.Equal("project:Api", assignment["file::src/Api/Program.cs"]);
        Assert.Equal("project:Api", assignment["cs:Api:Program"]);
        Assert.Equal("project:Api", assignment["cs:Api:Program/<Main>"]);
        Assert.Equal("project:Api.Tests", assignment["file::tests/Api.Tests/Tests.cs"]);
        Assert.Equal("path:web", assignment["file::web/App.tsx"]);
        Assert.Equal("path:web", assignment["ts::web/App.tsx#App"]);
        Assert.Empty(snapshot.Diagnostics);
        Assert.Equal(0, snapshot.Metrics.UnmappedNodeCount);
    }

    [Fact]
    public void Configured_modules_override_path_project_and_namespace_mapping_and_keep_roots()
    {
        var graph = G(
            [
                N("proj::src/Web/Web.csproj", NodeKinds.Project, "Web"),
                N("file::src/Web/App.cs", NodeKinds.File, "App.cs"),
                N("type::App", NodeKinds.Type, "App", "src/Web/App.cs"),
                N("proj::Lib/Lib.csproj", NodeKinds.Project, "Lib"),
                N("file::Lib/Calc.cs", NodeKinds.File, "Calc.cs"),
                N("type::Calc", NodeKinds.Type, "Calc", "Lib/Calc.cs"),
                N("ns::Company.Domain", NodeKinds.Namespace, "Company.Domain"),
                N("type::Entity", NodeKinds.Type, "Entity", "Other/Entity.cs"),
            ],
            [
                E("proj::src/Web/Web.csproj", "file::src/Web/App.cs", EdgeKinds.Contains),
                E("file::src/Web/App.cs", "type::App", EdgeKinds.Declares),
                E("proj::Lib/Lib.csproj", "file::Lib/Calc.cs", EdgeKinds.Contains),
                E("file::Lib/Calc.cs", "type::Calc", EdgeKinds.Declares),
                E("ns::Company.Domain", "type::Entity", EdgeKinds.Contains),
            ]);
        var config = """
            {"schema":"analysis/1","modules":[
              {"id":"web","name":"Web","layer":"presentation","paths":["src/Web"]},
              {"id":"domain","name":"Domain","layer":"domain","projects":["Lib"]},
              {"id":"domain-entities","name":"Entities","layer":"domain","namespaces":["Company"]}
            ]}
            """;

        var snapshot = Build(graph, config);
        var modules = snapshot.Modules.ToDictionary(m => m.Id);
        Assert.Equal(["domain", "domain-entities", "web"], modules.Keys.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("configured", modules["web"].Basis);
        Assert.Equal("presentation", modules["web"].Layer);
        Assert.Equal(["path:src/Web"], modules["web"].Roots);
        Assert.Equal("configured", modules["domain"].Basis);
        Assert.Equal("domain", modules["domain"].Layer);
        Assert.Equal(["project:Lib/Lib.csproj"], modules["domain"].Roots);
        Assert.Equal("configured", modules["domain-entities"].Basis);
        Assert.Equal(["namespace:Company"], modules["domain-entities"].Roots);

        var assignment = snapshot.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId);
        Assert.Equal("web", assignment["file::src/Web/App.cs"]);
        Assert.Equal("web", assignment["type::App"]);
        Assert.Equal("domain", assignment["file::Lib/Calc.cs"]);
        Assert.Equal("domain", assignment["type::Calc"]);
        Assert.Equal("domain-entities", assignment["ns::Company.Domain"]);
        Assert.Equal("domain-entities", assignment["type::Entity"]);
        Assert.Empty(snapshot.Diagnostics);
    }

    [Fact]
    public void Module_dependencies_reconcile_to_cross_module_edges_and_bound_evidence()
    {
        var graph = G(
            [
                N("file::a/A.cs", NodeKinds.File, "A.cs"),
                N("file::b/B.cs", NodeKinds.File, "B.cs"),
                N("a1", NodeKinds.Callable, "a1", "a/A.cs"),
                N("a2", NodeKinds.Callable, "a2", "a/A.cs"),
                N("b1", NodeKinds.Callable, "b1", "b/B.cs"),
                N("ext::External", NodeKinds.External, "External"),
            ],
            [
                E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 1, Confidence.Exact),
                E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 2, Confidence.Exact),
                E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 3, Confidence.Exact),
                E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 4, Confidence.Heuristic),
                E("a1", "b1", EdgeKinds.References, "a/A.cs", 5, Confidence.Exact),
                E("file::b/B.cs", "file::a/A.cs", EdgeKinds.DependsOn, "b/B.cs", 1, Confidence.Exact),
                E("a1", "a2", EdgeKinds.Calls, "a/A.cs", 6, Confidence.Exact),
                E("a1", "ext::External", EdgeKinds.Calls, "a/A.cs", 7, Confidence.Unresolved),
                E("file::a/A.cs", "a1", EdgeKinds.Declares),
                E("file::b/B.cs", "b1", EdgeKinds.Declares),
            ]);
        var config = """
            {"modules":[
              {"id":"a","paths":["a"]},
              {"id":"b","paths":["b"]}
            ]}
            """;
        var snapshot = Build(graph, config);
        var assignment = snapshot.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId);
        var expectedCrossEdges = graph.Edges.Count(e =>
            e.Kind is not (EdgeKinds.Contains or EdgeKinds.Declares)
            && assignment.TryGetValue(e.From, out var from) && assignment.TryGetValue(e.To, out var to) && from != to);
        Assert.Equal(6, expectedCrossEdges);
        Assert.Equal(expectedCrossEdges, snapshot.Metrics.CrossModuleEdgeCount);
        Assert.Equal(snapshot.Dependencies.Sum(d => d.EdgeCount), snapshot.Metrics.CrossModuleEdgeCount);
        Assert.Equal(2, snapshot.Metrics.DependencyCount);

        var ab = snapshot.Dependencies.Single(d => d.From == "a" && d.To == "b");
        Assert.Equal(5, ab.EdgeCount);
        Assert.Equal([new InsightCount("calls", 4), new InsightCount("references", 1)], ab.EdgeKinds);
        Assert.Equal([new InsightCount("Exact", 4), new InsightCount("Heuristic", 1)], ab.ConfidenceCounts);
        Assert.Equal(3, ab.Evidence.Count);
        Assert.Equal([1, 2, 3], ab.Evidence.Select(e => e.Span!.StartLine).ToArray());
        Assert.Equal(EdgeKinds.Calls, ab.Evidence[0].Kind);

        var ba = snapshot.Dependencies.Single(d => d.From == "b" && d.To == "a");
        Assert.Equal(1, ba.EdgeCount);
        Assert.Equal("b", assignment["file::b/B.cs"]);
        Assert.Equal("a", assignment["file::a/A.cs"]);
        Assert.DoesNotContain("ext::External", assignment.Keys);
    }

    [Fact]
    public void Cycle_fixture_reports_sorted_strongly_connected_components_only()
    {
        var graph = G(
            [
                N("a1", NodeKinds.Callable, "a1", "a/A.cs"),
                N("b1", NodeKinds.Callable, "b1", "b/B.cs"),
                N("c1", NodeKinds.Callable, "c1", "c/C.cs"),
                N("d1", NodeKinds.Callable, "d1", "d/D.cs"),
            ],
            [
                E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 1),
                E("b1", "a1", EdgeKinds.Calls, "b/B.cs", 1),
                E("b1", "c1", EdgeKinds.Calls, "b/B.cs", 2),
                E("c1", "a1", EdgeKinds.Calls, "c/C.cs", 1),
                E("d1", "a1", EdgeKinds.Calls, "d/D.cs", 1),
            ]);
        var config = """
            {"modules":[
              {"id":"a","paths":["a"]},
              {"id":"b","paths":["b"]},
              {"id":"c","paths":["c"]},
              {"id":"d","paths":["d"]}
            ]}
            """;
        var snapshot = Build(graph, config);
        var cycle = Assert.Single(snapshot.Cycles);
        Assert.Equal(["a", "b", "c"], cycle.Modules);
        Assert.Equal(4, cycle.DependencyCount);
        Assert.Equal([EdgeKinds.Calls], cycle.EdgeKinds);
        Assert.Equal(1, snapshot.Metrics.CycleCount);
        Assert.DoesNotContain(snapshot.Cycles, c => c.Modules.Contains("d"));
    }

    [Fact]
    public void Acyclic_modules_have_no_cycles()
    {
        var graph = G(
            [N("a1", NodeKinds.Callable, "a1", "a/A.cs"), N("b1", NodeKinds.Callable, "b1", "b/B.cs")],
            [E("a1", "b1", EdgeKinds.Calls, "a/A.cs", 1)]);
        var snapshot = Build(graph, """{"modules":[{"id":"a","paths":["a"]},{"id":"b","paths":["b"]}]}""");
        Assert.Empty(snapshot.Cycles);
        Assert.Equal(0, snapshot.Metrics.CycleCount);
        Assert.Single(snapshot.Dependencies);
    }

    [Fact]
    public void Unmapped_source_node_is_reported_and_infrastructure_nodes_are_excluded()
    {
        var graph = G(
            [
                N("orphan#x", NodeKinds.Callable, "x"),
                N("ext::External", NodeKinds.External, "External"),
                N("endpoint::GET /x", NodeKinds.Endpoint, "GET /x"),
            ],
            []);
        var snapshot = Build(graph);
        var diagnostic = Assert.Single(snapshot.Diagnostics);
        Assert.Equal(InsightTexts.CodeNodeUnmapped, diagnostic.Code);
        Assert.Equal("orphan#x", diagnostic.Subject);
        Assert.Equal(1, snapshot.Metrics.UnmappedNodeCount);
        Assert.Equal(0, snapshot.Metrics.MappedNodeCount);
        Assert.Empty(snapshot.Modules);
    }

    [Fact]
    public void External_and_endpoint_nodes_do_not_produce_unmapped_diagnostics()
    {
        var graph = G(
            [N("ext::External", NodeKinds.External, "External"), N("endpoint::GET /x", NodeKinds.Endpoint, "GET /x")],
            []);
        var snapshot = Build(graph);
        Assert.Empty(snapshot.Diagnostics);
        Assert.Equal(0, snapshot.Metrics.MappedNodeCount);
        Assert.Equal(0, snapshot.Metrics.UnmappedNodeCount);
        Assert.Empty(snapshot.Assignments);
    }

    [Fact]
    public void Rendered_json_contains_assignment_evidence_and_no_absolute_temporary_paths()
    {
        var graph = G([N("a1", NodeKinds.Callable, "a1", "a/A.cs")], []);
        var snapshot = Build(graph, """{"modules":[{"id":"a","paths":["a"]}]}""");
        var text = snapshot.ToJson();
        Assert.Contains("\"insightId\"", text);
        Assert.Contains("\"assignments\"", text);
        Assert.Contains("\"module\": \"a\"", text);
        Assert.DoesNotContain(Path.GetTempPath(), text, StringComparison.Ordinal);
        Assert.DoesNotContain(Environment.UserName, text, StringComparison.Ordinal);
    }
}

public class AnalysisConfigTests
{
    [Fact]
    public void Empty_config_is_canonical_and_defaults_fields()
    {
        var empty = AnalysisConfig.Parse("""{"modules":[{"id":"api"}]}""");
        var module = Assert.Single(empty.Modules);
        Assert.Equal("api", module.Name);
        Assert.Equal(InsightTexts.LayerUnclassified, module.Layer);
        Assert.Empty(module.Paths);
        Assert.Empty(module.Projects);
        Assert.Empty(module.Namespaces);
        Assert.Equal("""{"modules":[{"id":"api","name":"api","layer":"unclassified","paths":[],"projects":[],"namespaces":[]}]}""",
            empty.Canonical());
    }

    [Fact]
    public void List_order_and_module_order_do_not_change_canonical_json_or_hash()
    {
        var a = AnalysisConfig.Parse("""
            {"modules":[
              {"id":"b","name":"Bee","layer":"domain","paths":["b","a"],"projects":["P2","P1"],"namespaces":["N2","N1"]},
              {"id":"a","name":"Ay","layer":"api","paths":["a2","a1"]}
            ]}
            """);
        var b = AnalysisConfig.Parse("""
            {"modules":[
              {"id":"a","layer":"api","name":"Ay","paths":["a1","a2"]},
              {"id":"b","namespaces":["N1","N2"],"projects":["P1","P2"],"paths":["a","b"],"layer":"domain","name":"Bee"}
            ]}
            """);
        Assert.Equal(a.Canonical(), b.Canonical());
        Assert.Equal(a.Hash(), b.Hash());
        Assert.Matches("^[0-9a-f]{64}$", a.Hash());
    }

    [Theory]
    [InlineData("""{"modules":[{"id":"a"},{"id":"a"}]}""", InsightTexts.ConfigDuplicateModuleCode)]
    [InlineData("""{"modules":[{"id":"a","paths":["src/x"]},{"id":"b","paths":["src/x"]}]}""", InsightTexts.ConfigDuplicateSelectorCode)]
    [InlineData("""{"modules":[{"id":"a","paths":["../x"]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","paths":["/x"]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","paths":["x//y"]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","paths":["x\\y"]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","namespaces":["A..B"]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","projects":[""]}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"bad:id"}]}""", InsightTexts.ConfigInvalidFieldCode)]
    [InlineData("""{"modules":[{"id":"a","unknown":1}]}""", InsightTexts.ConfigInvalidModuleCode)]
    [InlineData("""{"unknown":1,"modules":[]}""", InsightTexts.ConfigUnknownKeyCode)]
    [InlineData("""{"schema":"analysis/2","modules":[]}""", InsightTexts.ConfigInvalidShapeCode)]
    [InlineData("""{"schema":"analysis/1"}""", InsightTexts.ConfigInvalidShapeCode)]
    [InlineData("""{"modules":[{"id":"a"}]} trailing""", InsightTexts.ConfigInvalidJsonCode)]
    [InlineData("""{"modules":[{"id":"a",}]}""", InsightTexts.ConfigInvalidJsonCode)]
    [InlineData("""{"modules":[1]}""", InsightTexts.ConfigInvalidModuleCode)]
    [InlineData("""{"modules":{}}""", InsightTexts.ConfigInvalidShapeCode)]
    public void Invalid_configs_are_rejected_with_a_stable_code(string json, string code)
    {
        var exception = Assert.Throws<AnalysisConfigException>(() => AnalysisConfig.Parse(json));
        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public void Missing_config_file_is_unreadable()
    {
        var path = Path.Combine(Path.GetTempPath(), "ca-missing-" + Guid.NewGuid().ToString("N") + ".json");
        var exception = Assert.Throws<AnalysisConfigException>(() => AnalysisConfig.Load(path));
        Assert.Equal(InsightTexts.ConfigUnreadableCode, exception.Code);
    }

    [Fact]
    public void Load_reads_a_valid_file()
    {
        var path = Path.Combine(Path.GetTempPath(), "ca-config-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(path, """{"modules":[{"id":"api","paths":["src/api"]}]}""");
            var config = AnalysisConfig.Load(path);
            Assert.Equal("api", Assert.Single(config.Modules).Id);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Load_accepts_a_utf8_bom_and_rejects_invalid_config_text()
    {
        var path = Path.Combine(Path.GetTempPath(), "ca-bom-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var body = System.Text.Encoding.UTF8.GetBytes("""{"modules":[{"id":"api"}]}""");
            File.WriteAllBytes(path, [.. System.Text.Encoding.UTF8.Preamble, .. body]);
            Assert.Equal("api", Assert.Single(AnalysisConfig.Load(path).Modules).Id);

            File.WriteAllText(path, "not json");
            var invalid = Assert.Throws<AnalysisConfigException>(() => AnalysisConfig.Load(path));
            Assert.Equal(InsightTexts.ConfigInvalidJsonCode, invalid.Code);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
