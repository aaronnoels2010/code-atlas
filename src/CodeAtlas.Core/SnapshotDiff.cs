namespace CodeAtlas.Core;

public sealed record NodeChange(string Id, IReadOnlyList<string> Fields);

public sealed record EdgeKey(string From, string Kind, string To);

public sealed record DiffResult(
    IReadOnlyList<string> AddedNodes, IReadOnlyList<string> RemovedNodes,
    IReadOnlyList<NodeChange> ChangedNodes, IReadOnlyList<string> MovedNodes,
    IReadOnlyList<EdgeKey> AddedEdges, IReadOnlyList<EdgeKey> RemovedEdges, IReadOnlyList<EdgeKey> MovedEdges,
    IReadOnlyList<string> AddedDiagnostics, IReadOnlyList<string> RemovedDiagnostics)
{
    public bool IsEmpty(bool ignoreMoves) =>
        AddedNodes.Count == 0 && RemovedNodes.Count == 0 && ChangedNodes.Count == 0
        && AddedEdges.Count == 0 && RemovedEdges.Count == 0
        && AddedDiagnostics.Count == 0 && RemovedDiagnostics.Count == 0
        && (ignoreMoves || (MovedNodes.Count == 0 && MovedEdges.Count == 0));
}

public static class SnapshotDiff
{
    private static readonly SourceSpan NoSpan = new("", 0, 0, 0, 0);

    public static DiffResult Compare(Graph before, Graph after)
    {
        var (added, removed, changed, moved) = CompareNodes(before, after);
        var (addedEdges, removedEdges, movedEdges) = CompareEdges(before, after);
        var (addedDiag, removedDiag) = CompareDiagnostics(before, after);
        return new DiffResult(Sorted(added), Sorted(removed), changed.OrderBy(c => c.Id, StringComparer.Ordinal).ToList(), Sorted(moved),
            SortedKeys(addedEdges), SortedKeys(removedEdges), SortedKeys(movedEdges), Sorted(addedDiag), Sorted(removedDiag));
    }

    private static List<string> Sorted(List<string> l) { l.Sort(StringComparer.Ordinal); return l; }

    private static List<EdgeKey> SortedKeys(List<EdgeKey> l) =>
        l.OrderBy(k => k.From, StringComparer.Ordinal).ThenBy(k => k.Kind, StringComparer.Ordinal).ThenBy(k => k.To, StringComparer.Ordinal).ToList();

    private static (List<string>, List<string>, List<NodeChange>, List<string>) CompareNodes(Graph before, Graph after)
    {
        List<string> added = [], removed = [], moved = [];
        List<NodeChange> changed = [];
        var old = new Dictionary<string, Node>(StringComparer.Ordinal);
        foreach (var n in before.Nodes) old[n.Id] = n;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in after.Nodes)
        {
            if (!seen.Add(n.Id)) continue;
            if (!old.TryGetValue(n.Id, out var o)) { added.Add(n.Id); continue; }
            List<string> fields = [];
            if (o.Kind != n.Kind) fields.Add("kind");
            if (o.Name != n.Name) fields.Add("name");
            if (o.Extractor != n.Extractor) fields.Add("extractor");
            if (o.ExtractorVersion != n.ExtractorVersion) fields.Add("extractorVersion");
            if (!FacetsEqual(o.Facets, n.Facets)) fields.Add("facets");
            if (fields.Count > 0) changed.Add(new NodeChange(n.Id, fields));
            else if (Canonical.CompareSpan(o.Span, n.Span) != 0) moved.Add(n.Id);
        }
        removed.AddRange(old.Keys.Where(k => !seen.Contains(k)));
        return (added, removed, changed, moved);
    }

    private static bool FacetsEqual(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b)
    {
        if (a.Count != b.Count) return false;
        foreach (var kv in a)
            if (!b.TryGetValue(kv.Key, out var v) || v != kv.Value) return false;
        return true;
    }

    private static Dictionary<string, (EdgeKey Key, List<SourceSpan> Spans)> GroupEdges(Graph g)
    {
        var d = new Dictionary<string, (EdgeKey, List<SourceSpan>)>(StringComparer.Ordinal);
        foreach (var e in g.Edges)
        {
            var content = Canonical.Line(e with { Span = null });
            if (!d.TryGetValue(content, out var entry)) d[content] = entry = (new EdgeKey(e.From, e.Kind, e.To), []);
            entry.Item2.Add(e.Span ?? NoSpan);
        }
        return d;
    }

    private static (List<EdgeKey>, List<EdgeKey>, List<EdgeKey>) CompareEdges(Graph before, Graph after)
    {
        List<EdgeKey> added = [], removed = [], moved = [];
        var b = GroupEdges(before);
        var a = GroupEdges(after);
        foreach (var (content, (key, aSpans)) in a)
        {
            if (!b.TryGetValue(content, out var bEntry)) { for (var i = 0; i < aSpans.Count; i++) added.Add(key); continue; }
            var bSpans = bEntry.Spans;
            var matched = Math.Min(aSpans.Count, bSpans.Count);
            for (var i = matched; i < aSpans.Count; i++) added.Add(key);
            for (var i = matched; i < bSpans.Count; i++) removed.Add(key);
            var counts = new Dictionary<SourceSpan, int>();
            foreach (var s in bSpans) counts[s] = counts.GetValueOrDefault(s) + 1;
            var common = 0;
            foreach (var s in aSpans)
                if (counts.TryGetValue(s, out var c) && c > 0) { counts[s] = c - 1; common++; }
            for (var i = common; i < matched; i++) moved.Add(key);
        }
        foreach (var (content, (key, bSpans)) in b)
            if (!a.ContainsKey(content)) for (var i = 0; i < bSpans.Count; i++) removed.Add(key);
        return (added, removed, moved);
    }

    private static (List<string>, List<string>) CompareDiagnostics(Graph before, Graph after)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in before.Diagnostics) { var k = Key(d); counts[k] = counts.GetValueOrDefault(k) + 1; }
        List<string> added = [], removed = [];
        foreach (var d in after.Diagnostics)
        {
            var k = Key(d);
            if (counts.TryGetValue(k, out var c) && c > 0) counts[k] = c - 1; else added.Add(k);
        }
        foreach (var (k, c) in counts) for (var i = 0; i < c; i++) removed.Add(k);
        return (added, removed);
    }

    private static string Key(Diagnostic d) => $"{d.Code}|{d.Message}|{d.Extractor}";
}
