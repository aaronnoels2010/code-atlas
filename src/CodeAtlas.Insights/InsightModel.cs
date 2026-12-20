using CodeAtlas.Core;
using CodeAtlas.History;

namespace CodeAtlas.Insights;

/// <summary>One module in the derived architecture model, with its mapping basis and source evidence roots.</summary>
public sealed record InsightModule(
    string Id,
    string Name,
    string Layer,
    string Basis,
    IReadOnlyList<string> Roots,
    int NodeCount,
    int FileCount);

/// <summary>Assigns one L0 node to one module. Assignments are sorted by node ID.</summary>
public sealed record InsightAssignment(string NodeId, string ModuleId);

/// <summary>One aggregated cross-module dependency pair over all L0 edges of that pair.</summary>
public sealed record InsightDependency(
    string From,
    string To,
    int EdgeCount,
    IReadOnlyList<InsightCount> EdgeKinds,
    IReadOnlyList<InsightCount> ConfidenceCounts,
    IReadOnlyList<InsightEvidenceEdge> Evidence);

public sealed record InsightCount(string Key, int Count);

public sealed record InsightEvidenceEdge(
    string From,
    string Kind,
    string To,
    Confidence Confidence,
    SourceSpan? Span);

/// <summary>One strongly connected component with at least two modules. Modules and edge kinds are sorted ordinally.</summary>
public sealed record InsightCycle(
    IReadOnlyList<string> Modules,
    int DependencyCount,
    IReadOnlyList<string> EdgeKinds);

public sealed record InsightMetrics(
    int GraphNodeCount,
    int GraphEdgeCount,
    int ModuleCount,
    int MappedNodeCount,
    int UnmappedNodeCount,
    int DependencyCount,
    int CrossModuleEdgeCount,
    int CycleCount);

public sealed record InsightDiagnostic(string Code, string Message, string? Subject);

/// <summary>One node that has no references and cannot be reached from a known entry point. It is a candidate, never proof of dead code.</summary>
public sealed record InsightUnreferencedCandidate(
    string NodeId,
    string ModuleId,
    string Kind,
    string Name,
    SourceSpan? Span,
    Confidence Confidence,
    string Reason);

/// <summary>One unresolved incoming edge, grouped by source module, target node and edge kind.</summary>
public sealed record InsightUnresolvedLink(
    string ModuleId,
    string ToNode,
    string EdgeKind,
    int EdgeCount,
    IReadOnlyList<InsightEvidenceEdge> Evidence);

/// <summary>One history file ranked by churn times graph connectivity.</summary>
public sealed record InsightHotspot(
    string Path,
    string ModuleId,
    int Commits,
    int AddedLines,
    int DeletedLines,
    int FanIn,
    int FanOut,
    long Score,
    int Rank);

/// <summary>Ownership concentration of the attributed commits in one module.</summary>
public sealed record InsightOwnership(
    string ModuleId,
    int Commits,
    int AuthorCount,
    string? TopAuthor,
    int TopAuthorCommits,
    int TopAuthorShareBasisPoints,
    bool Concentrated);

/// <summary>Deterministic technical-debt metrics and evidence for one snapshot.</summary>
public sealed record InsightDebt(
    bool TraversalComplete,
    bool IncompleteFacts,
    int EntryPointCount,
    int VisitedNodeCount,
    IReadOnlyList<InsightUnreferencedCandidate> UnreferencedCandidates,
    IReadOnlyList<InsightUnresolvedLink> UnresolvedLinks,
    IReadOnlyList<InsightHotspot> Hotspots,
    IReadOnlyList<InsightOwnership> Ownership);

public sealed record InsightRiskEndpoint(
    string NodeId,
    string Name,
    string? ModuleId,
    string? HandlerNodeId,
    bool HasHandler,
    bool TestOrGenerated,
    SourceSpan? Span);

public sealed record InsightRiskStep(
    string From,
    string Kind,
    string To,
    Confidence Confidence,
    SourceSpan? Span);

public sealed record InsightRiskEndpointChain(
    string EndpointId,
    string EndpointName,
    string TargetNodeId,
    string TargetName,
    string? ModuleId,
    IReadOnlyList<InsightRiskStep> Steps,
    Confidence Confidence,
    SourceSpan? Span);

public sealed record InsightRiskFanIn(
    string NodeId,
    string Name,
    string Kind,
    string ModuleId,
    int FanIn,
    IReadOnlyList<InsightEvidenceEdge> Evidence,
    Confidence Confidence);

public sealed record InsightRiskBlockingCall(
    string NodeId,
    string Name,
    string? ModuleId,
    string TargetNodeId,
    string TargetName,
    SourceSpan? Span,
    Confidence Confidence);

public sealed record InsightRisk(
    IReadOnlyList<InsightRiskEndpoint> Endpoints,
    IReadOnlyList<InsightRiskEndpointChain> EndpointChains,
    IReadOnlyList<InsightRiskFanIn> FanIn,
    IReadOnlyList<InsightRiskBlockingCall> BlockingCalls);

/// <summary>Churn and ownership of the files that history matched to one module.</summary>
public sealed record InsightHistoryModule(
    string Module,
    int Files,
    int Commits,
    int AddedLines,
    int DeletedLines,
    long? FirstChange,
    long? LastChange,
    IReadOnlyList<HistoryAuthor> Authors);

/// <summary>
/// Immutable deterministic insights/1 artifact built from one snapshot. Its ID hashes the canonical
/// JSON payload without the ID field; timestamps and absolute paths are not part of the model.
/// </summary>
public sealed record InsightSnapshot
{
    public string Schema => InsightTexts.Schema;
    public string InsightId { get; internal init; } = "";
    public string SourceSnapshotId { get; internal init; } = "";
    public string Builder => InsightTexts.Builder;
    public string BuilderVersion => InsightTexts.BuilderVersion;
    public string AnalysisConfigHash { get; internal init; } = "";
    public HistorySnapshot? History { get; internal init; }
    public IReadOnlyList<InsightHistoryModule> HistoryModules { get; internal init; } = [];
    public InsightMetrics Metrics { get; internal init; } = null!;
    public InsightDebt Debt { get; internal init; } = null!;
    public InsightRisk Risk { get; internal init; } = null!;
    public IReadOnlyList<InsightModule> Modules { get; internal init; } = [];
    public IReadOnlyList<InsightAssignment> Assignments { get; internal init; } = [];
    public IReadOnlyList<InsightDependency> Dependencies { get; internal init; } = [];
    public IReadOnlyList<InsightCycle> Cycles { get; internal init; } = [];
    public IReadOnlyList<InsightDiagnostic> Diagnostics { get; internal init; } = [];

    internal InsightSnapshot()
    {
    }

    /// <summary>Canonical pretty-printed JSON with a trailing newline, including the insight ID.</summary>
    public string ToJson() => InsightJson.Render(this);
}
