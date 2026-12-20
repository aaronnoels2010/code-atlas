using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Rules;

/// <summary>Deterministic SARIF 2.1.0 export of an audit/1 result. Suppressed findings are not results.</summary>
public static class SarifWriter
{
    private static readonly JsonWriterOptions Pretty = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
    };

    public static string Render(AuditResult audit)
    {
        var rules = ArchitectureRulePack.Rules.OrderBy(r => r.Id, StringComparer.Ordinal).ToList();
        var ruleIndexes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rules.Count; i++) ruleIndexes[rules[i].Id] = i;
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, Pretty))
        {
            w.WriteStartObject();
            w.WriteString("$schema", RulesTexts.SarifSchema);
            w.WriteString("version", RulesTexts.SarifVersion);
            w.WritePropertyName("runs");
            w.WriteStartArray();
            w.WriteStartObject();
            w.WritePropertyName("tool");
            w.WriteStartObject();
            w.WritePropertyName("driver");
            w.WriteStartObject();
            w.WriteString("name", RulesTexts.ToolName);
            w.WriteString("version", RulesTexts.ToolVersion);
            w.WritePropertyName("rules");
            w.WriteStartArray();
            foreach (var rule in rules) WriteRule(w, rule);
            w.WriteEndArray();
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteString("columnKind", "utf16CodeUnits");
            w.WritePropertyName("results");
            w.WriteStartArray();
            foreach (var finding in audit.Findings)
                WriteResult(w, finding, ruleIndexes[finding.RuleId]);
            w.WriteEndArray();
            w.WritePropertyName("properties");
            w.WriteStartObject();
            w.WriteString("snapshotId", audit.SourceSnapshotId);
            w.WriteString("insightId", audit.InsightId);
            w.WriteString("analysisConfigHash", audit.AnalysisConfigHash);
            w.WriteString("rulesConfigHash", audit.RulesConfigHash);
            w.WritePropertyName("rulePack");
            w.WriteStartObject();
            w.WriteString("id", audit.RulePackId);
            w.WriteString("version", audit.RulePackVersion);
            w.WriteEndObject();
            w.WritePropertyName("requiresFacts");
            AuditJson.WriteRequiresFacts(w, audit.RequiresFacts);
            w.WritePropertyName("summary");
            w.WriteStartObject();
            w.WriteNumber("findingCount", audit.Summary.FindingCount);
            w.WriteNumber("reportedCount", audit.Summary.ReportedCount);
            w.WriteNumber("suppressedCount", audit.Summary.SuppressedCount);
            w.WriteNumber("errorCount", audit.Summary.ErrorCount);
            w.WriteNumber("warningCount", audit.Summary.WarningCount);
            w.WriteNumber("noteCount", audit.Summary.NoteCount);
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndObject();
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    private static void WriteRule(Utf8JsonWriter w, RuleDefinition rule)
    {
        w.WriteStartObject();
        w.WriteString("id", rule.Id);
        w.WriteString("name", rule.Name);
        w.WritePropertyName("shortDescription");
        w.WriteStartObject();
        w.WriteString("text", rule.ShortDescription);
        w.WriteEndObject();
        w.WritePropertyName("fullDescription");
        w.WriteStartObject();
        w.WriteString("text", rule.FullDescription);
        w.WriteEndObject();
        w.WritePropertyName("help");
        w.WriteStartObject();
        w.WriteString("text", rule.Remediation);
        w.WriteEndObject();
        w.WritePropertyName("defaultConfiguration");
        w.WriteStartObject();
        w.WriteString("level", RulesTexts.Severity(rule.DefaultSeverity));
        w.WriteEndObject();
        w.WritePropertyName("properties");
        w.WriteStartObject();
        w.WriteString("category", rule.Category);
        w.WriteString("ruleVersion", rule.Version);
        w.WriteEndObject();
        w.WriteEndObject();
    }

    private static void WriteResult(Utf8JsonWriter w, Finding finding, int ruleIndex)
    {
        w.WriteStartObject();
        w.WriteString("ruleId", finding.RuleId);
        w.WriteNumber("ruleIndex", ruleIndex);
        w.WriteString("level", RulesTexts.Severity(finding.Severity));
        w.WritePropertyName("message");
        w.WriteStartObject();
        w.WriteString("text", finding.Message);
        w.WriteEndObject();

        var locations = new List<SourceSpan>();
        var seenLocations = new HashSet<(string File, int StartLine, int StartColumn, int EndLine, int EndColumn)>();
        foreach (var evidence in finding.Evidence)
        {
            if (evidence.Span is not { } span) continue;
            var key = (span.FilePath, span.StartLine, span.StartColumn, span.EndLine, span.EndColumn);
            if (seenLocations.Add(key)) locations.Add(span);
        }
        if (locations.Count > 0)
        {
            w.WritePropertyName("locations");
            w.WriteStartArray();
            foreach (var span in locations)
            {
                w.WriteStartObject();
                w.WritePropertyName("physicalLocation");
                w.WriteStartObject();
                w.WritePropertyName("artifactLocation");
                w.WriteStartObject();
                w.WriteString("uri", span.FilePath);
                w.WriteEndObject();
                w.WritePropertyName("region");
                w.WriteStartObject();
                w.WriteNumber("startLine", span.StartLine);
                w.WriteNumber("startColumn", span.StartColumn);
                w.WriteNumber("endLine", span.EndLine);
                w.WriteNumber("endColumn", span.EndColumn);
                w.WriteEndObject();
                w.WriteEndObject();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }

        w.WritePropertyName("partialFingerprints");
        w.WriteStartObject();
        w.WriteString(RulesTexts.FingerprintKey, finding.Fingerprint);
        w.WriteEndObject();
        w.WritePropertyName("properties");
        w.WriteStartObject();
        w.WriteString("ruleVersion", finding.RuleVersion);
        w.WriteString("category", finding.Category);
        w.WriteString("confidence", RulesTexts.ConfidenceText(finding.Confidence));
        w.WriteBoolean("evidenceTruncated", finding.EvidenceTruncated);
        AuditJson.WriteEvidenceArray(w, "evidence", finding.Evidence);
        w.WriteEndObject();
        w.WriteEndObject();
    }
}
