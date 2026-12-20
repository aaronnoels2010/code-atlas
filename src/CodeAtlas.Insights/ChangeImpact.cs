using CodeAtlas.Core;

namespace CodeAtlas.Insights;

/// <summary>Bounds for reverse change-impact traversal.</summary>
public sealed record ChangeImpactOptions(int MaxDepth = ChangeImpactOptions.DefaultMaxDepth, int MaxNodes = ChangeImpactOptions.DefaultMaxNodes, int MaxGaps = ChangeImpactOptions.DefaultMaxGaps)
{
    public const int DefaultMaxDepth = 6;
    public const int DefaultMaxNodes = 500;
    public const int DefaultMaxGaps = 100;
    public const int MaxDepthLimit = 10;
    public const int MaxNodesLimit = 5000;
    public const int MaxGapsLimit = 1000;

    public static ChangeImpactOptions Default { get; } = new();

    internal ChangeImpactOptions Clamp() => new(
        Math.Clamp(MaxDepth, 0, MaxDepthLimit),
        Math.Clamp(MaxNodes, 1, MaxNodesLimit),
        Math.Clamp(MaxGaps, 0, MaxGapsLimit));
}

public sealed record ChangeImpactSymbol(
    string Id, string Change, string Kind, string Name, string? ModuleId, string? FilePath,
    IReadOnlyList<string> Fields, SourceSpan? Span, Confidence Confidence);

public sealed record ChangeImpactAffected(
    string Id, string Kind, string Name, string? ModuleId, string? FilePath, SourceSpan? Span,
    int Depth, Confidence Confidence, string RootChangeId, string ViaEdgeKind, string ViaNodeId, Confidence EdgeConfidence);

public sealed record ChangeImpactGap(string From, string Kind, string To, string? ModuleId, SourceSpan? Span, Confidence Confidence);

public sealed record ChangeImpactGroup(string Key, string? ModuleId, int Count, IReadOnlyList<ChangeImpactAffected> Items);

public sealed record ChangeImpactGroups(
    IReadOnlyList<ChangeImpactGroup> Files, IReadOnlyList<ChangeImpactGroup> Modules,
    IReadOnlyList<ChangeImpactGroup> Endpoints, IReadOnlyList<ChangeImpactGroup> Jobs, IReadOnlyList<ChangeImpactGroup> Tests);

public sealed record ChangeImpactSummary(
    int ChangedSymbolCount, int AffectedSymbolCount, int TotalFileCount, int AffectedFileCount, int AffectedFileBasisPoints,
    int AffectedModuleCount, int AffectedEndpointCount, int AffectedJobCount, int AffectedTestCount, int UnresolvedGapCount);

public sealed record ChangeImpactFlags(bool ReachedDepthLimit, bool TruncatedByNodeCap, bool GapsTruncated, bool IncompleteFacts, bool Truncated);

public sealed record ChangeImpactReport(
    string Schema, string BaseSnapshotId, string HeadSnapshotId, string Scope, Confidence Confidence, bool Truncated, bool IncompleteFacts,
    ChangeImpactOptions Options, ChangeImpactSummary Summary, ChangeImpactFlags Flags,
    IReadOnlyList<ChangeImpactSymbol> ChangedSymbols, IReadOnlyList<ChangeImpactAffected> AffectedSymbols,
    ChangeImpactGroups Groups, IReadOnlyList<ChangeImpactGap> UnresolvedGaps);

/// <summary>Single-repository change impact between a base and a head snapshot. Shared by CLI, MCP and dashboard.</summary>
public static class ChangeImpactAnalyzer
{
    public const string Schema = "change-impact/1";
    public const string Scope = "single-repository";

    private static readonly HashSet<string> ReverseDependencyKinds = new(StringComparer.Ordinal)
    {
        EdgeKinds.Calls, EdgeKinds.References, EdgeKinds.DependsOn, EdgeKinds.Inherits, EdgeKinds.Implements,
        EdgeKinds.HandlesEvent, EdgeKinds.CodeBehind, EdgeKinds.Consumes,
    };

    private static readonly string[] IncompleteDiagnosticMarkers =
    [
        "truncat", "too-large", "too-many", "budget", "dropped", "deadline", "timeout", "failed",
        "missing", "unresolved", "stack-depth", "ambiguous", "conflict", "no-endpoint", "dynamic",
    ];

    private sealed record ReverseState(string Id, int Depth, Confidence PathConfidence, string RootChangeId);

    private sealed record Candidate(string NeighborId, string ParentId, Edge Edge, Confidence PathConfidence, string RootChangeId);

    public static ChangeImpactReport Analyze(
        Graph before, SnapshotManifest beforeManifest, Graph after, SnapshotManifest afterManifest,
        InsightSnapshot? headInsight = null, InsightSnapshot? baseInsight = null,
        ChangeImpactOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(beforeManifest);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(afterManifest);
        cancellationToken.ThrowIfCancellationRequested();

        var limits = (options ?? ChangeImpactOptions.Default).Clamp();
        headInsight ??= new InsightBuilder().Build(after, afterManifest);
        var headModulesByNode = headInsight.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId, StringComparer.Ordinal);
        var headModules = headInsight.Modules.ToDictionary(m => m.Id, StringComparer.Ordinal);
        var afterNodes = IndexNodes(after);
        var beforeNodes = IndexNodes(before);

        var diff = SnapshotDiff.Compare(before, after);
        var changedFields = diff.ChangedNodes.ToDictionary(c => c.Id, c => c.Fields, StringComparer.Ordinal);
        var changedSymbols = BuildChangedSymbols(diff, changedFields, beforeNodes, afterNodes, headModulesByNode, baseInsight);

        var needsBase = changedSymbols.Any(s => s.Change == "removed");
        if (needsBase && baseInsight is null)
        {
            baseInsight = new InsightBuilder().Build(before, beforeManifest);
        }
        var baseModulesByNode = baseInsight?.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId, StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        if (needsBase)
        {
            changedSymbols = BuildChangedSymbols(diff, changedFields, beforeNodes, afterNodes, headModulesByNode, baseInsight);
        }

        var incompleteFacts = before.Diagnostics.Any(d => IsIncompleteDiagnostic(d.Code))
            || after.Diagnostics.Any(d => IsIncompleteDiagnostic(d.Code));
        var changedIds = changedSymbols.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);

        var incoming = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        foreach (var edge in after.Edges)
        {
            if (!ReverseDependencyKinds.Contains(edge.Kind)) continue;
            if (!incoming.TryGetValue(edge.To, out var list)) incoming[edge.To] = list = [];
            list.Add(edge);
        }
        var outgoingExposes = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        foreach (var edge in after.Edges)
        {
            if (edge.Kind != EdgeKinds.Exposes) continue;
            if (!outgoingExposes.TryGetValue(edge.From, out var list)) outgoingExposes[edge.From] = list = [];
            list.Add(edge);
        }
        var beforeIncoming = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        var beforeOutgoingExposes = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        if (needsBase)
        {
            foreach (var edge in before.Edges)
            {
                if (ReverseDependencyKinds.Contains(edge.Kind))
                {
                    if (!beforeIncoming.TryGetValue(edge.To, out var list)) beforeIncoming[edge.To] = list = [];
                    list.Add(edge);
                }
                else if (edge.Kind == EdgeKinds.Exposes)
                {
                    if (!beforeOutgoingExposes.TryGetValue(edge.From, out var list)) beforeOutgoingExposes[edge.From] = list = [];
                    list.Add(edge);
                }
            }
        }

        var visited = new HashSet<string>(changedIds, StringComparer.Ordinal);
        var affected = new Dictionary<string, ChangeImpactAffected>(StringComparer.Ordinal);
        var gaps = new Dictionary<string, ChangeImpactGap>(StringComparer.Ordinal);
        var truncatedByNodeCap = false;
        var reachedDepthLimit = false;
        var hasHeuristicEdge = false;

        var existingSeeds = changedSymbols
            .Where(s => s.Change != "removed" && afterNodes.ContainsKey(s.Id))
            .Select(s => new ReverseState(s.Id, 0, Confidence.Exact, s.Id))
            .OrderBy(s => s.Id, StringComparer.Ordinal)
            .ToList();
        var removedSeeds = changedSymbols
            .Where(s => s.Change == "removed")
            .Select(s => s.Id)
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

        var frontier = existingSeeds;
        var depth = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (frontier.Count == 0 && (depth > 0 || removedSeeds.Count == 0)) break;

            // Expand removed seeds from base edges only for the first layer.
            var candidates = new List<Candidate>();
            if (depth == 0)
            {
                foreach (var seed in removedSeeds)
                    CollectCandidates(seed, seed, Confidence.Exact, seed, beforeIncoming, beforeOutgoingExposes, before, beforeNodes, afterNodes, changedIds, visited, candidates, gaps, baseModulesByNode);
            }
            foreach (var state in frontier)
                CollectCandidates(state.Id, state.Id, state.PathConfidence, state.RootChangeId, incoming, outgoingExposes, after, afterNodes, afterNodes, changedIds, visited, candidates, gaps, headModulesByNode);

            var ordered = candidates
                .OrderBy(c => c.NeighborId, StringComparer.Ordinal)
                .ThenBy(c => (int)c.PathConfidence)
                .ThenBy(c => c.Edge.Kind, StringComparer.Ordinal)
                .ThenBy(c => c.ParentId, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.From, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.To, StringComparer.Ordinal)
                .ThenBy(c => c.Edge.Span?.FilePath ?? "", StringComparer.Ordinal)
                .ThenBy(c => c.Edge.Span?.StartLine ?? 0)
                .ThenBy(c => c.Edge.Span?.StartColumn ?? 0)
                .ToList();

            if (depth >= limits.MaxDepth)
            {
                if (ordered.Any(c => !visited.Contains(c.NeighborId)) && ordered.Count > 0) reachedDepthLimit = true;
                break;
            }

            var nextFrontier = new List<ReverseState>();
            var seenInLayer = new HashSet<string>(StringComparer.Ordinal);
            foreach (var candidate in ordered)
            {
                if (visited.Contains(candidate.NeighborId)) continue;
                if (!seenInLayer.Add(candidate.NeighborId)) continue;
                if (affected.Count >= limits.MaxNodes)
                {
                    truncatedByNodeCap = true;
                    break;
                }
                var node = afterNodes[candidate.NeighborId];
                var pathConfidence = MinConfidence(candidate.PathConfidence, candidate.Edge.Confidence);
                if (pathConfidence == Confidence.Heuristic) hasHeuristicEdge = true;
                headModulesByNode.TryGetValue(node.Id, out var moduleId);
                var record = new ChangeImpactAffected(
                    node.Id, node.Kind, node.Name, moduleId, node.Span?.FilePath, node.Span,
                    depth + 1, pathConfidence, candidate.RootChangeId, candidate.Edge.Kind, candidate.ParentId, candidate.Edge.Confidence);
                affected[node.Id] = record;
                visited.Add(node.Id);
                nextFrontier.Add(new ReverseState(node.Id, depth + 1, pathConfidence, candidate.RootChangeId));
            }
            if (truncatedByNodeCap) break;
            frontier = nextFrontier.OrderBy(s => s.Id, StringComparer.Ordinal).ToList();
            depth++;
            if (frontier.Count == 0) break;
        }

        var affectedList = affected.Values
            .OrderBy(a => a.Depth)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .ToList();

        var orderedGaps = gaps.Values
            .OrderBy(g => g.From, StringComparer.Ordinal)
            .ThenBy(g => g.Kind, StringComparer.Ordinal)
            .ThenBy(g => g.To, StringComparer.Ordinal)
            .ThenBy(g => g.Span?.FilePath ?? "", StringComparer.Ordinal)
            .ThenBy(g => g.Span?.StartLine ?? 0)
            .ThenBy(g => g.Span?.StartColumn ?? 0)
            .ToList();
        var gapsTruncated = orderedGaps.Count > limits.MaxGaps;
        var unresolvedGaps = orderedGaps.Take(limits.MaxGaps).ToList();

        var groups = BuildGroups(affectedList, afterNodes, headModules, after);
        var totalFiles = after.Nodes
            .Select(n => n.Span?.FilePath)
            .Where(p => !string.IsNullOrEmpty(p))
            .Distinct(StringComparer.Ordinal)
            .Count();
        var affectedFileCount = groups.Files.Count;
        var affectedFileBasisPoints = totalFiles > 0
            ? (int)Math.Min(10000, ((long)affectedFileCount * 10000 + totalFiles / 2) / totalFiles)
            : 0;

        var truncated = reachedDepthLimit || truncatedByNodeCap || gapsTruncated;
        var unresolved = incompleteFacts || truncated || unresolvedGaps.Count > 0;
        var confidence = unresolved ? Confidence.Unresolved : hasHeuristicEdge ? Confidence.Heuristic : Confidence.Exact;
        var summary = new ChangeImpactSummary(
            changedSymbols.Count, affectedList.Count, totalFiles, affectedFileCount, affectedFileBasisPoints,
            groups.Modules.Count, groups.Endpoints.Count, groups.Jobs.Count, groups.Tests.Count, unresolvedGaps.Count);
        var flags = new ChangeImpactFlags(reachedDepthLimit, truncatedByNodeCap, gapsTruncated, incompleteFacts, truncated);

        return new ChangeImpactReport(
            Schema, beforeManifest.Id.Value, afterManifest.Id.Value, Scope, confidence, truncated, incompleteFacts,
            limits, summary, flags, changedSymbols, affectedList, groups, unresolvedGaps);
    }

    private static List<ChangeImpactSymbol> BuildChangedSymbols(
        DiffResult diff, Dictionary<string, IReadOnlyList<string>> changedFields,
        Dictionary<string, Node> beforeNodes, Dictionary<string, Node> afterNodes,
        Dictionary<string, string> headModules, InsightSnapshot? baseInsight)
    {
        var baseModules = baseInsight?.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId, StringComparer.Ordinal)
            ?? new Dictionary<string, string>(StringComparer.Ordinal);
        var result = new List<ChangeImpactSymbol>();
        foreach (var id in diff.AddedNodes)
        {
            if (afterNodes.TryGetValue(id, out var node) && IsImpactSymbol(node.Kind))
                result.Add(Symbol(node, "added", [], headModules, baseModules));
        }
        foreach (var id in diff.RemovedNodes)
        {
            if (beforeNodes.TryGetValue(id, out var node) && IsImpactSymbol(node.Kind))
                result.Add(Symbol(node, "removed", [], headModules, baseModules));
        }
        foreach (var change in diff.ChangedNodes)
        {
            if (afterNodes.TryGetValue(change.Id, out var node) && IsImpactSymbol(node.Kind))
                result.Add(Symbol(node, "changed", changedFields.GetValueOrDefault(change.Id) ?? [], headModules, baseModules));
        }
        foreach (var id in diff.MovedNodes)
        {
            if (afterNodes.TryGetValue(id, out var node) && IsImpactSymbol(node.Kind))
                result.Add(Symbol(node, "moved", [], headModules, baseModules));
        }
        return result.OrderBy(s => s.Id, StringComparer.Ordinal).ThenBy(s => s.Change, StringComparer.Ordinal).ToList();
    }

    private static ChangeImpactSymbol Symbol(Node node, string change, IReadOnlyList<string> fields,
        Dictionary<string, string> headModules, Dictionary<string, string> baseModules)
    {
        var moduleId = headModules.TryGetValue(node.Id, out var head) ? head
            : baseModules.TryGetValue(node.Id, out var b) ? b : null;
        return new ChangeImpactSymbol(node.Id, change, node.Kind, node.Name, moduleId, node.Span?.FilePath, fields, node.Span, Confidence.Exact);
    }

    private static bool IsImpactSymbol(string kind) =>
        kind is NodeKinds.Callable or NodeKinds.Type or NodeKinds.Field or NodeKinds.Property or NodeKinds.Endpoint or NodeKinds.External;

    private static Dictionary<string, Node> IndexNodes(Graph graph)
    {
        var map = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes) map.TryAdd(node.Id, node);
        return map;
    }

    private static void CollectCandidates(
        string currentId, string parentId, Confidence parentConfidence, string rootChangeId,
        Dictionary<string, List<Edge>> incoming, Dictionary<string, List<Edge>> outgoingExposes,
        Graph graph, Dictionary<string, Node> graphNodes, Dictionary<string, Node> afterNodes,
        HashSet<string> changedIds, HashSet<string> visited, List<Candidate> candidates,
        Dictionary<string, ChangeImpactGap> gaps, Dictionary<string, string> moduleByNode)
    {
        if (incoming.TryGetValue(currentId, out var incomingEdges))
        {
            foreach (var edge in incomingEdges)
                Add(edge, edge.From, currentId, parentId, parentConfidence, rootChangeId);
        }
        if (outgoingExposes.TryGetValue(currentId, out var exposes))
        {
            foreach (var edge in exposes)
                Add(edge, edge.To, currentId, parentId, parentConfidence, rootChangeId);
        }

        void Add(Edge edge, string neighborId, string parentNodeId, string parent, Confidence parentConfidenceValue, string root)
        {
            if (edge.Confidence == Confidence.Unresolved)
            {
                var module = moduleByNode.TryGetValue(edge.From, out var m) ? m : null;
                var key = GapKey(edge, neighborId);
                if (!gaps.ContainsKey(key))
                    gaps[key] = new ChangeImpactGap(edge.From, edge.Kind, edge.To, module, edge.Span, Confidence.Unresolved);
            }
            if (neighborId == currentId || changedIds.Contains(neighborId) || visited.Contains(neighborId)) return;
            if (!afterNodes.ContainsKey(neighborId)) return;
            candidates.Add(new Candidate(neighborId, parent, edge, parentConfidenceValue, root));
        }
    }

    private static string GapKey(Edge edge, string neighborId)
    {
        var span = edge.Span;
        return $"{edge.From}\u001f{edge.Kind}\u001f{edge.To}\u001f{edge.Confidence}\u001f{neighborId}\u001f{span?.FilePath}\u001f{span?.StartLine}\u001f{span?.StartColumn}\u001f{span?.EndLine}\u001f{span?.EndColumn}";
    }

    private static Confidence MinConfidence(Confidence left, Confidence right) => (Confidence)Math.Max((int)left, (int)right);

    private static ChangeImpactGroups BuildGroups(
        List<ChangeImpactAffected> affected, Dictionary<string, Node> afterNodes,
        Dictionary<string, InsightModule> modules, Graph after)
    {
        var files = affected
            .Where(a => !string.IsNullOrEmpty(a.FilePath))
            .GroupBy(a => a.FilePath!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ChangeImpactGroup(
                g.Key,
                g.Select(i => i.ModuleId).Where(m => m is not null).OrderBy(m => m, StringComparer.Ordinal).FirstOrDefault(),
                g.Count(),
                g.OrderBy(i => i.Depth).ThenBy(i => i.Id, StringComparer.Ordinal).ToList()))
            .ToList();

        var moduleGroups = affected
            .Where(a => a.ModuleId is not null)
            .GroupBy(a => a.ModuleId!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new ChangeImpactGroup(
                g.Key, g.Key, g.Count(),
                g.OrderBy(i => i.Depth).ThenBy(i => i.Id, StringComparer.Ordinal).ToList()))
            .ToList();

        var endpoints = new List<ChangeImpactGroup>();
        var jobs = new List<ChangeImpactGroup>();
        var tests = new List<ChangeImpactGroup>();
        foreach (var item in affected)
        {
            if (!afterNodes.TryGetValue(item.Id, out var node)) continue;
            if (IsEndpoint(node))
                endpoints.Add(new ChangeImpactGroup(item.Id, item.ModuleId, 1, [item]));
            if (IsJob(node))
                jobs.Add(new ChangeImpactGroup(item.Id, item.ModuleId, 1, [item]));
            if (IsTest(node, item.ModuleId, modules, item.FilePath))
                tests.Add(new ChangeImpactGroup(item.Id, item.ModuleId, 1, [item]));
        }
        endpoints = endpoints.OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        jobs = jobs.OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        tests = tests.OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        _ = after;
        return new ChangeImpactGroups(files, moduleGroups, endpoints, jobs, tests);
    }

    private static bool IsEndpoint(Node node) =>
        node.Kind == NodeKinds.Endpoint || IsTrue(node, "dotnet.httpHandler");

    private static bool IsJob(Node node) =>
        Facet(node, "jcl.kind") == "job" || Facet(node, "cobol.kind") == "program";

    private static bool IsTest(Node node, string? moduleId, Dictionary<string, InsightModule> modules, string? filePath)
    {
        if (IsTrue(node, CoreFacets.Test)) return true;
        if (moduleId is not null && modules.TryGetValue(moduleId, out var module) && module.Layer == "test") return true;
        if (string.IsNullOrEmpty(filePath)) return false;
        var path = filePath.Replace('\\', '/');
        var segments = path.Split('/');
        if (segments.Any(s => s.Equals("tests", StringComparison.OrdinalIgnoreCase)
            || s.Equals("test", StringComparison.OrdinalIgnoreCase)
            || s.Equals("__tests__", StringComparison.OrdinalIgnoreCase))) return true;
        var name = segments[^1];
        return name.Contains(".test.", StringComparison.OrdinalIgnoreCase)
            || name.Contains(".spec.", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Tests.cs", StringComparison.OrdinalIgnoreCase)
            || name.EndsWith("Test.cs", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsTrue(Node node, string key) => Facet(node, key) == "true";

    private static string? Facet(Node node, string key) => node.Facets.TryGetValue(key, out var value) ? value : null;

    private static bool IsIncompleteDiagnostic(string code)
    {
        foreach (var marker in IncompleteDiagnosticMarkers)
            if (code.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
