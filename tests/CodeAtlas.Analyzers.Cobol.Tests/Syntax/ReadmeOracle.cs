using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>Reads the expected nodes and edges out of the markdown tables of a fixture README (the oracle). Nothing is generated from analyzer output.</summary>
internal sealed class ReadmeOracle
{
    public static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "CodeAtlas.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("repo root not found");
    }

    public List<string> Nodes { get; } = [];
    public List<string> Edges { get; } = [];

    private static readonly Regex Cell = new(@"`([^`]*)`");

    public static ReadmeOracle Read(string fixtureName)
    {
        var lines = File.ReadAllLines(Path.Combine(FindRepoRoot(), "fixtures", fixtureName, "README.md"));
        var o = new ReadmeOracle();
        var mode = "";       // nodes, edges
        var sub = "";
        var nodeSpans = new Dictionary<string, string>(StringComparer.Ordinal);
        var rawEdges = new List<(string Kind, string[] Cells)>();
        foreach (var line in lines)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                mode = line.Contains("Expected nodes", StringComparison.Ordinal) ? "nodes" : line.Contains("Expected edges", StringComparison.Ordinal) ? "edges" : "";
                sub = "";
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal)) { sub = line[4..]; continue; }
            if (mode == "" || !line.StartsWith("| ", StringComparison.Ordinal)) continue;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells[0] is "Id" or "From" or "Path" || cells[0].StartsWith("---", StringComparison.Ordinal)) continue;
            if (mode == "nodes")
            {
                var id = Strip(cells[0]);
                if (cells.Length == 2) { o.Nodes.Add($"{id}|{NodeKind(sub, true)}|{Strip(cells[1])}||"); continue; }
                var kind = NodeKind(sub, false);
                var span = SpanOf(cells[3]);
                nodeSpans[id] = span;
                o.Nodes.Add($"{id}|{kind}|{Strip(cells[1])}|{(kind == "file" ? "" : FacetsOf(cells[2]))}|{span}");
            }
            else
            {
                var kind = sub.Contains("contains", StringComparison.Ordinal) ? "contains" : sub.Contains("depends_on", StringComparison.Ordinal) ? "depends_on"
                    : sub.Contains("calls", StringComparison.Ordinal) ? "calls" : "references";
                rawEdges.Add((kind, cells));
            }
        }
        foreach (var (kind, cells) in rawEdges)
        {
            var from = Strip(cells[0]);
            var to = Strip(cells[1]);
            o.Edges.Add(kind == "contains"
                ? $"{from}|{to}|contains|Exact||{nodeSpans.GetValueOrDefault(to, "")}"
                : $"{from}|{to}|{kind}|{Strip(cells[2])}|{FacetsOf(cells[3])}|{SpanOf(cells[4])}");
        }
        return o;
    }

    private static string NodeKind(string sub, bool external) =>
        external ? "external" : sub.StartsWith("Files", StringComparison.Ordinal) ? "file" : sub.StartsWith("Data items", StringComparison.Ordinal) ? "field" : "callable";

    private static string Strip(string cell) => cell.Trim().Trim('`');

    private static string SpanOf(string cell) => Strip(cell) == "-" ? "" : Strip(cell);

    private static string FacetsOf(string cell) =>
        string.Join(",", Cell.Matches(cell).Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal));

    public static string Key(Node n) =>
        $"{n.Id}|{n.Kind}|{n.Name}|{(n.Kind == NodeKinds.File ? "" : string.Join(",", n.Facets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value)))}|{SpanText(n.Span)}";

    public static string Key(Edge e) =>
        $"{e.From}|{e.To}|{e.Kind}|{e.Confidence}|{string.Join(",", e.Facets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value))}|{SpanText(e.Span)}";

    private static string SpanText(SourceSpan? s) => s is null ? "" : $"{s.FilePath}:{s.StartLine}:{s.StartColumn}-{s.EndLine}:{s.EndColumn}";
}
