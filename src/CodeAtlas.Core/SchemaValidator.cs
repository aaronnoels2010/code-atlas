using System.Text;
using System.Text.RegularExpressions;

namespace CodeAtlas.Core;

public sealed record SchemaIssue(string Code, string Message, string Subject);

/// <summary>Checks the ucg/1 rules (UCG001 to UCG009). Linear in the size of the input.</summary>
public static partial class SchemaValidator
{
    [GeneratedRegex(@"^[a-z][a-z0-9]*\.[A-Za-z][A-Za-z0-9_.-]*$", RegexOptions.CultureInvariant)]
    private static partial Regex FacetKey();

    public static IReadOnlyList<SchemaIssue> Validate(Graph graph)
    {
        var issues = new List<SchemaIssue>();
        Check(graph.Nodes, graph.Edges, graph.Diagnostics, issues);
        var ids = new HashSet<string>(graph.Nodes.Select(n => n.Id), StringComparer.Ordinal);
        foreach (var e in graph.Edges)
        {
            if (!ids.Contains(e.From)) issues.Add(new("UCG002", CoreTexts.DanglingEdge("From", e.From), EdgeSubject(e)));
            if (!ids.Contains(e.To)) issues.Add(new("UCG002", CoreTexts.DanglingEdge("To", e.To), EdgeSubject(e)));
        }
        return Sort(issues);
    }

    public static IReadOnlyList<SchemaIssue> Validate(GraphFragment fragment)
    {
        var issues = new List<SchemaIssue>();
        Check(fragment.Nodes, fragment.Edges, fragment.Diagnostics, issues);
        return Sort(issues);
    }

    private static IReadOnlyList<SchemaIssue> Sort(List<SchemaIssue> issues) =>
        issues.OrderBy(i => i.Code, StringComparer.Ordinal).ThenBy(i => i.Subject, StringComparer.Ordinal)
            .ThenBy(i => i.Message, StringComparer.Ordinal).ToList();

    private static string EdgeSubject(Edge e) => $"{e.From} {e.Kind} {e.To}";

    private static void Check(IReadOnlyList<Node> nodes, IReadOnlyList<Edge> edges, IReadOnlyList<Diagnostic> diagnostics, List<SchemaIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var reported = new HashSet<string>(StringComparer.Ordinal);
        foreach (var n in nodes)
        {
            if (!seen.Add(n.Id) && reported.Add(n.Id)) issues.Add(new("UCG001", CoreTexts.DuplicateId(n.Id), n.Id));
            NodeCore(n, issues);
            NodeSpan(n, issues);
            NodeFacets(n, issues);
        }
        foreach (var e in edges)
        {
            EdgeCore(e, issues);
            EdgeSpan(e, issues);
            EdgeFacets(e, issues);
        }
        foreach (var d in diagnostics)
        {
            DiagnosticCore(d, issues);
            DiagnosticSpan(d, issues);
        }
    }

    // Per-element rules, shared with GraphRepair. "Core" rules make an element unusable; span and facet rules can be repaired in place.

    internal static string NodeSubject(Node n) => n.Id;
    internal static string DiagnosticSubject(Diagnostic d) => d.Code;
    internal static string SubjectOf(Edge e) => EdgeSubject(e);

    internal static void NodeCore(Node n, List<SchemaIssue> issues)
    {
        var subject = n.Id;
        if (!NodeKinds.All.Contains(n.Kind) && !string.IsNullOrWhiteSpace(n.Kind)) issues.Add(new("UCG003", CoreTexts.UnknownNodeKind(n.Kind), subject));
        if (string.IsNullOrWhiteSpace(n.Kind)) Empty(issues, "Node kind", subject);
        if (string.IsNullOrWhiteSpace(n.Id)) Empty(issues, "Node Id", subject);
        if (string.IsNullOrWhiteSpace(n.Name)) Empty(issues, "Node Name", subject);
        if (string.IsNullOrWhiteSpace(n.Extractor)) Empty(issues, "Node Extractor", subject);
        IdPath(n.Id, issues, subject);
    }

    internal static void NodeSpan(Node n, List<SchemaIssue> issues) => SpanCheck(n.Span, issues, n.Id);
    internal static void NodeFacets(Node n, List<SchemaIssue> issues) => FacetCheck(n.Facets, issues, n.Id);

    internal static void EdgeCore(Edge e, List<SchemaIssue> issues)
    {
        var subject = EdgeSubject(e);
        if (string.IsNullOrWhiteSpace(e.Kind)) Empty(issues, "Edge kind", subject);
        else if (!EdgeKinds.All.Contains(e.Kind)) issues.Add(new("UCG004", CoreTexts.UnknownEdgeKind(e.Kind), subject));
        if (string.IsNullOrWhiteSpace(e.Extractor)) Empty(issues, "Edge Extractor", subject);
        if (!Enum.IsDefined(e.Confidence)) issues.Add(new("UCG009", CoreTexts.BadConfidence((int)e.Confidence), subject));
    }

    internal static void EdgeSpan(Edge e, List<SchemaIssue> issues) => SpanCheck(e.Span, issues, EdgeSubject(e));
    internal static void EdgeFacets(Edge e, List<SchemaIssue> issues) => FacetCheck(e.Facets, issues, EdgeSubject(e));

    internal static void DiagnosticCore(Diagnostic d, List<SchemaIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(d.Code)) Empty(issues, "Diagnostic Code", d.Code);
        if (string.IsNullOrWhiteSpace(d.Message)) Empty(issues, "Diagnostic Message", d.Code);
        if (string.IsNullOrWhiteSpace(d.Extractor)) Empty(issues, "Diagnostic Extractor", d.Code);
    }

    internal static void DiagnosticSpan(Diagnostic d, List<SchemaIssue> issues) => SpanCheck(d.Span, issues, d.Code);

    private static void Empty(List<SchemaIssue> issues, string field, string subject) =>
        issues.Add(new("UCG008", CoreTexts.EmptyField(field), subject));

    private static void IdPath(string id, List<SchemaIssue> issues, string subject)
    {
        foreach (var prefix in new[] { "file::", "proj::" })
            if (id.StartsWith(prefix, StringComparison.Ordinal))
                PathCheck(id[prefix.Length..], issues, subject);
    }

    private static void PathCheck(string path, List<SchemaIssue> issues, string subject)
    {
        if (!IsValidRepoPath(path)) issues.Add(new("UCG005", CoreTexts.BadPath(path), subject));
    }

    /// <summary>The one rule for a repo-relative graph path (UCG005). The Scanner uses it to skip files that could not be represented.</summary>
    public static bool IsValidRepoPath(string path)
    {
        if (path.Length == 0 || path[0] == '/' || path.Contains('\\')) return false;
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') return false;
        foreach (var seg in path.Split('/')) if (seg is "." or "..") return false;
        return path.IsNormalized(NormalizationForm.FormC);
    }

    private static void SpanCheck(SourceSpan? s, List<SchemaIssue> issues, string subject)
    {
        if (s is null) return;
        PathCheck(s.FilePath, issues, subject);
        var bad = s.StartLine < 1 || s.StartColumn < 1 || s.EndLine < 1 || s.EndColumn < 1
            || s.EndLine < s.StartLine || (s.EndLine == s.StartLine && s.EndColumn < s.StartColumn);
        if (bad) issues.Add(new("UCG006", CoreTexts.BadSpan(s), subject));
    }

    internal static void FacetCheck(IReadOnlyDictionary<string, string> facets, List<SchemaIssue> issues, string subject)
    {
        foreach (var key in facets.Keys)
            if (!FacetKey().IsMatch(key)) issues.Add(new("UCG007", CoreTexts.BadFacetKey(key), subject));
    }
}
