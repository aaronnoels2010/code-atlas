using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>A scan through the real CLI path (default pipeline: the analyzers run in worker child processes unless in-process).</summary>
internal sealed record CobolScan(int Code, string Out, string Err, string SnapshotDir)
{
    public string Id => Out.Trim();
    public Graph Graph => SnapshotReader.Read(SnapshotDir).Graph;
    public SnapshotManifest Manifest => SnapshotReader.Read(SnapshotDir).Manifest;
    public IEnumerable<Node> CobolNodes => Graph.Nodes.Where(n => n.Extractor == "cobol");
    public IEnumerable<Edge> CobolEdges => Graph.Edges.Where(e => e.Extractor == "cobol");
    public IEnumerable<Diagnostic> CobolDiagnostics => Graph.Diagnostics.Where(d => d.Code.StartsWith("cobol.", StringComparison.Ordinal));
}

internal static class CobolE2ESupport
{
    public static string Fixture(string name) => E2ESupport.FindUp("fixtures/" + name);

    public static async Task<CobolScan> Scan(string repo, bool inProcess = false)
    {
        var dir = Path.Combine(CliHarness.TempDir(), "snap");
        var args = inProcess ? new[] { "scan", repo, "--in-process", "--out", dir } : new[] { "scan", repo, "--out", dir };
        var r = await CliHarness.Run(args);
        return new CobolScan(r.Code, r.Out, r.Err, dir);
    }

    /// <summary>Copies a fixture to a fresh temp folder; <paramref name="config"/> null removes `.codeatlas.json`, else replaces it.</summary>
    public static string CopyWithConfig(string fixture, string? config, string name = "repo")
    {
        var copy = CliHarness.CopyOf(Fixture(fixture), name);
        var path = Path.Combine(copy, ".codeatlas.json");
        if (config is null) File.Delete(path); else File.WriteAllText(path, config);
        return copy;
    }

    public static string Repo(string? config, params (string Path, string Text)[] files)
    {
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(repo);
        foreach (var (p, text) in files)
        {
            var full = Path.Combine(repo, p);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
        }
        if (config is not null) File.WriteAllText(Path.Combine(repo, ".codeatlas.json"), config);
        return repo;
    }

    public static string NodeKey(Node n) =>
        $"{n.Id}|{n.Kind}|{n.Name}|{(n.Kind == NodeKinds.File ? "" : string.Join(",", n.Facets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value)))}|{SpanText(n.Span)}";

    public static string EdgeKey(Edge e) =>
        $"{e.From}|{e.To}|{e.Kind}|{e.Confidence}|{string.Join(",", e.Facets.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value))}|{SpanText(e.Span)}";

    public static string DiagnosticKey(Diagnostic d) => $"{d.Code}|{d.Span?.FilePath}|{d.Span?.StartLine}";

    private static string SpanText(SourceSpan? s) => s is null ? "" : $"{s.FilePath}:{s.StartLine}:{s.StartColumn}-{s.EndLine}:{s.EndColumn}";

    public static string Diff(IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var e = expected.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var a = actual.OrderBy(x => x, StringComparer.Ordinal).ToList();
        var missing = e.Except(a).ToList();
        var extra = a.Except(e).ToList();
        return missing.Count == 0 && extra.Count == 0 ? "" : "\nMISSING:\n" + string.Join("\n", missing) + "\nEXTRA:\n" + string.Join("\n", extra);
    }
}

/// <summary>The node, edge and diagnostic tables of a fixture README. Read from the README text (the oracle), never from analyzer output.</summary>
internal sealed class CobolReadmeOracle
{
    public List<string> Nodes { get; } = [];
    public List<string> Edges { get; } = [];
    public List<string> Diagnostics { get; } = [];

    private static readonly Regex Cell = new(@"`([^`]*)`");

    public static CobolReadmeOracle Read(string fixtureName)
    {
        var lines = File.ReadAllLines(Path.Combine(CobolE2ESupport.Fixture(fixtureName), "README.md"));
        var o = new CobolReadmeOracle();
        var mode = "";
        var sub = "";
        var nodeSpans = new Dictionary<string, string>(StringComparer.Ordinal);
        var rawEdges = new List<(string Kind, string[] Cells)>();
        var inMain = true;
        foreach (var line in lines)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                mode = line.Contains("Expected nodes", StringComparison.Ordinal) ? "nodes"
                    : line.Contains("Expected edges", StringComparison.Ordinal) ? "edges"
                    : line.Contains("Expected diagnostics", StringComparison.Ordinal) ? "diagnostics" : "";
                sub = "";
                continue;
            }
            if (line.StartsWith("### ", StringComparison.Ordinal)) { sub = line[4..]; continue; }
            if (mode == "" || !line.StartsWith("| ", StringComparison.Ordinal)) continue;
            var cells = line.Trim().Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells[0] is "Id" or "From" or "Path" or "Code" || cells[0].StartsWith("---", StringComparison.Ordinal)) continue;
            if (mode == "diagnostics")
            {
                o.Diagnostics.Add($"{Strip(cells[0])}|{Strip(cells[1])}|{Strip(cells[2])}");
            }
            else if (mode == "nodes")
            {
                var id = Strip(cells[0]);
                if (cells.Length == 2) { o.Nodes.Add($"{id}|external|{Strip(cells[1])}||"); continue; }
                var kind = sub.StartsWith("Files", StringComparison.Ordinal) ? "file" : sub.StartsWith("Data items", StringComparison.Ordinal) ? "field" : "callable";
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
        _ = inMain;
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

    private static string Strip(string cell) => cell.Trim().Trim('`');
    private static string SpanOf(string cell) => Strip(cell) == "-" ? "" : Strip(cell);
    private static string FacetsOf(string cell) =>
        string.Join(",", Cell.Matches(cell).Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal));
}
