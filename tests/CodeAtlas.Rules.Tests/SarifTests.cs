using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Rules.Tests;

public class SarifTests
{
    private static (AuditResult Audit, string SuppressedFingerprint) MixedAudit()
    {
        var graph = TestData.G(
            [
                TestData.N("web1", "src/web/App.cs"),
                TestData.N("domain1", "src/domain/Entity.cs"),
                TestData.N("lone1", "src/lone/Lone.cs"),
            ],
            [
                TestData.E("web1", "domain1", file: "src/web/App.cs", line: 7),
                TestData.E("domain1", "web1", file: "src/domain/Entity.cs", line: 9),
            ]);
        var analysis = TestData.AnalysisConfigJson(
            ("web", "presentation", "src/web"),
            ("domain", "domain", "src/domain"),
            ("lone", "infrastructure", "src/lone"));
        var rules = """
            {"layerOrder":["presentation","application","domain","infrastructure"],
             "forbiddenDependencies":[{"from":"layer:presentation","to":"domain","reason":"presentation may not use domain directly"}]}
            """;
        var insight = TestData.Insight(graph, analysis);
        var withoutBaseline = TestData.Audit(insight, rules);
        var suppressed = withoutBaseline.Findings.Single(f => f.RuleId == RulesTexts.RuleForbiddenId);
        var baseline = $$"""{"schema":"baseline/1","suppressed":[{"ruleId":"{{suppressed.RuleId}}","fingerprint":"{{suppressed.Fingerprint}}"}]}""";
        return (TestData.Audit(insight, rules, baseline), suppressed.Fingerprint);
    }

    [Fact]
    public void Sarif_output_has_the_2_1_0_envelope_rule_metadata_and_deterministic_results()
    {
        var (audit, suppressedFingerprint) = MixedAudit();
        Assert.Equal(4, audit.Summary.FindingCount);
        Assert.Equal(3, audit.Summary.ReportedCount);
        Assert.Equal(1, audit.Summary.SuppressedCount);

        var sarif = audit.ToSarif();
        Assert.Equal(sarif, audit.ToSarif());
        Assert.EndsWith("\n", sarif);
        Assert.DoesNotContain("\r", sarif);
        using var doc = JsonDocument.Parse(sarif);
        var root = doc.RootElement;
        Assert.Equal(RulesTexts.SarifSchema, root.GetProperty("$schema").GetString());
        Assert.Equal("2.1.0", root.GetProperty("version").GetString());
        var run = Assert.Single(root.GetProperty("runs").EnumerateArray());
        Assert.Equal("utf16CodeUnits", run.GetProperty("columnKind").GetString());

        var driver = run.GetProperty("tool").GetProperty("driver");
        Assert.Equal("CodeAtlas", driver.GetProperty("name").GetString());
        Assert.False(string.IsNullOrWhiteSpace(driver.GetProperty("version").GetString()));
        var rules = driver.GetProperty("rules").EnumerateArray().ToList();
        Assert.Equal(
            [
                "arch.cycle", "arch.forbidden-dependency", "arch.isolated-component", "arch.layer-bypass",
                "debt.hotspot", "debt.ownership-concentration", "debt.unreferenced-candidate", "debt.unresolved-link",
                "perf.blocking-call", "perf.high-fan-in", "sec.endpoint-inventory-gap", "sec.endpoint-sensitive-sink",
            ],
            rules.Select(r => r.GetProperty("id").GetString()!).ToArray());
        var ruleIndexById = rules.Select((r, i) => (Id: r.GetProperty("id").GetString()!, Index: i))
            .ToDictionary(x => x.Id, x => x.Index);
        Assert.All(rules, r =>
        {
            Assert.False(string.IsNullOrWhiteSpace(r.GetProperty("name").GetString()));
            Assert.NotEmpty(r.GetProperty("shortDescription").GetProperty("text").GetString()!);
            Assert.NotEmpty(r.GetProperty("fullDescription").GetProperty("text").GetString()!);
            Assert.NotEmpty(r.GetProperty("help").GetProperty("text").GetString()!);
            Assert.Contains(r.GetProperty("defaultConfiguration").GetProperty("level").GetString(), new[] { "error", "warning", "note" });
            var id = r.GetProperty("id").GetString()!;
            var expectedCategory = id.StartsWith("debt.", StringComparison.Ordinal) ? "debt"
                : id.StartsWith("sec.", StringComparison.Ordinal) ? "security"
                : id.StartsWith("perf.", StringComparison.Ordinal) ? "performance"
                : "structure";
            Assert.Equal(expectedCategory, r.GetProperty("properties").GetProperty("category").GetString());
            Assert.Equal("1.0.0", r.GetProperty("properties").GetProperty("ruleVersion").GetString());
        });

        var results = run.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(3, results.Count);
        var active = audit.Findings.ToDictionary(f => f.Fingerprint);
        var resultFingerprints = new List<string>();
        foreach (var result in results)
        {
            var ruleId = result.GetProperty("ruleId").GetString()!;
            var ruleIndex = result.GetProperty("ruleIndex").GetInt32();
            Assert.Equal(ruleIndexById[ruleId], ruleIndex);
            Assert.Equal(ruleId, rules[ruleIndex].GetProperty("id").GetString());
            var fingerprint = result.GetProperty("partialFingerprints").GetProperty(RulesTexts.FingerprintKey).GetString()!;
            Assert.Matches("^[0-9a-f]{64}$", fingerprint);
            resultFingerprints.Add(fingerprint);
            var finding = active[fingerprint];
            Assert.Equal(RulesTexts.Severity(finding.Severity), result.GetProperty("level").GetString());
            Assert.Equal(finding.Message, result.GetProperty("message").GetProperty("text").GetString());
            var properties = result.GetProperty("properties");
            Assert.Equal(finding.RuleVersion, properties.GetProperty("ruleVersion").GetString());
            Assert.Equal(finding.Category, properties.GetProperty("category").GetString());
            Assert.Equal(RulesTexts.ConfidenceText(finding.Confidence), properties.GetProperty("confidence").GetString());
            Assert.Equal(finding.EvidenceTruncated, properties.GetProperty("evidenceTruncated").GetBoolean());
            Assert.Equal(finding.Evidence.Count, properties.GetProperty("evidence").GetArrayLength());

            var hasSpan = finding.Evidence.Any(e => e.Span is not null);
            if (!hasSpan)
            {
                Assert.False(result.TryGetProperty("locations", out _));
                continue;
            }
            var locations = result.GetProperty("locations").EnumerateArray().ToList();
            Assert.NotEmpty(locations);
            Assert.All(locations, location =>
            {
                var physical = location.GetProperty("physicalLocation");
                var uri = physical.GetProperty("artifactLocation").GetProperty("uri").GetString()!;
                Assert.StartsWith("src/", uri);
                Assert.DoesNotContain(Path.GetTempPath(), uri, StringComparison.Ordinal);
                var region = physical.GetProperty("region");
                Assert.True(region.GetProperty("startLine").GetInt32() >= 1);
                Assert.True(region.GetProperty("startColumn").GetInt32() >= 1);
            });
        }
        Assert.DoesNotContain(suppressedFingerprint, resultFingerprints);
        Assert.Contains("note", results.Select(r => r.GetProperty("level").GetString()).ToArray());

        var runProperties = run.GetProperty("properties");
        Assert.Equal(audit.SourceSnapshotId, runProperties.GetProperty("snapshotId").GetString());
        Assert.Equal(audit.InsightId, runProperties.GetProperty("insightId").GetString());
        Assert.Equal(audit.AnalysisConfigHash, runProperties.GetProperty("analysisConfigHash").GetString());
        Assert.Equal(audit.RulesConfigHash, runProperties.GetProperty("rulesConfigHash").GetString());
        Assert.Equal("codeatlas-architecture", runProperties.GetProperty("rulePack").GetProperty("id").GetString());
        Assert.Equal("1.2.0", runProperties.GetProperty("rulePack").GetProperty("version").GetString());
        var requiresFacts = runProperties.GetProperty("requiresFacts").EnumerateArray().ToList();
        Assert.Contains(requiresFacts, r => r.GetProperty("ruleId").GetString() == "sec.taint-data-flow"
            && r.GetProperty("status").GetString() == "requires-facts");
        var summary = runProperties.GetProperty("summary");
        Assert.Equal(4, summary.GetProperty("findingCount").GetInt32());
        Assert.Equal(3, summary.GetProperty("reportedCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("suppressedCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("errorCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("warningCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("noteCount").GetInt32());
    }

    [Fact]
    public void Sarif_output_escapes_quotes_and_backslashes_in_messages()
    {
        var graph = TestData.G(
            [TestData.N("a1", "src/a/A.cs"), TestData.N("b1", "src/b/B.cs")],
            [TestData.E("a1", "b1", file: "src/a/A.cs", line: 3)]);
        var analysis = TestData.AnalysisConfigJson(("a", "unclassified", "src/a"), ("b", "unclassified", "src/b"));
        var rules = """{"forbiddenDependencies":[{"from":"a","to":"b","reason":"use \"quoted\" path \\ safely"}]}""";
        var audit = TestData.Audit(TestData.Insight(graph, analysis), rules);
        var finding = audit.Findings.Single(f => f.RuleId == RulesTexts.RuleForbiddenId);
        Assert.Contains("use \"quoted\" path \\ safely", finding.Message);

        using var doc = JsonDocument.Parse(audit.ToSarif());
        var result = doc.RootElement.GetProperty("runs")[0].GetProperty("results")[0];
        Assert.Equal(finding.Message, result.GetProperty("message").GetProperty("text").GetString());
    }
}
