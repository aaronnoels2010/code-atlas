using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Rules;

/// <summary>Deterministic audit/1 JSON writer shared by the CLI and future consumers.</summary>
public static class AuditJson
{
    private static readonly JsonWriterOptions Pretty = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Indented = true,
    };

    public static string Render(AuditResult audit)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream, Pretty))
        {
            w.WriteStartObject();
            w.WriteString("schema", audit.Schema);
            w.WriteString("sourceSnapshotId", audit.SourceSnapshotId);
            w.WriteString("insightId", audit.InsightId);
            w.WriteString("analysisConfigHash", audit.AnalysisConfigHash);
            w.WriteString("rulesConfigHash", audit.RulesConfigHash);
            w.WritePropertyName("rulePack");
            w.WriteStartObject();
            w.WriteString("id", audit.RulePackId);
            w.WriteString("version", audit.RulePackVersion);
            w.WriteEndObject();
            w.WritePropertyName("requiresFacts");
            WriteRequiresFacts(w, audit.RequiresFacts);
            w.WritePropertyName("summary");
            w.WriteStartObject();
            w.WriteNumber("findingCount", audit.Summary.FindingCount);
            w.WriteNumber("reportedCount", audit.Summary.ReportedCount);
            w.WriteNumber("suppressedCount", audit.Summary.SuppressedCount);
            w.WriteNumber("errorCount", audit.Summary.ErrorCount);
            w.WriteNumber("warningCount", audit.Summary.WarningCount);
            w.WriteNumber("noteCount", audit.Summary.NoteCount);
            w.WriteEndObject();
            w.WritePropertyName("findings");
            w.WriteStartArray();
            foreach (var finding in audit.Findings) WriteFinding(w, finding);
            w.WriteEndArray();
            w.WritePropertyName("suppressed");
            w.WriteStartArray();
            foreach (var finding in audit.Suppressed) WriteFinding(w, finding);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r\n", "\n", StringComparison.Ordinal) + "\n";
    }

    internal static void WriteRequiresFacts(Utf8JsonWriter w, IReadOnlyList<RequiresFactsRule> rules)
    {
        w.WriteStartArray();
        foreach (var rule in rules)
        {
            w.WriteStartObject();
            w.WriteString("ruleId", rule.RuleId);
            w.WriteString("category", rule.Category);
            w.WriteString("version", rule.Version);
            w.WriteString("status", RulesTexts.RequiresFactsStatus);
            w.WritePropertyName("requiredFacts");
            w.WriteStartArray();
            foreach (var fact in rule.RequiredFacts) w.WriteStringValue(fact);
            w.WriteEndArray();
            w.WriteString("reason", rule.Reason);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    internal static void WriteFinding(Utf8JsonWriter w, Finding finding)
    {
        w.WriteStartObject();
        w.WriteString("ruleId", finding.RuleId);
        w.WriteString("ruleVersion", finding.RuleVersion);
        w.WriteString("category", finding.Category);
        w.WriteString("severity", RulesTexts.Severity(finding.Severity));
        w.WriteString("confidence", RulesTexts.ConfidenceText(finding.Confidence));
        w.WriteString("fingerprint", finding.Fingerprint);
        w.WriteString("message", finding.Message);
        w.WriteString("remediation", finding.Remediation);
        WriteEvidenceArray(w, "evidence", finding.Evidence);
        w.WriteBoolean("evidenceTruncated", finding.EvidenceTruncated);
        w.WriteEndObject();
    }

    internal static void WriteEvidenceArray(Utf8JsonWriter w, string name, IReadOnlyList<FindingEvidence> evidence)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var item in evidence) WriteEvidence(w, item);
        w.WriteEndArray();
    }

    internal static void WriteEvidence(Utf8JsonWriter w, FindingEvidence evidence)
    {
        w.WriteStartObject();
        w.WriteString("kind", evidence.Kind);
        if (evidence.Module is not null) w.WriteString("module", evidence.Module);
        if (evidence.Path is not null) w.WriteString("path", evidence.Path);
        if (evidence.FromNode is not null) w.WriteString("from", evidence.FromNode);
        if (evidence.EdgeKind is not null) w.WriteString("edgeKind", evidence.EdgeKind);
        if (evidence.ToNode is not null) w.WriteString("to", evidence.ToNode);
        if (evidence.Confidence is { } confidence) w.WriteString("confidence", RulesTexts.ConfidenceText(confidence));
        if (evidence.Span is not null) WriteSpan(w, evidence.Span);
        if (evidence.Roots is not null)
        {
            w.WritePropertyName("roots");
            w.WriteStartArray();
            foreach (var root in evidence.Roots) w.WriteStringValue(root);
            w.WriteEndArray();
        }
        w.WriteEndObject();
    }

    internal static void WriteSpan(Utf8JsonWriter w, SourceSpan span)
    {
        w.WritePropertyName("span");
        w.WriteStartObject();
        w.WriteString("file", span.FilePath);
        w.WriteNumber("startLine", span.StartLine);
        w.WriteNumber("startColumn", span.StartColumn);
        w.WriteNumber("endLine", span.EndLine);
        w.WriteNumber("endColumn", span.EndColumn);
        w.WriteEndObject();
    }
}
