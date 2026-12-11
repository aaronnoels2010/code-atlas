namespace CodeAtlas.Core;

/// <param name="Kind">"dangling-edge", "element-dropped" or "element-repaired".</param>
/// <param name="Code">The UCG code of the broken rule.</param>
public sealed record RepairNote(string Kind, string Code, string Subject, string Message);

/// <summary>Repairs a graph element by element so that <see cref="SchemaValidator.Validate(Graph)"/> is empty. Linear in the input size.</summary>
public static class GraphRepair
{
    private const string Dropped = "element-dropped", Repaired = "element-repaired", Dangling = "dangling-edge";

    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    public static (Graph Graph, IReadOnlyList<RepairNote> Notes) Repair(Graph graph)
    {
        var notes = new List<RepairNote>();
        var issues = new List<SchemaIssue>();

        var nodes = new List<Node>(graph.Nodes.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var changed = false;
        foreach (var n in graph.Nodes)
        {
            issues.Clear();
            SchemaValidator.NodeCore(n, issues);
            if (issues.Count == 0 && ids.Contains(n.Id)) issues.Add(new("UCG001", CoreTexts.DuplicateNodeDropped(n.Id), n.Id));
            if (issues.Count > 0) { Note(notes, issues, Dropped, n.Id); changed = true; continue; }
            ids.Add(n.Id);
            var fixedNode = n;
            issues.Clear();
            SchemaValidator.NodeSpan(n, issues);
            if (issues.Count > 0) { Note(notes, issues, Repaired, n.Id); fixedNode = fixedNode with { Span = null }; }
            var facets = FixFacets(n.Facets, n.Id, notes, issues);
            if (facets is not null) fixedNode = fixedNode with { Facets = facets };
            if (!ReferenceEquals(fixedNode, n)) changed = true;
            nodes.Add(fixedNode);
        }

        var edges = new List<Edge>(graph.Edges.Count);
        foreach (var e in graph.Edges)
        {
            var subject = SchemaValidator.SubjectOf(e);
            issues.Clear();
            SchemaValidator.EdgeCore(e, issues);
            if (!ids.Contains(e.From)) issues.Add(new("UCG002", CoreTexts.DanglingEdge("From", e.From), subject));
            if (!ids.Contains(e.To)) issues.Add(new("UCG002", CoreTexts.DanglingEdge("To", e.To), subject));
            if (issues.Count > 0) { NoteEdgeDrop(notes, issues); changed = true; continue; }
            var fixedEdge = e;
            issues.Clear();
            SchemaValidator.EdgeSpan(e, issues);
            if (issues.Count > 0) { Note(notes, issues, Repaired, subject); fixedEdge = fixedEdge with { Span = null }; }
            var facets = FixFacets(e.Facets, subject, notes, issues);
            if (facets is not null) fixedEdge = fixedEdge with { Facets = facets };
            if (!ReferenceEquals(fixedEdge, e)) changed = true;
            edges.Add(fixedEdge);
        }

        var diagnostics = new List<Diagnostic>(graph.Diagnostics.Count);
        foreach (var d in graph.Diagnostics)
        {
            var subject = SchemaValidator.DiagnosticSubject(d);
            issues.Clear();
            SchemaValidator.DiagnosticCore(d, issues);
            if (issues.Count > 0) { Note(notes, issues, Dropped, subject); changed = true; continue; }
            issues.Clear();
            SchemaValidator.DiagnosticSpan(d, issues);
            if (issues.Count > 0) { Note(notes, issues, Repaired, subject); changed = true; diagnostics.Add(d with { Span = null }); }
            else diagnostics.Add(d);
        }

        if (!changed) return (graph, notes);
        notes.Sort(NoteOrder);
        return (new Graph(nodes, Distinct(edges), Distinct(diagnostics)), notes);
    }

    private static IReadOnlyDictionary<string, string>? FixFacets(IReadOnlyDictionary<string, string> facets, string subject, List<RepairNote> notes, List<SchemaIssue> issues)
    {
        if (facets.Count == 0) return null;
        issues.Clear();
        SchemaValidator.FacetCheck(facets, issues, subject);
        if (issues.Count == 0) return null;
        Note(notes, issues, Repaired, subject);
        var bad = new HashSet<string>(issues.Select(i => i.Message), StringComparer.Ordinal);
        var kept = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in facets) if (!bad.Contains(CoreTexts.BadFacetKey(k))) kept[k] = v;
        return kept.Count == 0 ? NoFacets : kept;
    }

    /// <summary>Repair can make two elements equal (for example after a span is nulled); the graph keeps no exact duplicates.</summary>
    private static List<T> Distinct<T>(List<T> items) where T : notnull
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var result = new List<T>(items.Count);
        foreach (var i in items)
        {
            var line = i switch { Edge e => Canonical.Line(e), Diagnostic d => Canonical.Line(d), _ => string.Empty };
            if (seen.Add(line)) result.Add(i);
        }
        return result;
    }

    // One note per element and rule (UCG code). Several issues of one code join their messages.
    private static void Note(List<RepairNote> notes, List<SchemaIssue> issues, string kind, string subject)
    {
        foreach (var g in issues.GroupBy(i => i.Code, StringComparer.Ordinal))
            notes.Add(new(kind, g.Key, subject, string.Join(' ', g.Select(i => i.Message))));
    }

    private static void NoteEdgeDrop(List<RepairNote> notes, List<SchemaIssue> issues)
    {
        foreach (var g in issues.GroupBy(i => i.Code, StringComparer.Ordinal))
            notes.Add(new(g.Key == "UCG002" ? Dangling : Dropped, g.Key, g.First().Subject, string.Join(' ', g.Select(i => i.Message))));
    }

    private static int NoteOrder(RepairNote a, RepairNote b)
    {
        var c = string.CompareOrdinal(a.Kind, b.Kind); if (c != 0) return c;
        c = string.CompareOrdinal(a.Code, b.Code); if (c != 0) return c;
        c = string.CompareOrdinal(a.Subject, b.Subject); if (c != 0) return c;
        return string.CompareOrdinal(a.Message, b.Message);
    }
}
