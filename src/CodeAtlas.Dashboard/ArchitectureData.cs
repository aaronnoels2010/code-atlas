using System.Globalization;
using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard;

/// <summary>Server-built architecture payload. Page JavaScript renders these fields; it does not derive architecture.</summary>
internal static class ArchitectureData
{
    private const string Schema = "architecture-view/1";
    private const int MaxNodeFindingLinks = 500;
    private const double DiagramNodeWidth = 180;
    private const double DiagramNodeHeight = 48;
    private const double DiagramGapX = 40;
    private const double DiagramGapY = 28;
    private const double DiagramPadding = 20;
    private const double TreemapWidth = 960;
    private const double TreemapHeight = 520;

    private sealed record ModuleRef(string RuleId, string RuleVersion, string Severity, string Fingerprint);

    private sealed record NodeLink(string Node, string RuleId, string RuleVersion, string Severity, string Fingerprint);

    private sealed record FindingView(Finding Finding, IReadOnlyList<string> Modules);

    private sealed record Rect(double X, double Y, double Width, double Height);

    public static void Write(Utf8JsonWriter w, InsightSnapshot insight, AuditResult audit, ChangeImpactReport? impact = null, HealthSummary? health = null)
    {
        var healthSummary = health ?? HealthEvaluator.Evaluate(audit);
        var assignment = insight.Assignments.ToDictionary(a => a.NodeId, a => a.ModuleId, StringComparer.Ordinal);
        var shownFindings = audit.Findings.Take(DashboardData.MaxArchitectureFindings).ToList();
        var findingViews = shownFindings
            .Select(f => new FindingView(f, FindingModules(f, assignment)))
            .ToList();
        var allNodeLinks = BuildNodeLinks(findingViews);
        var shownNodeLinks = allNodeLinks.Take(MaxNodeFindingLinks).ToList();

        var shownModules = insight.Modules.Take(DashboardData.MaxArchitectureModules).ToList();
        var shownModuleIds = new HashSet<string>(shownModules.Select(m => m.Id), StringComparer.Ordinal);
        var moduleRefs = BuildModuleRefs(shownModules, findingViews);
        var shownDeps = insight.Dependencies
            .Where(d => shownModuleIds.Contains(d.From) && shownModuleIds.Contains(d.To))
            .Take(DashboardData.MaxArchitectureDependencies)
            .ToList();
        var shownCycles = insight.Cycles.Take(DashboardData.MaxArchitectureCycles).ToList();
        var shownDiagnostics = insight.Diagnostics.Take(DashboardData.MaxArchitectureDiagnostics).ToList();
        var diagram = LayoutDiagram(shownModules, shownDeps);
        var treemap = LayoutTreemap(shownModules, moduleRefs);

        w.WriteStartObject();
        w.WriteString("schema", Schema);
        w.WriteString("insightId", insight.InsightId);
        w.WriteString("sourceSnapshotId", insight.SourceSnapshotId);
        w.WriteString("analysisConfigHash", insight.AnalysisConfigHash);
        w.WriteString("rulesConfigHash", audit.RulesConfigHash);
        w.WritePropertyName("rulePack");
        w.WriteStartObject();
        w.WriteString("id", audit.RulePackId);
        w.WriteString("version", audit.RulePackVersion);
        w.WriteEndObject();

        WriteSummary(w, insight, audit);
        w.WritePropertyName("health");
        w.WriteStartObject();
        HealthJson.WriteProperties(w, healthSummary);
        w.WriteEndObject();
        WriteCaps(w, insight, audit, shownModules.Count, shownDeps.Count, shownCycles.Count, shownDiagnostics.Count, shownFindings.Count, shownNodeLinks.Count, allNodeLinks.Count);
        WriteModules(w, shownModules, moduleRefs);
        WriteDependencies(w, shownDeps, findingViews);
        WriteCycles(w, shownCycles);
        WriteDiagnostics(w, shownDiagnostics);
        WriteFindings(w, findingViews);
        WriteNodeLinks(w, shownNodeLinks);
        WriteDiagram(w, diagram, shownModules, shownDeps);
        WriteMatrix(w, shownModules, shownDeps, findingViews);
        WriteTreemap(w, treemap, shownModules, moduleRefs);
        BlastRadiusData.Write(w, impact);
        w.WriteEndObject();
    }

    private static void WriteSummary(Utf8JsonWriter w, InsightSnapshot insight, AuditResult audit)
    {
        w.WritePropertyName("summary");
        w.WriteStartObject();
        w.WriteNumber("graphNodeCount", insight.Metrics.GraphNodeCount);
        w.WriteNumber("graphEdgeCount", insight.Metrics.GraphEdgeCount);
        w.WriteNumber("moduleCount", insight.Metrics.ModuleCount);
        w.WriteNumber("mappedNodeCount", insight.Metrics.MappedNodeCount);
        w.WriteNumber("unmappedNodeCount", insight.Metrics.UnmappedNodeCount);
        w.WriteNumber("dependencyCount", insight.Metrics.DependencyCount);
        w.WriteNumber("crossModuleEdgeCount", insight.Metrics.CrossModuleEdgeCount);
        w.WriteNumber("cycleCount", insight.Metrics.CycleCount);
        w.WriteNumber("reportedFindingCount", audit.Findings.Count);
        w.WriteNumber("suppressedFindingCount", audit.Summary.SuppressedCount);
        w.WriteNumber("errorCount", audit.Summary.ErrorCount);
        w.WriteNumber("warningCount", audit.Summary.WarningCount);
        w.WriteNumber("noteCount", audit.Summary.NoteCount);
        var security = audit.Findings.Count(f => f.Category == RulesTexts.CategorySecurity);
        var performance = audit.Findings.Count(f => f.Category == RulesTexts.CategoryPerformance);
        w.WriteNumber("securityFindingCount", security);
        w.WriteNumber("performanceFindingCount", performance);
        w.WriteNumber("riskFindingCount", security + performance);
        w.WriteEndObject();
    }

    private static void WriteCaps(Utf8JsonWriter w, InsightSnapshot insight, AuditResult audit, int moduleShown, int depShown,
        int cycleShown, int diagShown, int findingShown, int nodeLinkShown, int nodeLinkTotal)
    {
        w.WritePropertyName("caps");
        w.WriteStartObject();
        WriteCap(w, "modules", DashboardData.MaxArchitectureModules, insight.Modules.Count, moduleShown);
        WriteCap(w, "dependencies", DashboardData.MaxArchitectureDependencies, insight.Dependencies.Count, depShown);
        WriteCap(w, "cycles", DashboardData.MaxArchitectureCycles, insight.Cycles.Count, cycleShown);
        WriteCap(w, "diagnostics", DashboardData.MaxArchitectureDiagnostics, insight.Diagnostics.Count, diagShown);
        WriteCap(w, "findings", DashboardData.MaxArchitectureFindings, audit.Findings.Count, findingShown);
        WriteCap(w, "nodeFindingLinks", MaxNodeFindingLinks, nodeLinkTotal, nodeLinkShown);
        w.WriteEndObject();
    }

    private static void WriteCap(Utf8JsonWriter w, string name, int limit, int total, int shown)
    {
        w.WritePropertyName(name);
        w.WriteStartObject();
        w.WriteNumber("limit", limit);
        w.WriteNumber("total", total);
        w.WriteNumber("shown", shown);
        w.WriteBoolean("truncated", shown < total);
        w.WriteEndObject();
    }

    private static void WriteModules(Utf8JsonWriter w, IReadOnlyList<InsightModule> modules, IReadOnlyDictionary<string, IReadOnlyList<ModuleRef>> refs)
    {
        w.WritePropertyName("modules");
        w.WriteStartArray();
        foreach (var m in modules)
        {
            w.WriteStartObject();
            w.WriteString("id", m.Id);
            w.WriteString("name", m.Name);
            w.WriteString("layer", m.Layer);
            w.WriteString("basis", m.Basis);
            w.WritePropertyName("roots");
            w.WriteStartArray();
            foreach (var root in m.Roots) w.WriteStringValue(root);
            w.WriteEndArray();
            w.WriteNumber("nodeCount", m.NodeCount);
            w.WriteNumber("fileCount", m.FileCount);
            WriteRefs(w, "findingRefs", refs.GetValueOrDefault(m.Id) ?? []);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteDependencies(Utf8JsonWriter w, IReadOnlyList<InsightDependency> deps, IReadOnlyList<FindingView> findings)
    {
        w.WritePropertyName("dependencies");
        w.WriteStartArray();
        foreach (var d in deps)
        {
            w.WriteStartObject();
            w.WriteString("from", d.From);
            w.WriteString("to", d.To);
            w.WriteNumber("edgeCount", d.EdgeCount);
            WriteCounts(w, "edgeKinds", d.EdgeKinds);
            WriteCounts(w, "confidenceCounts", d.ConfidenceCounts);
            w.WritePropertyName("evidence");
            w.WriteStartArray();
            foreach (var e in d.Evidence) WriteEvidence(w, e);
            w.WriteEndArray();
            var refs = findings
                .Where(f => f.Modules.Contains(d.From, StringComparer.Ordinal) && f.Modules.Contains(d.To, StringComparer.Ordinal))
                .Select(f => ToRef(f.Finding))
                .ToList();
            WriteRefs(w, "findingRefs", refs);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteCycles(Utf8JsonWriter w, IReadOnlyList<InsightCycle> cycles)
    {
        w.WritePropertyName("cycles");
        w.WriteStartArray();
        foreach (var c in cycles)
        {
            w.WriteStartObject();
            w.WritePropertyName("modules");
            w.WriteStartArray();
            foreach (var m in c.Modules) w.WriteStringValue(m);
            w.WriteEndArray();
            w.WriteNumber("dependencyCount", c.DependencyCount);
            w.WritePropertyName("edgeKinds");
            w.WriteStartArray();
            foreach (var k in c.EdgeKinds) w.WriteStringValue(k);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteDiagnostics(Utf8JsonWriter w, IReadOnlyList<InsightDiagnostic> diagnostics)
    {
        w.WritePropertyName("diagnostics");
        w.WriteStartArray();
        foreach (var d in diagnostics)
        {
            w.WriteStartObject();
            w.WriteString("code", d.Code);
            w.WriteString("message", d.Message);
            if (d.Subject is null) w.WriteNull("subject"); else w.WriteString("subject", d.Subject);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteFindings(Utf8JsonWriter w, IReadOnlyList<FindingView> findings)
    {
        w.WritePropertyName("findings");
        w.WriteStartArray();
        foreach (var view in findings)
        {
            var f = view.Finding;
            w.WriteStartObject();
            w.WriteString("ruleId", f.RuleId);
            w.WriteString("ruleVersion", f.RuleVersion);
            w.WriteString("category", f.Category);
            w.WriteString("severity", SeverityText(f.Severity));
            w.WriteString("confidence", ConfidenceText(f.Confidence));
            w.WriteString("fingerprint", f.Fingerprint);
            w.WriteString("message", f.Message);
            w.WriteString("remediation", f.Remediation);
            w.WritePropertyName("evidence");
            w.WriteStartArray();
            foreach (var e in f.Evidence)
            {
                w.WriteStartObject();
                w.WriteString("kind", e.Kind);
                if (e.Module is not null) w.WriteString("module", e.Module);
                if (e.FromNode is not null) w.WriteString("from", e.FromNode);
                if (e.EdgeKind is not null) w.WriteString("edgeKind", e.EdgeKind);
                if (e.ToNode is not null) w.WriteString("to", e.ToNode);
                if (e.Confidence is { } c) w.WriteString("confidence", ConfidenceText(c));
                if (e.Span is { } span)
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
                if (e.Roots is not null)
                {
                    w.WritePropertyName("roots");
                    w.WriteStartArray();
                    foreach (var root in e.Roots) w.WriteStringValue(root);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteBoolean("evidenceTruncated", f.EvidenceTruncated);
            w.WritePropertyName("modules");
            w.WriteStartArray();
            foreach (var m in view.Modules) w.WriteStringValue(m);
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteNodeLinks(Utf8JsonWriter w, IReadOnlyList<NodeLink> links)
    {
        w.WritePropertyName("nodeFindingLinks");
        w.WriteStartArray();
        foreach (var l in links)
        {
            w.WriteStartObject();
            w.WriteString("node", l.Node);
            w.WriteString("ruleId", l.RuleId);
            w.WriteString("ruleVersion", l.RuleVersion);
            w.WriteString("severity", l.Severity);
            w.WriteString("fingerprint", l.Fingerprint);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteDiagram(Utf8JsonWriter w, DiagramLayout layout, IReadOnlyList<InsightModule> modules,
        IReadOnlyList<InsightDependency> deps)
    {
        w.WritePropertyName("diagram");
        w.WriteStartObject();
        w.WriteNumber("width", layout.Width);
        w.WriteNumber("height", layout.Height);
        w.WritePropertyName("nodes");
        w.WriteStartArray();
        for (var i = 0; i < modules.Count; i++)
        {
            var rect = layout.Nodes[modules[i].Id];
            w.WriteStartObject();
            w.WriteString("module", modules[i].Id);
            WriteRect(w, rect);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WritePropertyName("edges");
        w.WriteStartArray();
        foreach (var d in deps)
        {
            var a = layout.Nodes[d.From];
            var b = layout.Nodes[d.To];
            var edge = LayoutEdge(a, b);
            w.WriteStartObject();
            w.WriteString("from", d.From);
            w.WriteString("to", d.To);
            w.WriteNumber("edgeCount", d.EdgeCount);
            w.WriteString("path", edge.Path);
            w.WriteNumber("labelX", edge.LabelX);
            w.WriteNumber("labelY", edge.LabelY);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteMatrix(Utf8JsonWriter w, IReadOnlyList<InsightModule> modules, IReadOnlyList<InsightDependency> deps,
        IReadOnlyList<FindingView> findings)
    {
        var byFrom = deps.GroupBy(d => d.From, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.To, StringComparer.Ordinal).ToList(), StringComparer.Ordinal);
        w.WritePropertyName("matrix");
        w.WriteStartObject();
        w.WritePropertyName("columns");
        w.WriteStartArray();
        foreach (var m in modules) w.WriteStringValue(m.Id);
        w.WriteEndArray();
        w.WritePropertyName("rows");
        w.WriteStartArray();
        foreach (var row in modules)
        {
            w.WriteStartObject();
            w.WriteString("module", row.Id);
            w.WritePropertyName("cells");
            w.WriteStartArray();
            if (byFrom.TryGetValue(row.Id, out var cells))
            {
                foreach (var d in cells)
                {
                    w.WriteStartObject();
                    w.WriteString("column", d.To);
                    w.WriteNumber("edgeCount", d.EdgeCount);
                    WriteCounts(w, "confidenceCounts", d.ConfidenceCounts);
                    var refs = findings
                        .Where(f => f.Modules.Contains(d.From, StringComparer.Ordinal) && f.Modules.Contains(d.To, StringComparer.Ordinal))
                        .Select(f => ToRef(f.Finding))
                        .ToList();
                    WriteRefs(w, "findingRefs", refs);
                    w.WriteEndObject();
                }
            }
            w.WriteEndArray();
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static void WriteTreemap(Utf8JsonWriter w, TreemapLayout treemap, IReadOnlyList<InsightModule> modules,
        IReadOnlyDictionary<string, IReadOnlyList<ModuleRef>> refs)
    {
        w.WritePropertyName("treemap");
        w.WriteStartObject();
        w.WriteString("metric", "nodeCount");
        w.WriteNumber("width", TreemapWidth);
        w.WriteNumber("height", TreemapHeight);
        w.WritePropertyName("items");
        w.WriteStartArray();
        foreach (var m in modules)
        {
            var r = treemap.Rects[m.Id];
            w.WriteStartObject();
            w.WriteString("module", m.Id);
            w.WriteNumber("x", r.X);
            w.WriteNumber("y", r.Y);
            w.WriteNumber("width", r.Width);
            w.WriteNumber("height", r.Height);
            w.WriteNumber("value", m.NodeCount);
            w.WriteString("label", m.Name);
            w.WriteNumber("findingCount", refs.GetValueOrDefault(m.Id)?.Count ?? 0);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteEndObject();
    }

    private static IReadOnlyList<string> FindingModules(Finding finding, IReadOnlyDictionary<string, string> assignment)
    {
        var modules = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in finding.Evidence)
        {
            if (e.Module is not null) modules.Add(e.Module);
            if (e.FromNode is not null && assignment.TryGetValue(e.FromNode, out var from)) modules.Add(from);
            if (e.ToNode is not null && assignment.TryGetValue(e.ToNode, out var to)) modules.Add(to);
        }
        return modules.ToList();
    }

    private static List<NodeLink> BuildNodeLinks(IReadOnlyList<FindingView> findings)
    {
        var links = new HashSet<NodeLink>();
        foreach (var view in findings)
        {
            var f = view.Finding;
            var severity = SeverityText(f.Severity);
            foreach (var e in f.Evidence)
            {
                if (e.FromNode is not null)
                    links.Add(new NodeLink(e.FromNode, f.RuleId, f.RuleVersion, severity, f.Fingerprint));
                if (e.ToNode is not null)
                    links.Add(new NodeLink(e.ToNode, f.RuleId, f.RuleVersion, severity, f.Fingerprint));
            }
        }
        return links.OrderBy(l => l.Node, StringComparer.Ordinal)
            .ThenBy(l => l.RuleId, StringComparer.Ordinal)
            .ThenBy(l => l.Fingerprint, StringComparer.Ordinal)
            .ThenBy(l => l.RuleVersion, StringComparer.Ordinal)
            .ToList();
    }

    private static Dictionary<string, IReadOnlyList<ModuleRef>> BuildModuleRefs(IReadOnlyList<InsightModule> modules,
        IReadOnlyList<FindingView> findings)
    {
        var result = modules.ToDictionary(m => m.Id, _ => new List<ModuleRef>(), StringComparer.Ordinal);
        foreach (var view in findings)
        {
            var reference = ToRef(view.Finding);
            foreach (var module in view.Modules)
                if (result.TryGetValue(module, out var list)) list.Add(reference);
        }
        return result.ToDictionary(kv => kv.Key,
            kv => (IReadOnlyList<ModuleRef>)kv.Value.Distinct().OrderBy(r => r.RuleId, StringComparer.Ordinal)
                .ThenBy(r => r.Fingerprint, StringComparer.Ordinal)
                .ThenBy(r => r.RuleVersion, StringComparer.Ordinal)
                .ToList(), StringComparer.Ordinal);
    }

    private static ModuleRef ToRef(Finding f) =>
        new(f.RuleId, f.RuleVersion, SeverityText(f.Severity), f.Fingerprint);

    private static string Key(string ruleId, string fingerprint) => ruleId + "\u0000" + fingerprint;

    private static void WriteRefs(Utf8JsonWriter w, string name, IReadOnlyList<ModuleRef> refs)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var r in refs)
        {
            w.WriteStartObject();
            w.WriteString("ruleId", r.RuleId);
            w.WriteString("ruleVersion", r.RuleVersion);
            w.WriteString("severity", r.Severity);
            w.WriteString("fingerprint", r.Fingerprint);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteCounts(Utf8JsonWriter w, string name, IReadOnlyList<InsightCount> counts)
    {
        w.WritePropertyName(name);
        w.WriteStartArray();
        foreach (var c in counts)
        {
            w.WriteStartObject();
            w.WriteString("key", c.Key);
            w.WriteNumber("count", c.Count);
            w.WriteEndObject();
        }
        w.WriteEndArray();
    }

    private static void WriteEvidence(Utf8JsonWriter w, InsightEvidenceEdge e)
    {
        w.WriteStartObject();
        w.WriteString("from", e.From);
        w.WriteString("kind", e.Kind);
        w.WriteString("to", e.To);
        w.WriteString("confidence", ConfidenceText(e.Confidence));
        if (e.Span is { } span)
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
        else w.WriteNull("span");
        w.WriteEndObject();
    }

    private static void WriteRect(Utf8JsonWriter w, Rect r)
    {
        w.WriteNumber("x", r.X);
        w.WriteNumber("y", r.Y);
        w.WriteNumber("width", r.Width);
        w.WriteNumber("height", r.Height);
    }

    private static string SeverityText(FindingSeverity severity) => severity switch
    {
        FindingSeverity.Error => "error",
        FindingSeverity.Warning => "warning",
        _ => "note",
    };

    private static string ConfidenceText(Confidence confidence) => confidence switch
    {
        Confidence.Exact => "exact",
        Confidence.Heuristic => "heuristic",
        _ => "unresolved",
    };

    private sealed record DiagramLayout(double Width, double Height, Dictionary<string, Rect> Nodes);

    private static DiagramLayout LayoutDiagram(IReadOnlyList<InsightModule> modules, IReadOnlyList<InsightDependency> deps)
    {
        var count = modules.Count;
        var cols = count == 0 ? 1 : (int)Math.Ceiling(Math.Sqrt(count));
        var rows = count == 0 ? 1 : (int)Math.Ceiling(count / (double)cols);
        var width = DiagramPadding * 2 + cols * DiagramNodeWidth + Math.Max(0, cols - 1) * DiagramGapX;
        var height = DiagramPadding * 2 + rows * DiagramNodeHeight + Math.Max(0, rows - 1) * DiagramGapY;
        var nodes = new Dictionary<string, Rect>(StringComparer.Ordinal);
        for (var i = 0; i < modules.Count; i++)
        {
            var col = i % cols;
            var row = i / cols;
            nodes[modules[i].Id] = new Rect(
                DiagramPadding + col * (DiagramNodeWidth + DiagramGapX),
                DiagramPadding + row * (DiagramNodeHeight + DiagramGapY),
                DiagramNodeWidth,
                DiagramNodeHeight);
        }
        return new DiagramLayout(width, height, nodes);
    }

    private static (string Path, double LabelX, double LabelY) LayoutEdge(Rect source, Rect target)
    {
        var sx = source.X + source.Width / 2;
        var sy = source.Y + source.Height / 2;
        var tx = target.X + target.Width / 2;
        var ty = target.Y + target.Height / 2;
        var dx = tx - sx;
        var dy = ty - sy;
        double x1, y1, x2, y2, c1x, c1y, c2x, c2y;
        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            var dir = dx >= 0 ? 1 : -1;
            x1 = dir > 0 ? source.X + source.Width : source.X;
            y1 = sy;
            x2 = dir > 0 ? target.X : target.X + target.Width;
            y2 = ty;
            c1x = x1 + dir * 50; c1y = y1;
            c2x = x2 - dir * 50; c2y = y2;
        }
        else
        {
            var dir = dy >= 0 ? 1 : -1;
            x1 = sx;
            y1 = dir > 0 ? source.Y + source.Height : source.Y;
            x2 = tx;
            y2 = dir > 0 ? target.Y : target.Y + target.Height;
            c1x = x1; c1y = y1 + dir * 45;
            c2x = x2; c2y = y2 - dir * 45;
        }
        var path = $"M {Num(x1)} {Num(y1)} C {Num(c1x)} {Num(c1y)}, {Num(c2x)} {Num(c2y)}, {Num(x2)} {Num(y2)}";
        return (path, (x1 + x2) / 2, (y1 + y2) / 2);
    }

    private static string Num(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    private sealed record TreemapLayout(Dictionary<string, Rect> Rects);

    private static TreemapLayout LayoutTreemap(IReadOnlyList<InsightModule> modules,
        IReadOnlyDictionary<string, IReadOnlyList<ModuleRef>> refs)
    {
        var rects = new Dictionary<string, Rect>(StringComparer.Ordinal);
        if (modules.Count == 0) return new TreemapLayout(rects);
        var ordered = modules
            .OrderByDescending(m => Math.Max(1, m.NodeCount))
            .ThenBy(m => m.Id, StringComparer.Ordinal)
            .ToList();
        SliceTreemap(ordered, 0, 0, TreemapWidth, TreemapHeight, rects);
        return new TreemapLayout(rects);
    }

    private static void SliceTreemap(IReadOnlyList<InsightModule> items, double x, double y, double width, double height,
        Dictionary<string, Rect> rects)
    {
        if (items.Count == 1)
        {
            rects[items[0].Id] = new Rect(x, y, width, height);
            return;
        }
        var weights = items.Select(m => (double)Math.Max(1, m.NodeCount)).ToList();
        var total = weights.Sum();
        var half = total / 2;
        var split = 1;
        double running = weights[0];
        while (split < items.Count - 1 && running + weights[split] <= half)
        {
            running += weights[split];
            split++;
        }
        var left = items.Take(split).ToList();
        var right = items.Skip(split).ToList();
        var leftWeight = weights.Take(split).Sum();
        if (width >= height)
        {
            var leftWidth = width * (leftWeight / total);
            SliceTreemap(left, x, y, leftWidth, height, rects);
            SliceTreemap(right, x + leftWidth, y, width - leftWidth, height, rects);
        }
        else
        {
            var topHeight = height * (leftWeight / total);
            SliceTreemap(left, x, y, width, topHeight, rects);
            SliceTreemap(right, x, y + topHeight, width, height - topHeight, rects);
        }
    }
}
