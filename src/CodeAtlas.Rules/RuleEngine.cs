using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Core;
using CodeAtlas.Insights;

namespace CodeAtlas.Rules;

/// <summary>
/// Deterministic evaluator for the built-in architecture rule pack over an insights/1 artifact.
/// It never writes to the snapshot or insights artifact; baseline suppression only filters findings.
/// </summary>
public sealed class RuleEngine
{
    public const int MaxEvidencePerFinding = 12;

    public AuditResult Analyze(
        InsightSnapshot insight,
        RulesConfig? rules = null,
        Baseline? baseline = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(insight);
        cancellationToken.ThrowIfCancellationRequested();
        var config = rules ?? RulesConfig.Empty;
        var accepted = baseline ?? Baseline.Empty;
        var modules = insight.Modules.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var all = new List<Finding>();

        if (!config.IsRuleDisabled(RulesTexts.RuleCycleId))
            AddCycleFindings(all, insight, modules, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleForbiddenId))
            AddForbiddenFindings(all, insight, modules, config, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleLayerBypassId))
            AddLayerBypassFindings(all, insight, modules, config, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleIsolatedId))
            AddIsolatedFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleUnreferencedId))
            AddUnreferencedFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleUnresolvedLinkId))
            AddUnresolvedLinkFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleHotspotId))
            AddHotspotFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleOwnershipId))
            AddOwnershipFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleEndpointInventoryId))
            AddEndpointInventoryFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleSensitiveSinkId))
            AddSensitiveSinkFindings(all, insight, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleHighFanInId))
            AddHighFanInFindings(all, insight, config, cancellationToken);
        if (!config.IsRuleDisabled(RulesTexts.RuleBlockingCallId))
            AddBlockingCallFindings(all, insight, cancellationToken);

        all.Sort(CompareFindings);
        var reported = new List<Finding>();
        var suppressed = new List<Finding>();
        foreach (var finding in all)
            if (accepted.Suppresses(finding)) suppressed.Add(finding);
            else reported.Add(finding);

        var summary = new AuditSummary(
            all.Count,
            reported.Count,
            suppressed.Count,
            reported.Count(f => f.Severity == FindingSeverity.Error),
            reported.Count(f => f.Severity == FindingSeverity.Warning),
            reported.Count(f => f.Severity == FindingSeverity.Note));
        return new AuditResult(insight.SourceSnapshotId, insight.InsightId, insight.AnalysisConfigHash, config.Hash(),
            summary, reported, suppressed);
    }

    private static void AddCycleFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        IReadOnlyDictionary<string, InsightModule> modules,
        CancellationToken cancellationToken)
    {
        foreach (var cycle in insight.Cycles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var members = cycle.Modules.ToHashSet(StringComparer.Ordinal);
            var cycleDependencies = insight.Dependencies
                .Where(d => members.Contains(d.From) && members.Contains(d.To))
                .ToList();
            var evidence = BuildEvidence(cycleDependencies.SelectMany(d => d.Evidence), out var truncated);
            var confidence = cycle.Modules.All(id => IsConfigured(modules.GetValueOrDefault(id)))
                ? Confidence.Exact
                : Confidence.Heuristic;
            var message = RulesTexts.CycleMessage(string.Join(", ", cycle.Modules), cycle.DependencyCount,
                string.Join(", ", cycle.EdgeKinds));
            findings.Add(new Finding(
                RulesTexts.RuleCycleId,
                RulesTexts.RuleVersion,
                RulesTexts.CategoryStructure,
                FindingSeverity.Error,
                confidence,
                Fingerprint(RulesTexts.RuleCycleId, string.Join("\n", cycle.Modules)),
                message,
                RulesTexts.RuleCycleRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddForbiddenFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        IReadOnlyDictionary<string, InsightModule> modules,
        RulesConfig config,
        CancellationToken cancellationToken)
    {
        if (config.ForbiddenDependencies.Count == 0) return;
        foreach (var dependency in insight.Dependencies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!modules.TryGetValue(dependency.From, out var fromModule)
                || !modules.TryGetValue(dependency.To, out var toModule))
                continue;
            ForbiddenDependencyRule? matched = null;
            foreach (var policy in config.ForbiddenDependencies)
                if (RulesConfig.Matches(policy.From, fromModule) && RulesConfig.Matches(policy.To, toModule))
                {
                    matched = policy;
                    break;
                }
            if (matched is null) continue;
            var evidence = BuildEvidence(dependency.Evidence, out var truncated);
            var message = RulesTexts.ForbiddenMessage(dependency.From, dependency.To, dependency.EdgeCount,
                string.Join(", ", dependency.EdgeKinds.Select(k => k.Key)),
                matched.Reason.Length == 0 ? null : matched.Reason);
            findings.Add(new Finding(
                RulesTexts.RuleForbiddenId,
                RulesTexts.RuleVersion,
                RulesTexts.CategoryStructure,
                FindingSeverity.Error,
                PairConfidence(fromModule, toModule),
                Fingerprint(RulesTexts.RuleForbiddenId, dependency.From, dependency.To),
                message,
                RulesTexts.RuleForbiddenRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddLayerBypassFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        IReadOnlyDictionary<string, InsightModule> modules,
        RulesConfig config,
        CancellationToken cancellationToken)
    {
        if (config.LayerOrder.Count == 0) return;
        var layerIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < config.LayerOrder.Count; i++) layerIndex[config.LayerOrder[i]] = i;
        foreach (var dependency in insight.Dependencies)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!modules.TryGetValue(dependency.From, out var fromModule)
                || !modules.TryGetValue(dependency.To, out var toModule))
                continue;
            if (!layerIndex.TryGetValue(fromModule.Layer, out var fromIndex)
                || !layerIndex.TryGetValue(toModule.Layer, out var toIndex))
                continue;
            if (toIndex <= fromIndex + 1) continue;
            var skipped = string.Join(", ", config.LayerOrder.Skip(fromIndex + 1).Take(toIndex - fromIndex - 1));
            var order = string.Join(" -> ", config.LayerOrder);
            var evidence = BuildEvidence(dependency.Evidence, out var truncated);
            findings.Add(new Finding(
                RulesTexts.RuleLayerBypassId,
                RulesTexts.RuleVersion,
                RulesTexts.CategoryStructure,
                FindingSeverity.Warning,
                PairConfidence(fromModule, toModule),
                Fingerprint(RulesTexts.RuleLayerBypassId, dependency.From, dependency.To),
                RulesTexts.LayerBypassMessage(dependency.From, fromModule.Layer, dependency.To, toModule.Layer, skipped, order),
                RulesTexts.RuleLayerBypassRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddIsolatedFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        var connected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependency in insight.Dependencies)
        {
            connected.Add(dependency.From);
            connected.Add(dependency.To);
        }
        foreach (var module in insight.Modules)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (connected.Contains(module.Id) || module.NodeCount == 0) continue;
            findings.Add(new Finding(
                RulesTexts.RuleIsolatedId,
                RulesTexts.RuleVersion,
                RulesTexts.CategoryStructure,
                FindingSeverity.Note,
                IsConfigured(module) ? Confidence.Exact : Confidence.Heuristic,
                Fingerprint(RulesTexts.RuleIsolatedId, module.Id),
                RulesTexts.IsolatedMessage(module.Id, module.NodeCount, module.FileCount),
                RulesTexts.RuleIsolatedRemediation,
                [FindingEvidence.FromModule(module)],
                false));
        }
    }

    private static void AddUnreferencedFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var candidate in insight.Debt.UnreferencedCandidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var confidence = candidate.Confidence == Confidence.Exact ? Confidence.Heuristic : candidate.Confidence;
            findings.Add(new Finding(
                RulesTexts.RuleUnreferencedId,
                RulesTexts.RuleDebtVersion,
                RulesTexts.CategoryDebt,
                FindingSeverity.Warning,
                confidence,
                Fingerprint(RulesTexts.RuleUnreferencedId, candidate.NodeId),
                RulesTexts.UnreferencedMessage(candidate.Name, candidate.NodeId, candidate.ModuleId, candidate.Reason),
                RulesTexts.RuleUnreferencedRemediation,
                [new FindingEvidence("node", Module: candidate.ModuleId, FromNode: candidate.NodeId,
                    Confidence: confidence, Span: candidate.Span)],
                false));
        }
    }

    private static void AddUnresolvedLinkFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var link in insight.Debt.UnresolvedLinks)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var evidence = BuildEvidence(link.Evidence, out var truncated);
            if (link.EdgeCount > link.Evidence.Count) truncated = true;
            findings.Add(new Finding(
                RulesTexts.RuleUnresolvedLinkId,
                RulesTexts.RuleDebtVersion,
                RulesTexts.CategoryDebt,
                FindingSeverity.Warning,
                Confidence.Unresolved,
                Fingerprint(RulesTexts.RuleUnresolvedLinkId, link.ModuleId, link.ToNode, link.EdgeKind),
                RulesTexts.UnresolvedLinkMessage(link.ModuleId, link.ToNode, link.EdgeKind, link.EdgeCount),
                RulesTexts.RuleUnresolvedRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddHotspotFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var hotspot in insight.Debt.Hotspots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            findings.Add(new Finding(
                RulesTexts.RuleHotspotId,
                RulesTexts.RuleDebtVersion,
                RulesTexts.CategoryDebt,
                FindingSeverity.Note,
                Confidence.Heuristic,
                Fingerprint(RulesTexts.RuleHotspotId, hotspot.Path),
                RulesTexts.HotspotMessage(hotspot.Rank, hotspot.Path, hotspot.ModuleId, hotspot.Commits,
                    hotspot.AddedLines, hotspot.DeletedLines, hotspot.FanIn, hotspot.FanOut, hotspot.Score),
                RulesTexts.RuleHotspotRemediation,
                [new FindingEvidence("hotspot", Module: hotspot.ModuleId, Path: hotspot.Path, Confidence: Confidence.Heuristic)],
                false));
        }
    }

    private static void AddOwnershipFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var ownership in insight.Debt.Ownership)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!ownership.Concentrated || ownership.TopAuthor is null) continue;
            findings.Add(new Finding(
                RulesTexts.RuleOwnershipId,
                RulesTexts.RuleDebtVersion,
                RulesTexts.CategoryDebt,
                FindingSeverity.Note,
                Confidence.Heuristic,
                Fingerprint(RulesTexts.RuleOwnershipId, ownership.ModuleId),
                RulesTexts.OwnershipMessage(ownership.ModuleId, ownership.TopAuthor, ownership.TopAuthorCommits,
                    ownership.Commits, ownership.TopAuthorShareBasisPoints, ownership.AuthorCount),
                RulesTexts.RuleOwnershipRemediation,
                [new FindingEvidence("module", Module: ownership.ModuleId, Confidence: Confidence.Heuristic)],
                false));
        }
    }

    private static void AddEndpointInventoryFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        var confidence = BaseFactConfidence(insight);
        foreach (var endpoint in insight.Risk.Endpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (endpoint.HasHandler || endpoint.TestOrGenerated) continue;
            findings.Add(new Finding(
                RulesTexts.RuleEndpointInventoryId,
                RulesTexts.RuleRiskVersion,
                RulesTexts.CategorySecurity,
                FindingSeverity.Warning,
                confidence,
                Fingerprint(RulesTexts.RuleEndpointInventoryId, endpoint.NodeId),
                RulesTexts.EndpointInventoryMessage(endpoint.Name, endpoint.NodeId),
                RulesTexts.RuleEndpointInventoryRemediation,
                [new FindingEvidence("node", Module: endpoint.ModuleId, FromNode: endpoint.NodeId, Confidence: confidence, Span: endpoint.Span)],
                false));
        }
    }

    private static void AddSensitiveSinkFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var chain in insight.Risk.EndpointChains)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!RulesTexts.IsSensitiveSink(chain.TargetNodeId)) continue;
            var edges = chain.Steps.Select(s => new InsightEvidenceEdge(s.From, s.Kind, s.To, s.Confidence, s.Span));
            var evidence = BuildEvidence(edges, out var truncated);
            var confidence = insight.Debt.IncompleteFacts || chain.Confidence == Confidence.Unresolved
                ? Confidence.Unresolved
                : Confidence.Heuristic;
            findings.Add(new Finding(
                RulesTexts.RuleSensitiveSinkId,
                RulesTexts.RuleRiskVersion,
                RulesTexts.CategorySecurity,
                FindingSeverity.Warning,
                confidence,
                Fingerprint(RulesTexts.RuleSensitiveSinkId, chain.EndpointId, chain.TargetNodeId),
                RulesTexts.SensitiveSinkMessage(chain.EndpointName, chain.EndpointId, chain.TargetName, chain.TargetNodeId),
                RulesTexts.RuleSensitiveSinkRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddHighFanInFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        RulesConfig config,
        CancellationToken cancellationToken)
    {
        foreach (var item in insight.Risk.FanIn)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (item.FanIn < config.HighFanIn) continue;
            var confidence = insight.Debt.IncompleteFacts ? Confidence.Unresolved : item.Confidence;
            var evidence = BuildEvidence(item.Evidence, out var truncated);
            findings.Add(new Finding(
                RulesTexts.RuleHighFanInId,
                RulesTexts.RuleRiskVersion,
                RulesTexts.CategoryPerformance,
                FindingSeverity.Note,
                confidence,
                Fingerprint(RulesTexts.RuleHighFanInId, item.NodeId),
                RulesTexts.HighFanInMessage(item.Name, item.NodeId, item.ModuleId, item.FanIn, config.HighFanIn),
                RulesTexts.RuleHighFanInRemediation,
                evidence,
                truncated));
        }
    }

    private static void AddBlockingCallFindings(
        List<Finding> findings,
        InsightSnapshot insight,
        CancellationToken cancellationToken)
    {
        foreach (var call in insight.Risk.BlockingCalls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var confidence = insight.Debt.IncompleteFacts || call.Confidence == Confidence.Unresolved
                ? Confidence.Unresolved
                : Confidence.Heuristic;
            findings.Add(new Finding(
                RulesTexts.RuleBlockingCallId,
                RulesTexts.RuleRiskVersion,
                RulesTexts.CategoryPerformance,
                FindingSeverity.Note,
                confidence,
                Fingerprint(RulesTexts.RuleBlockingCallId, call.NodeId, call.TargetNodeId, call.Span?.FilePath ?? "", (call.Span?.StartLine ?? 0).ToString()),
                RulesTexts.BlockingCallMessage(call.Name, call.NodeId, call.TargetName, call.TargetNodeId),
                RulesTexts.RuleBlockingCallRemediation,
                [new FindingEvidence("call", Module: call.ModuleId, FromNode: call.NodeId, EdgeKind: EdgeKinds.Calls,
                    ToNode: call.TargetNodeId, Confidence: confidence, Span: call.Span)],
                false));
        }
    }

    private static Confidence BaseFactConfidence(InsightSnapshot insight)
    {
        if (insight.Debt.IncompleteFacts) return Confidence.Unresolved;
        if (!insight.Debt.TraversalComplete || insight.Debt.UnresolvedLinks.Count > 0) return Confidence.Heuristic;
        return Confidence.Exact;
    }

    private static List<FindingEvidence> BuildEvidence(IEnumerable<InsightEvidenceEdge> edges, out bool truncated)
    {
        var evidence = edges.Select(FindingEvidence.Edge).ToList();
        evidence.Sort(CompareEvidence);
        truncated = evidence.Count > MaxEvidencePerFinding;
        if (truncated) evidence.RemoveRange(MaxEvidencePerFinding, evidence.Count - MaxEvidencePerFinding);
        return evidence;
    }

    private static int CompareFindings(Finding a, Finding b)
    {
        var c = string.CompareOrdinal(a.RuleId, b.RuleId);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Fingerprint, b.Fingerprint);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.RuleVersion, b.RuleVersion);
        return c != 0 ? c : string.CompareOrdinal(a.Message, b.Message);
    }

    private static int CompareEvidence(FindingEvidence a, FindingEvidence b)
    {
        var c = string.CompareOrdinal(a.FromNode, b.FromNode);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.EdgeKind, b.EdgeKind);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.ToNode, b.ToNode);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Confidence?.ToString(), b.Confidence?.ToString());
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
        if (c != 0) return c;
        c = (a.Span?.StartLine ?? 0).CompareTo(b.Span?.StartLine ?? 0);
        if (c != 0) return c;
        c = (a.Span?.StartColumn ?? 0).CompareTo(b.Span?.StartColumn ?? 0);
        if (c != 0) return c;
        c = (a.Span?.EndLine ?? 0).CompareTo(b.Span?.EndLine ?? 0);
        if (c != 0) return c;
        return (a.Span?.EndColumn ?? 0).CompareTo(b.Span?.EndColumn ?? 0);
    }

    private static bool IsConfigured(InsightModule? module) => module is not null && module.Basis == "configured";

    private static Confidence PairConfidence(InsightModule from, InsightModule to) =>
        IsConfigured(from) && IsConfigured(to) ? Confidence.Exact : Confidence.Heuristic;

    private static string Fingerprint(params string[] parts)
    {
        var text = new StringBuilder();
        foreach (var part in parts) text.Append(part.Length).Append(':').Append(part);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }
}
