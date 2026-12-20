using CodeAtlas.Core;
using CodeAtlas.Insights;

namespace CodeAtlas.Rules;

public enum FindingSeverity
{
    Note = 0,
    Warning = 1,
    Error = 2,
}

/// <summary>One piece of evidence for a finding: an L0 edge, a node, a module or a history hotspot path.</summary>
public sealed record FindingEvidence(
    string Kind,
    string? Module = null,
    string? FromNode = null,
    string? EdgeKind = null,
    string? ToNode = null,
    Confidence? Confidence = null,
    SourceSpan? Span = null,
    IReadOnlyList<string>? Roots = null,
    string? Path = null)
{
    public static FindingEvidence Edge(InsightEvidenceEdge edge) =>
        new("edge", FromNode: edge.From, EdgeKind: edge.Kind, ToNode: edge.To, Confidence: edge.Confidence, Span: edge.Span);

    public static FindingEvidence FromModule(InsightModule module) =>
        new("module", Module: module.Id, Roots: module.Roots);
}

/// <summary>One deterministic architecture finding, before or after baseline suppression.</summary>
public sealed record Finding(
    string RuleId,
    string RuleVersion,
    string Category,
    FindingSeverity Severity,
    Confidence Confidence,
    string Fingerprint,
    string Message,
    string Remediation,
    IReadOnlyList<FindingEvidence> Evidence,
    bool EvidenceTruncated);

/// <summary>Metadata for one built-in rule, used in SARIF rule metadata.</summary>
public sealed record RuleDefinition(
    string Id,
    string Version,
    string Category,
    FindingSeverity DefaultSeverity,
    string Name,
    string ShortDescription,
    string FullDescription,
    string Remediation);

public sealed record AuditSummary(
    int FindingCount,
    int ReportedCount,
    int SuppressedCount,
    int ErrorCount,
    int WarningCount,
    int NoteCount);

/// <summary>One deterministic audit/1 result: reported findings plus baseline-suppressed findings.</summary>
public sealed record AuditResult(
    string SourceSnapshotId,
    string InsightId,
    string AnalysisConfigHash,
    string RulesConfigHash,
    AuditSummary Summary,
    IReadOnlyList<Finding> Findings,
    IReadOnlyList<Finding> Suppressed)
{
    public string Schema => RulesTexts.AuditSchema;
    public string RulePackId => RulesTexts.RulePackId;
    public string RulePackVersion => RulesTexts.RulePackVersion;
    public IReadOnlyList<RequiresFactsRule> RequiresFacts => RuleBacklog.Rules;

    public string ToJson() => AuditJson.Render(this);
    public string ToSarif() => SarifWriter.Render(this);
}
