using CodeAtlas.Core;
using CodeAtlas.History;

namespace CodeAtlas.Insights;

/// <summary>
/// Builds a deterministic insights/1 artifact from a snapshot graph. The graph is read only;
/// module/layer mapping and edge aggregation never change L0 facts or the snapshot ID.
/// </summary>
public sealed class InsightBuilder
{
    private const int MaxEvidencePerDependency = 3;
    private readonly AnalysisConfig _config;

    public InsightBuilder(AnalysisConfig? config = null)
    {
        _config = config ?? AnalysisConfig.Empty;
    }

    public InsightSnapshot Build(Graph graph, SnapshotManifest manifest, CancellationToken cancellationToken = default) =>
        BuildCore(graph, manifest, null, cancellationToken);

    public InsightSnapshot Build(Graph graph, SnapshotManifest manifest, HistoryReadResult history, CancellationToken cancellationToken = default) =>
        BuildCore(graph, manifest, history, cancellationToken);

    private InsightSnapshot BuildCore(Graph graph, SnapshotManifest manifest, HistoryReadResult? history, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var nodes = graph.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);

        var children = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var parents = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge.Kind is not (EdgeKinds.Contains or EdgeKinds.Declares)) continue;
            if (!nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To)) continue;
            if (!children.TryGetValue(edge.From, out var childSet))
                children[edge.From] = childSet = new SortedSet<string>(StringComparer.Ordinal);
            childSet.Add(edge.To);
            if (!parents.TryGetValue(edge.To, out var parentSet))
                parents[edge.To] = parentSet = new SortedSet<string>(StringComparer.Ordinal);
            parentSet.Add(edge.From);
        }

        var pathCache = new Dictionary<string, string?>(StringComparer.Ordinal);
        string? ResolveNodePath(string nodeId)
        {
            if (pathCache.TryGetValue(nodeId, out var cached)) return cached;
            var node = nodes[nodeId];
            if (node.Kind == NodeKinds.Project)
                return pathCache[nodeId] = ProjectPathOf(node);
            var own = SourcePathOf(node);
            if (own is not null)
                return pathCache[nodeId] = own;

            var queue = new Queue<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal) { nodeId };
            queue.Enqueue(nodeId);
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!parents.TryGetValue(current, out var parentSet)) continue;
                foreach (var parent in parentSet)
                {
                    if (!seen.Add(parent)) continue;
                    var parentNode = nodes[parent];
                    if (parentNode.Kind == NodeKinds.Project) continue;
                    var parentPath = SourcePathOf(parentNode);
                    if (parentPath is not null)
                        return pathCache[nodeId] = parentPath;
                    queue.Enqueue(parent);
                }
            }
            return pathCache[nodeId] = null;
        }

        var namespaceCache = new Dictionary<string, string>(StringComparer.Ordinal);
        var visitingNamespaces = new HashSet<string>(StringComparer.Ordinal);
        string FullNamespace(string namespaceId)
        {
            if (namespaceCache.TryGetValue(namespaceId, out var cached)) return cached;
            if (!nodes.TryGetValue(namespaceId, out var node)) return "";
            if (node.Kind != NodeKinds.Namespace) return node.Name;
            if (!visitingNamespaces.Add(namespaceId)) return node.Name;
            string? parentName = null;
            if (parents.TryGetValue(namespaceId, out var parentSet))
                foreach (var parent in parentSet)
                    if (nodes[parent].Kind == NodeKinds.Namespace)
                    {
                        parentName = FullNamespace(parent);
                        break;
                    }
            var result = parentName is null ? node.Name : parentName + "." + node.Name;
            visitingNamespaces.Remove(namespaceId);
            namespaceCache[namespaceId] = result;
            return result;
        }

        string? NamespaceNameFor(Node node)
        {
            if (node.Kind == NodeKinds.Namespace) return FullNamespace(node.Id);
            var seen = new HashSet<string>(StringComparer.Ordinal) { node.Id };
            var level = new List<string> { node.Id };
            while (level.Count > 0)
            {
                var next = new List<string>();
                foreach (var id in level)
                {
                    if (!parents.TryGetValue(id, out var parentSet)) continue;
                    foreach (var parent in parentSet)
                    {
                        if (!seen.Add(parent)) continue;
                        if (nodes[parent].Kind == NodeKinds.Namespace)
                            return FullNamespace(parent);
                        next.Add(parent);
                    }
                }
                level = next;
            }
            return null;
        }

        var projectNodes = graph.Nodes.Where(n => n.Kind == NodeKinds.Project).OrderBy(n => n.Id, StringComparer.Ordinal).ToList();
        var projectNameCounts = projectNodes.GroupBy(n => n.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
        var projectModules = new Dictionary<string, ProjectModule>(StringComparer.Ordinal);
        foreach (var project in projectNodes)
        {
            var path = ProjectPathOf(project);
            var name = project.Name.Length == 0 ? project.Id : project.Name;
            var moduleId = "project:" + name;
            if (projectNameCounts[name] > 1) moduleId += "@" + (path ?? project.Id);
            var layer = IsTestProject(project) ? InsightTexts.LayerTest : InsightTexts.LayerUnclassified;
            var root = "project:" + (path ?? project.Id);
            projectModules[project.Id] = new ProjectModule(moduleId, name, layer, root, project);
        }

        // Project ownership: seed by file path and project node, then propagate down contains/declares.
        var owners = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        void AddOwner(string nodeId, string projectId)
        {
            if (!owners.TryGetValue(nodeId, out var set))
                owners[nodeId] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(projectId);
        }
        foreach (var project in projectNodes) AddOwner(project.Id, project.Id);

        var fileOwners = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (edge.Kind != EdgeKinds.Contains) continue;
            if (!nodes.TryGetValue(edge.From, out var fromNode) || fromNode.Kind != NodeKinds.Project) continue;
            if (!nodes.TryGetValue(edge.To, out var toNode) || toNode.Kind != NodeKinds.File) continue;
            var path = SourcePathOf(toNode);
            if (path is null) continue;
            if (!fileOwners.TryGetValue(path, out var set))
                fileOwners[path] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(edge.From);
        }
        foreach (var node in graph.Nodes)
        {
            if (node.Kind == NodeKinds.Project) continue;
            var path = SourcePathOf(node);
            if (path is null || !fileOwners.TryGetValue(path, out var projectIds)) continue;
            foreach (var projectId in projectIds) AddOwner(node.Id, projectId);
        }

        var queue = new Queue<string>();
        var queued = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            if (owners.TryGetValue(node.Id, out var set) && set.Count > 0 && queued.Add(node.Id))
                queue.Enqueue(node.Id);
        while (queue.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parent = queue.Dequeue();
            queued.Remove(parent);
            if (!owners.TryGetValue(parent, out var parentOwners) || parentOwners.Count == 0) continue;
            if (!children.TryGetValue(parent, out var childSet)) continue;
            var snapshot = parentOwners.ToArray();
            foreach (var child in childSet)
            {
                if (!owners.TryGetValue(child, out var childOwners))
                    owners[child] = childOwners = new SortedSet<string>(StringComparer.Ordinal);
                var changed = false;
                foreach (var projectId in snapshot)
                    if (childOwners.Add(projectId)) changed = true;
                if (changed && queued.Add(child)) queue.Enqueue(child);
            }
        }

        var moduleAccs = new Dictionary<string, ModuleAccumulator>(StringComparer.Ordinal);
        ModuleAccumulator Configured(AnalysisModuleConfig config)
        {
            if (!moduleAccs.TryGetValue(config.Id, out var acc))
            {
                acc = new ModuleAccumulator(config.Id, config.Name, config.Layer, "configured");
                moduleAccs[config.Id] = acc;
            }
            return acc;
        }
        ModuleAccumulator InferredProject(ProjectModule project)
        {
            if (!moduleAccs.TryGetValue(project.ModuleId, out var acc))
            {
                acc = new ModuleAccumulator(project.ModuleId, project.Name, project.Layer, "inferred-project");
                moduleAccs[project.ModuleId] = acc;
            }
            acc.Roots.Add(project.Root);
            return acc;
        }
        ModuleAccumulator InferredPath(string segment)
        {
            var id = "path:" + segment;
            if (!moduleAccs.TryGetValue(id, out var acc))
            {
                var name = segment == "." ? "root" : segment;
                acc = new ModuleAccumulator(id, name, InsightTexts.LayerUnclassified, "inferred-path");
                moduleAccs[id] = acc;
            }
            acc.Roots.Add("path:" + segment);
            return acc;
        }

        var diagnostics = new List<InsightDiagnostic>();
        var nodeModules = new Dictionary<string, string>(StringComparer.Ordinal);
        var eligibleCount = 0;
        foreach (var node in graph.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.Kind is NodeKinds.External or NodeKinds.Endpoint or NodeKinds.Repository) continue;
            eligibleCount++;

            var ownerIds = owners.TryGetValue(node.Id, out var ownerSet) ? ownerSet.ToList() : [];
            if (ownerIds.Count > 1)
                diagnostics.Add(new InsightDiagnostic(InsightTexts.CodeNodeMultipleOwners,
                    InsightTexts.NodeMultipleOwners(node.Id, ownerIds.Count), node.Id));
            var primaryOwner = ownerIds.Count > 0 ? projectModules.GetValueOrDefault(ownerIds[0]) : null;
            var ownPath = ResolveNodePath(node.Id) ?? (primaryOwner is null ? null : ProjectPathOf(primaryOwner.Node));
            var namespaceName = NamespaceNameFor(node);

            ModuleAccumulator? mapped = null;
            if (ownPath is not null && _config.MatchPath(ownPath) is { } pathMatch)
            {
                mapped = Configured(pathMatch.Module);
                mapped.Roots.Add("path:" + pathMatch.Selector);
            }
            else if (namespaceName is not null && _config.MatchNamespace(namespaceName) is { } namespaceMatch)
            {
                mapped = Configured(namespaceMatch.Module);
                mapped.Roots.Add("namespace:" + namespaceMatch.Selector);
            }
            else
            {
                var projectMatches = new List<(AnalysisModuleConfig Module, ProjectModule Project)>();
                foreach (var ownerId in ownerIds)
                {
                    if (!projectModules.TryGetValue(ownerId, out var project)) continue;
                    var projectPath = ProjectPathOf(project.Node);
                    foreach (var module in _config.Modules)
                    {
                        foreach (var selector in module.Projects)
                        {
                            if (selector == project.Node.Name || selector == projectPath || selector == project.Node.Id)
                            {
                                projectMatches.Add((module, project));
                                break;
                            }
                        }
                    }
                }
                if (projectMatches.Count > 0)
                {
                    projectMatches.Sort((a, b) =>
                    {
                        var c = string.CompareOrdinal(a.Module.Id, b.Module.Id);
                        return c != 0 ? c : string.CompareOrdinal(a.Project.ModuleId, b.Project.ModuleId);
                    });
                    var distinctModules = projectMatches.Select(m => m.Module.Id).Distinct(StringComparer.Ordinal).ToList();
                    if (distinctModules.Count > 1)
                        diagnostics.Add(new InsightDiagnostic(InsightTexts.CodeModuleAmbiguous,
                            InsightTexts.ModuleAmbiguous(node.Id, string.Join(", ", distinctModules)), node.Id));
                    var chosen = projectMatches[0];
                    mapped = Configured(chosen.Module);
                    mapped.Roots.Add(chosen.Project.Root);
                }
                else if (primaryOwner is not null)
                {
                    mapped = InferredProject(primaryOwner);
                }
                else if (ownPath is not null)
                {
                    var slash = ownPath.IndexOf('/');
                    var segment = slash < 0 ? "." : ownPath[..slash];
                    if (segment.Length == 0) segment = ".";
                    mapped = InferredPath(segment);
                }
            }

            if (mapped is null)
            {
                diagnostics.Add(new InsightDiagnostic(InsightTexts.CodeNodeUnmapped, InsightTexts.NodeUnmapped(node.Id), node.Id));
                continue;
            }
            mapped.NodeCount++;
            if (node.Kind != NodeKinds.Project && ResolveNodePath(node.Id) is { } sourcePath)
                mapped.Files.Add(sourcePath);
            nodeModules[node.Id] = mapped.Id;
        }

        var dependencyAccs = new Dictionary<(string From, string To), DependencyAccumulator>();
        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge.Kind is EdgeKinds.Contains or EdgeKinds.Declares) continue;
            if (!nodeModules.TryGetValue(edge.From, out var fromModule) || !nodeModules.TryGetValue(edge.To, out var toModule)) continue;
            if (fromModule == toModule) continue;
            if (!dependencyAccs.TryGetValue((fromModule, toModule), out var acc))
                dependencyAccs[(fromModule, toModule)] = acc = new DependencyAccumulator();
            acc.Add(edge);
        }

        var dependencies = dependencyAccs
            .OrderBy(kv => kv.Key.From, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.To, StringComparer.Ordinal)
            .Select(kv => new InsightDependency(kv.Key.From, kv.Key.To, kv.Value.EdgeCount,
                kv.Value.Kinds.Select(k => new InsightCount(k.Key, k.Value)).ToArray(),
                kv.Value.Confidences.Select(k => new InsightCount(k.Key, k.Value)).ToArray(),
                kv.Value.Evidence.ToArray()))
            .ToArray();
        var cycles = FindCycles(dependencies);

        var modules = moduleAccs.Values.OrderBy(a => a.Id, StringComparer.Ordinal)
            .Select(a => new InsightModule(a.Id, a.Name, a.Layer, a.Basis, a.Roots.ToArray(), a.NodeCount, a.Files.Count))
            .ToArray();
        var assignments = nodeModules.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new InsightAssignment(kv.Key, kv.Value)).ToArray();

        HistorySnapshot? historySnapshot = null;
        Dictionary<string, List<string>>? modulesByPath = null;
        var historyModules = Array.Empty<InsightHistoryModule>();
        if (history is not null)
        {
            historySnapshot = history.Snapshot;
            foreach (var diagnostic in history.Diagnostics)
                diagnostics.Add(new InsightDiagnostic(diagnostic.Code, diagnostic.Message, null));
            if (historySnapshot is not null)
            {
                modulesByPath = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                foreach (var module in moduleAccs.Values.OrderBy(a => a.Id, StringComparer.Ordinal))
                {
                    foreach (var path in module.Files)
                    {
                        if (!modulesByPath.TryGetValue(path, out var moduleIds))
                            modulesByPath[path] = moduleIds = [];
                        moduleIds.Add(module.Id);
                    }
                }
                var historyAccs = new Dictionary<string, HistoryModuleAccumulator>(StringComparer.Ordinal);
                foreach (var file in historySnapshot.Files)
                {
                    if (!modulesByPath.TryGetValue(file.Path, out var moduleIds)) continue;
                    foreach (var moduleId in moduleIds)
                    {
                        if (!historyAccs.TryGetValue(moduleId, out var acc))
                            historyAccs[moduleId] = acc = new HistoryModuleAccumulator(moduleId);
                        acc.Add(file);
                    }
                }
                historyModules = historyAccs.Values.OrderBy(a => a.Module, StringComparer.Ordinal)
                    .Select(a => a.ToResult()).ToArray();
            }
        }

        var resolvedPaths = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var node in graph.Nodes)
            resolvedPaths[node.Id] = ResolveNodePath(node.Id);
        var debt = BuildDebt(graph, nodes, nodeModules, moduleAccs, resolvedPaths, historySnapshot,
            historyModules, modulesByPath, diagnostics, cancellationToken);
        var risk = BuildRisk(graph, nodes, nodeModules, moduleAccs, cancellationToken);

        diagnostics.Sort((a, b) =>
        {
            var c = string.CompareOrdinal(a.Code, b.Code);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Subject ?? "", b.Subject ?? "");
            return c != 0 ? c : string.CompareOrdinal(a.Message, b.Message);
        });

        var metrics = new InsightMetrics(
            graph.Nodes.Count,
            graph.Edges.Count,
            modules.Length,
            assignments.Length,
            eligibleCount - assignments.Length,
            dependencies.Length,
            dependencies.Sum(d => d.EdgeCount),
            cycles.Length);

        var draft = new InsightSnapshot
        {
            SourceSnapshotId = manifest.Id.Value,
            AnalysisConfigHash = _config.Hash(),
            History = historySnapshot,
            HistoryModules = historyModules,
            Metrics = metrics,
            Debt = debt,
            Risk = risk,
            Modules = modules,
            Assignments = assignments,
            Dependencies = dependencies,
            Cycles = cycles,
            Diagnostics = diagnostics.ToArray(),
        };
        var id = InsightJson.ComputeId(draft);
        return draft with { InsightId = id };
    }

    private static InsightCycle[] FindCycles(IReadOnlyList<InsightDependency> dependencies)
    {
        var adjacencySets = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        var transposeSets = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
        foreach (var dep in dependencies)
        {
            if (!adjacencySets.TryGetValue(dep.From, out var outSet))
                adjacencySets[dep.From] = outSet = new SortedSet<string>(StringComparer.Ordinal);
            outSet.Add(dep.To);
            if (!transposeSets.TryGetValue(dep.To, out var inSet))
                transposeSets[dep.To] = inSet = new SortedSet<string>(StringComparer.Ordinal);
            inSet.Add(dep.From);
        }
        var vertices = adjacencySets.Keys.Concat(transposeSets.Keys).Distinct(StringComparer.Ordinal)
            .OrderBy(v => v, StringComparer.Ordinal).ToList();
        if (vertices.Count == 0) return [];
        var adjacency = adjacencySets.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal);
        var transpose = transposeSets.ToDictionary(kv => kv.Key, kv => kv.Value.ToList(), StringComparer.Ordinal);

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var start in vertices)
        {
            if (!visited.Add(start)) continue;
            var stack = new Stack<(string Node, int Next)>();
            stack.Push((start, 0));
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                var neighbors = adjacency.TryGetValue(node, out var list) ? list : [];
                if (next < neighbors.Count)
                {
                    stack.Push((node, next + 1));
                    var neighbor = neighbors[next];
                    if (visited.Add(neighbor)) stack.Push((neighbor, 0));
                }
                else
                {
                    order.Add(node);
                }
            }
        }

        visited.Clear();
        var components = new List<List<string>>();
        for (var i = order.Count - 1; i >= 0; i--)
        {
            var start = order[i];
            if (!visited.Add(start)) continue;
            var component = new List<string>();
            var stack = new Stack<string>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                var node = stack.Pop();
                component.Add(node);
                if (!transpose.TryGetValue(node, out var neighbors)) continue;
                foreach (var neighbor in neighbors)
                    if (visited.Add(neighbor)) stack.Push(neighbor);
            }
            if (component.Count > 1)
            {
                component.Sort(StringComparer.Ordinal);
                components.Add(component);
            }
        }

        var result = new List<InsightCycle>();
        foreach (var component in components)
        {
            var members = new HashSet<string>(component, StringComparer.Ordinal);
            var kinds = new SortedSet<string>(StringComparer.Ordinal);
            var count = 0;
            foreach (var dep in dependencies)
            {
                if (!members.Contains(dep.From) || !members.Contains(dep.To)) continue;
                count++;
                foreach (var kind in dep.EdgeKinds) kinds.Add(kind.Key);
            }
            result.Add(new InsightCycle(component.ToArray(), count, kinds.ToArray()));
        }
        result.Sort((a, b) => string.CompareOrdinal(string.Join("\0", a.Modules), string.Join("\0", b.Modules)));
        return result.ToArray();
    }

    private static InsightDebt BuildDebt(
        Graph graph,
        IReadOnlyDictionary<string, Node> nodes,
        IReadOnlyDictionary<string, string> nodeModules,
        IReadOnlyDictionary<string, ModuleAccumulator> moduleAccs,
        IReadOnlyDictionary<string, string?> nodePaths,
        HistorySnapshot? historySnapshot,
        IReadOnlyList<InsightHistoryModule> historyModules,
        IReadOnlyDictionary<string, List<string>>? modulesByPath,
        List<InsightDiagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        var unresolvedAccs = new Dictionary<(string Module, string To, string Kind), UnresolvedLinkAccumulator>();
        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge.Kind is EdgeKinds.Contains or EdgeKinds.Declares) continue;
            if (edge.Confidence != Confidence.Unresolved) continue;
            if (!nodeModules.TryGetValue(edge.From, out var moduleId)) continue;
            var key = (moduleId, edge.To, edge.Kind);
            if (!unresolvedAccs.TryGetValue(key, out var acc))
                unresolvedAccs[key] = acc = new UnresolvedLinkAccumulator();
            acc.Add(edge);
        }
        var unresolvedLinks = unresolvedAccs
            .OrderBy(kv => kv.Key.Module, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.To, StringComparer.Ordinal)
            .ThenBy(kv => kv.Key.Kind, StringComparer.Ordinal)
            .Select(kv => kv.Value.ToResult(kv.Key.Module, kv.Key.To, kv.Key.Kind))
            .ToArray();

        var incomingReferences = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            if (edge.Kind is EdgeKinds.Contains or EdgeKinds.Declares) continue;
            if (nodes.ContainsKey(edge.To)) incomingReferences.Add(edge.To);
        }

        var entryPoints = FlowQueries.EntryPoints(new InMemoryGraphQuery(graph));
        var entryPointIds = new HashSet<string>(entryPoints.Select(n => n.Id), StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        var traversalTruncated = false;
        foreach (var entry in entryPoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (visited.Contains(entry.Id)) continue;
            if (visited.Count >= FlowQueries.MaxVisited)
            {
                traversalTruncated = true;
                break;
            }
            visited.Add(entry.Id);
            queue.Enqueue(entry.Id);
        }

        var flowNeighbors = new Dictionary<string, List<(string Target, Edge Edge, bool Reversed)>>(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To)) continue;
            var isFlow = edge.Kind is EdgeKinds.Contains or EdgeKinds.Calls or EdgeKinds.References
                or EdgeKinds.DependsOn or EdgeKinds.Consumes;
            var isEndpointExpose = edge.Kind == EdgeKinds.Exposes && nodes[edge.To].Kind == NodeKinds.Endpoint;
            if (!isFlow && !isEndpointExpose) continue;
            if (isFlow)
                AddFlowNeighbor(flowNeighbors, edge.From, edge.To, edge, reversed: false);
            if (isEndpointExpose)
                AddFlowNeighbor(flowNeighbors, edge.To, edge.From, edge, reversed: true);
        }
        foreach (var list in flowNeighbors.Values)
        {
            list.Sort((a, b) =>
            {
                if (a.Reversed != b.Reversed) return a.Reversed ? -1 : 1;
                var c = string.CompareOrdinal(a.Target, b.Target);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Edge.Kind, b.Edge.Kind);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Edge.From, b.Edge.From);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Edge.To, b.Edge.To);
                if (c != 0) return c;
                c = a.Edge.Confidence.CompareTo(b.Edge.Confidence);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Edge.Span?.FilePath, b.Edge.Span?.FilePath);
                if (c != 0) return c;
                c = (a.Edge.Span?.StartLine ?? 0).CompareTo(b.Edge.Span?.StartLine ?? 0);
                return c != 0 ? c : (a.Edge.Span?.StartColumn ?? 0).CompareTo(b.Edge.Span?.StartColumn ?? 0);
            });
        }
        while (queue.Count > 0 && !traversalTruncated)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = queue.Dequeue();
            if (!flowNeighbors.TryGetValue(current, out var neighbors)) continue;
            foreach (var neighbor in neighbors)
            {
                if (visited.Contains(neighbor.Target)) continue;
                if (visited.Count >= FlowQueries.MaxVisited)
                {
                    traversalTruncated = true;
                    break;
                }
                visited.Add(neighbor.Target);
                queue.Enqueue(neighbor.Target);
            }
        }
        if (traversalTruncated)
            diagnostics.Add(new InsightDiagnostic(InsightTexts.CodeReachabilityTruncated, InsightTexts.ReachabilityTruncated, null));

        var incompleteFacts = graph.Diagnostics.Any(d => IsIncompleteDiagnostic(d.Code));
        var candidateConfidence = traversalTruncated || incompleteFacts || unresolvedLinks.Length > 0
            ? Confidence.Unresolved
            : Confidence.Heuristic;
        var candidates = new List<InsightUnreferencedCandidate>();
        foreach (var node in graph.Nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node.Kind is not (NodeKinds.Callable or NodeKinds.Type or NodeKinds.Field or NodeKinds.Property)) continue;
            if (IsTestOrGenerated(node)) continue;
            if (entryPointIds.Contains(node.Id) || visited.Contains(node.Id)) continue;
            if (!nodeModules.TryGetValue(node.Id, out var moduleId)) continue;
            if (!moduleAccs.TryGetValue(moduleId, out var moduleAcc) || moduleAcc.Layer == InsightTexts.LayerTest) continue;
            if (IsExported(node) || incomingReferences.Contains(node.Id)) continue;
            candidates.Add(new InsightUnreferencedCandidate(
                node.Id,
                moduleId,
                node.Kind,
                node.Name,
                node.Span,
                candidateConfidence,
                candidateConfidence == Confidence.Unresolved ? InsightTexts.UnreferencedUnresolvedReason : InsightTexts.UnreferencedReason));
        }
        candidates.Sort((a, b) => string.CompareOrdinal(a.NodeId, b.NodeId));

        var hotspots = Array.Empty<InsightHotspot>();
        var ownership = Array.Empty<InsightOwnership>();
        if (historySnapshot is not null && modulesByPath is not null)
        {
            var fanIn = new Dictionary<string, int>(StringComparer.Ordinal);
            var fanOut = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var edge in graph.Edges)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (edge.Kind is EdgeKinds.Contains or EdgeKinds.Declares) continue;
                if (!nodePaths.TryGetValue(edge.From, out var fromPath) || fromPath is null) continue;
                if (!nodePaths.TryGetValue(edge.To, out var toPath) || toPath is null) continue;
                if (fromPath == toPath) continue;
                fanOut[fromPath] = fanOut.GetValueOrDefault(fromPath) + 1;
                fanIn[toPath] = fanIn.GetValueOrDefault(toPath) + 1;
            }

            var hotList = new List<InsightHotspot>();
            foreach (var file in historySnapshot.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!modulesByPath.TryGetValue(file.Path, out var moduleIds) || moduleIds.Count == 0) continue;
                var incoming = fanIn.GetValueOrDefault(file.Path);
                var outgoing = fanOut.GetValueOrDefault(file.Path);
                var score = (long)file.Commits * (1L + incoming + outgoing);
                hotList.Add(new InsightHotspot(file.Path, moduleIds[0], file.Commits, file.AddedLines,
                    file.DeletedLines, incoming, outgoing, score, 0));
            }
            var orderedHotspots = hotList
                .OrderByDescending(h => h.Score)
                .ThenByDescending(h => h.Commits)
                .ThenBy(h => h.Path, StringComparer.Ordinal)
                .ToList();
            const int maxHotspots = 100;
            if (orderedHotspots.Count > maxHotspots)
                diagnostics.Add(new InsightDiagnostic(InsightTexts.CodeHotspotsTruncated, InsightTexts.HotspotsTruncated, null));
            hotspots = orderedHotspots.Take(maxHotspots)
                .Select((h, index) => h with { Rank = index + 1 })
                .ToArray();

            var ownershipList = new List<InsightOwnership>();
            foreach (var module in historyModules)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var top = module.Authors
                    .OrderByDescending(a => a.Commits)
                    .ThenBy(a => a.Author, StringComparer.Ordinal)
                    .FirstOrDefault();
                long attributed = 0;
                foreach (var author in module.Authors) attributed += author.Commits;
                var topCommits = top?.Commits ?? 0;
                var share = attributed > 0
                    ? (int)(((long)topCommits * 10000 + attributed / 2) / attributed)
                    : 0;
                ownershipList.Add(new InsightOwnership(
                    module.Module,
                    module.Commits,
                    module.Authors.Count,
                    top?.Author,
                    topCommits,
                    share,
                    attributed >= 2 && share >= 6000));
            }
            ownership = ownershipList.OrderBy(o => o.ModuleId, StringComparer.Ordinal).ToArray();
        }

        return new InsightDebt(
            !traversalTruncated,
            incompleteFacts,
            entryPointIds.Count,
            visited.Count,
            candidates.ToArray(),
            unresolvedLinks,
            hotspots,
            ownership);
    }

    private static InsightRisk BuildRisk(
        Graph graph,
        IReadOnlyDictionary<string, Node> nodes,
        IReadOnlyDictionary<string, string> nodeModules,
        IReadOnlyDictionary<string, ModuleAccumulator> moduleAccs,
        CancellationToken cancellationToken)
    {
        var incompleteFacts = graph.Diagnostics.Any(d => IsIncompleteDiagnostic(d.Code));
        var edges = graph.Edges.ToList();
        edges.Sort(CompareEdges);

        var incomingExposes = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        var chainEdges = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        var incomingFanIn = new Dictionary<string, List<Edge>>(StringComparer.Ordinal);
        foreach (var edge in edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!nodes.ContainsKey(edge.From) || !nodes.ContainsKey(edge.To)) continue;
            if (edge.Kind == EdgeKinds.Exposes)
                AddEdge(incomingExposes, edge.To, edge);
            if (edge.Kind is EdgeKinds.Calls or EdgeKinds.References or EdgeKinds.DependsOn or EdgeKinds.Consumes)
                AddEdge(chainEdges, edge.From, edge);
            if ((edge.Kind is EdgeKinds.Calls or EdgeKinds.References or EdgeKinds.DependsOn
                or EdgeKinds.Inherits or EdgeKinds.Implements) && edge.From != edge.To)
                AddEdge(incomingFanIn, edge.To, edge);
        }

        var endpoints = new List<InsightRiskEndpoint>();
        foreach (var node in graph.Nodes.Where(n => n.Kind == NodeKinds.Endpoint).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            nodeModules.TryGetValue(node.Id, out var moduleId);
            incomingExposes.TryGetValue(node.Id, out var handlers);
            var handler = handlers?.FirstOrDefault();
            var testOrGenerated = IsTestOrGenerated(node)
                || (moduleId is not null && moduleAccs.TryGetValue(moduleId, out var moduleAcc) && moduleAcc.Layer == InsightTexts.LayerTest);
            endpoints.Add(new InsightRiskEndpoint(
                node.Id,
                node.Name,
                moduleId,
                handler?.From,
                handler is not null,
                testOrGenerated,
                handler?.Span));
        }

        var chains = new List<InsightRiskEndpointChain>();
        var seenChains = new HashSet<(string Endpoint, string Target)>();
        const int maxChainDepth = 8;
        const int maxVisitedPerEndpoint = 1000;
        const int maxChains = 500;
        foreach (var endpoint in endpoints)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (endpoint.TestOrGenerated || endpoint.HandlerNodeId is null || chains.Count >= maxChains) continue;
            var exposure = edges.First(e => e.Kind == EdgeKinds.Exposes && e.To == endpoint.NodeId && e.From == endpoint.HandlerNodeId);
            var queue = new Queue<(string NodeId, List<InsightRiskStep> Steps, Confidence Confidence)>();
            var visited = new HashSet<string>(StringComparer.Ordinal) { endpoint.HandlerNodeId };
            queue.Enqueue((endpoint.HandlerNodeId, [], exposure.Confidence));
            var visitedCount = 1;
            while (queue.Count > 0 && chains.Count < maxChains)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var current = queue.Dequeue();
                if (current.Steps.Count >= maxChainDepth) continue;
                if (!chainEdges.TryGetValue(current.NodeId, out var outgoing)) continue;
                foreach (var edge in outgoing)
                {
                    if (visitedCount >= maxVisitedPerEndpoint)
                    {
                        incompleteFacts = true;
                        break;
                    }
                    var step = new InsightRiskStep(edge.From, edge.Kind, edge.To, edge.Confidence, edge.Span);
                    var conf = MinConfidence(current.Confidence, edge.Confidence);
                    var nextSteps = current.Steps.Append(step).ToList();
                    if (nodes.TryGetValue(edge.To, out var target) && target.Kind == NodeKinds.External)
                    {
                        if (!seenChains.Add((endpoint.NodeId, target.Id))) continue;
                        if (chains.Count >= maxChains)
                        {
                            incompleteFacts = true;
                            break;
                        }
                        nodeModules.TryGetValue(endpoint.HandlerNodeId, out var chainModule);
                        var finalConfidence = incompleteFacts ? Confidence.Unresolved : conf;
                        chains.Add(new InsightRiskEndpointChain(
                            endpoint.NodeId,
                            endpoint.Name,
                            target.Id,
                            target.Name,
                            chainModule,
                            nextSteps,
                            finalConfidence,
                            edge.Span));
                    }
                    else if (visited.Add(edge.To))
                    {
                        visitedCount++;
                        queue.Enqueue((edge.To, nextSteps, conf));
                    }
                }
            }
        }
        chains.Sort((a, b) =>
        {
            var c = string.CompareOrdinal(a.EndpointId, b.EndpointId);
            return c != 0 ? c : string.CompareOrdinal(a.TargetNodeId, b.TargetNodeId);
        });

        var fanIn = new List<InsightRiskFanIn>();
        foreach (var node in graph.Nodes
                     .Where(n => n.Kind is NodeKinds.Callable or NodeKinds.Type)
                     .OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!nodeModules.TryGetValue(node.Id, out var moduleId)) continue;
            if (!incomingFanIn.TryGetValue(node.Id, out var incoming)) continue;
            var callers = new HashSet<string>(StringComparer.Ordinal);
            foreach (var edge in incoming) callers.Add(edge.From);
            if (callers.Count < 2) continue;
            var confidence = incompleteFacts ? Confidence.Unresolved : Confidence.Exact;
            foreach (var edge in incoming)
            {
                if (edge.Confidence == Confidence.Unresolved) { confidence = Confidence.Unresolved; break; }
                if (edge.Confidence == Confidence.Heuristic) confidence = Confidence.Heuristic;
            }
            var evidence = incoming.Take(3)
                .Select(e => new InsightEvidenceEdge(e.From, e.Kind, e.To, e.Confidence, e.Span))
                .ToArray();
            fanIn.Add(new InsightRiskFanIn(node.Id, node.Name, node.Kind, moduleId, callers.Count, evidence, confidence));
        }

        var blocking = new List<InsightRiskBlockingCall>();
        foreach (var edge in edges)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (edge.Kind != EdgeKinds.Calls) continue;
            if (!nodes.TryGetValue(edge.From, out var caller) || !nodes.TryGetValue(edge.To, out var target)) continue;
            if (target.Kind != NodeKinds.External || !IsBlockingTarget(target.Id)) continue;
            nodeModules.TryGetValue(caller.Id, out var moduleId);
            var confidence = incompleteFacts || edge.Confidence == Confidence.Unresolved
                ? Confidence.Unresolved
                : edge.Confidence;
            blocking.Add(new InsightRiskBlockingCall(
                caller.Id, caller.Name, moduleId, target.Id, target.Name, edge.Span, confidence));
        }
        blocking.Sort((a, b) =>
        {
            var c = string.CompareOrdinal(a.NodeId, b.NodeId);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.TargetNodeId, b.TargetNodeId);
            if (c != 0) return c;
            c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
            if (c != 0) return c;
            return (a.Span?.StartLine ?? 0).CompareTo(b.Span?.StartLine ?? 0);
        });
        const int maxBlockingCalls = 1000;
        if (blocking.Count > maxBlockingCalls) blocking.RemoveRange(maxBlockingCalls, blocking.Count - maxBlockingCalls);

        return new InsightRisk(endpoints, chains, fanIn, blocking);
    }

    private static bool IsBlockingTarget(string targetId)
    {
        var text = targetId.ToLowerInvariant();
        if (text.Contains("thread.sleep", StringComparison.Ordinal)
            || text.Contains("thread.join", StringComparison.Ordinal)
            || text.Contains("task.wait", StringComparison.Ordinal)
            || text.Contains("task.getawaiter", StringComparison.Ordinal)
            || text.Contains("getresult", StringComparison.Ordinal))
            return true;
        return text.Contains("system.threading.tasks.task", StringComparison.Ordinal)
            && text.Contains(".result", StringComparison.Ordinal);
    }

    private static Confidence MinConfidence(Confidence a, Confidence b)
    {
        static int Rank(Confidence value) => value switch
        {
            Confidence.Exact => 0,
            Confidence.Heuristic => 1,
            _ => 2,
        };
        return Rank(a) >= Rank(b) ? a : b;
    }

    private static void AddEdge(Dictionary<string, List<Edge>> map, string key, Edge edge)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(edge);
    }

    private static int CompareEdges(Edge a, Edge b)
    {
        var c = string.CompareOrdinal(a.To, b.To);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.From, b.From);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Kind, b.Kind);
        if (c != 0) return c;
        c = a.Confidence.CompareTo(b.Confidence);
        if (c != 0) return c;
        c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
        if (c != 0) return c;
        c = (a.Span?.StartLine ?? 0).CompareTo(b.Span?.StartLine ?? 0);
        if (c != 0) return c;
        return (a.Span?.StartColumn ?? 0).CompareTo(b.Span?.StartColumn ?? 0);
    }

    private static void AddFlowNeighbor(
        Dictionary<string, List<(string Target, Edge Edge, bool Reversed)>> neighbors,
        string from,
        string target,
        Edge edge,
        bool reversed)
    {
        if (!neighbors.TryGetValue(from, out var list))
            neighbors[from] = list = [];
        list.Add((target, edge, reversed));
    }

    private static bool IsTestOrGenerated(Node node) =>
        IsTrue(node, CoreFacets.Test) || IsTrue(node, CoreFacets.Generated);

    private static bool IsTrue(Node node, string key) =>
        node.Facets.TryGetValue(key, out var value) && value == "true";

    private static bool IsExported(Node node)
    {
        if (IsTrue(node, "ts.exported") || IsTrue(node, "vue.component") || IsTrue(node, "angular.component")
            || IsTrue(node, "dotnet.httpHandler"))
            return true;
        return node.Facets.TryGetValue("dotnet.accessibility", out var accessibility)
            && accessibility.ToLowerInvariant() is "public" or "protected" or "protectedorinternal";
    }

    private static bool IsIncompleteDiagnostic(string code)
    {
        foreach (var marker in IncompleteDiagnosticMarkers)
            if (code.Contains(marker, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    private static readonly string[] IncompleteDiagnosticMarkers =
    [
        "truncat", "too-large", "too-many", "budget", "dropped", "deadline", "timeout", "failed",
        "missing", "unresolved", "stack-depth", "ambiguous", "conflict", "no-endpoint", "dynamic",
    ];

    private static string? SourcePathOf(Node node)
    {
        if (node.Kind == NodeKinds.File)
        {
            if (node.Id.StartsWith("file::", StringComparison.Ordinal) && node.Id.Length > 6)
                return node.Id[6..];
            return node.Span?.FilePath;
        }
        return node.Span?.FilePath;
    }

    private static string? ProjectPathOf(Node node) =>
        node.Id.StartsWith("proj::", StringComparison.Ordinal) && node.Id.Length > 6
            ? node.Id[6..]
            : node.Span?.FilePath;

    private static bool IsTestProject(Node node) =>
        (node.Facets.TryGetValue("dotnet.projectKind", out var kind) && kind == "Test")
        || (node.Facets.TryGetValue("core.test", out var test) && test == "true");

    private sealed record ProjectModule(string ModuleId, string Name, string Layer, string Root, Node Node);

    private sealed class ModuleAccumulator(string id, string name, string layer, string basis)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public string Layer { get; } = layer;
        public string Basis { get; } = basis;
        public SortedSet<string> Roots { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Files { get; } = new(StringComparer.Ordinal);
        public int NodeCount { get; set; }
    }

    private sealed class HistoryModuleAccumulator(string module)
    {
        private readonly SortedDictionary<string, int> _authors = new(StringComparer.Ordinal);

        public string Module { get; } = module;
        public int Files { get; private set; }
        public int Commits { get; private set; }
        public int AddedLines { get; private set; }
        public int DeletedLines { get; private set; }
        public long? FirstChange { get; private set; }
        public long? LastChange { get; private set; }

        public void Add(HistoryFile file)
        {
            Files++;
            Commits += file.Commits;
            AddedLines += file.AddedLines;
            DeletedLines += file.DeletedLines;
            if (file.FirstChange is { } first)
                FirstChange = FirstChange is null ? first : Math.Min(FirstChange.Value, first);
            if (file.LastChange is { } last)
                LastChange = LastChange is null ? last : Math.Max(LastChange.Value, last);
            foreach (var author in file.Authors)
                _authors[author.Author] = _authors.GetValueOrDefault(author.Author) + author.Commits;
        }

        public InsightHistoryModule ToResult() => new(
            Module,
            Files,
            Commits,
            AddedLines,
            DeletedLines,
            FirstChange,
            LastChange,
            _authors.Select(a => new HistoryAuthor(a.Key, a.Value)).ToArray());
    }

    private sealed class UnresolvedLinkAccumulator
    {
        private const int MaxEvidence = 3;
        private readonly List<InsightEvidenceEdge> _evidence = [];

        public int EdgeCount { get; private set; }

        public void Add(Edge edge)
        {
            EdgeCount++;
            if (_evidence.Count < MaxEvidence)
                _evidence.Add(new InsightEvidenceEdge(edge.From, edge.Kind, edge.To, edge.Confidence, edge.Span));
        }

        public InsightUnresolvedLink ToResult(string module, string to, string kind)
        {
            _evidence.Sort((a, b) =>
            {
                var c = string.CompareOrdinal(a.From, b.From);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Kind, b.Kind);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.To, b.To);
                if (c != 0) return c;
                c = string.CompareOrdinal(a.Span?.FilePath, b.Span?.FilePath);
                if (c != 0) return c;
                c = (a.Span?.StartLine ?? 0).CompareTo(b.Span?.StartLine ?? 0);
                if (c != 0) return c;
                c = (a.Span?.StartColumn ?? 0).CompareTo(b.Span?.StartColumn ?? 0);
                if (c != 0) return c;
                c = (a.Span?.EndLine ?? 0).CompareTo(b.Span?.EndLine ?? 0);
                return c != 0 ? c : (a.Span?.EndColumn ?? 0).CompareTo(b.Span?.EndColumn ?? 0);
            });
            return new InsightUnresolvedLink(module, to, kind, EdgeCount, _evidence.ToArray());
        }
    }

    private sealed class DependencyAccumulator
    {
        public int EdgeCount { get; private set; }
        public SortedDictionary<string, int> Kinds { get; } = new(StringComparer.Ordinal);
        public SortedDictionary<string, int> Confidences { get; } = new(StringComparer.Ordinal);
        public List<InsightEvidenceEdge> Evidence { get; } = [];

        public void Add(Edge edge)
        {
            EdgeCount++;
            Kinds[edge.Kind] = Kinds.GetValueOrDefault(edge.Kind) + 1;
            var confidence = edge.Confidence.ToString();
            Confidences[confidence] = Confidences.GetValueOrDefault(confidence) + 1;
            if (Evidence.Count < MaxEvidencePerDependency)
                Evidence.Add(new InsightEvidenceEdge(edge.From, edge.Kind, edge.To, edge.Confidence, edge.Span));
        }
    }
}
