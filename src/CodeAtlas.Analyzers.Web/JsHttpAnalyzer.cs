using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Web;

/// <summary>
/// Stub extractor of HTTP call sites in .js and .mjs files (fetch and axios). It feeds the HTTP route linker.
/// The real frontend analyzer replaces it in a later phase.
/// </summary>
public sealed class JsHttpAnalyzer : IAnalyzer
{
    /// <summary>Files larger than this are skipped with a diagnostic.</summary>
    internal const long MaxFileBytes = 1024 * 1024;

    public string Id => "js-http-stub";
    public string Version => "0.1.0";

    public bool CanAnalyze(WorkOrder order) => order.Files.Any(f => f.Language == "javascript");

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        var diagnostics = new List<Diagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var files = order.Files
            .Where(f => f.Language == "javascript" && IsScript(f.Path))
            .OrderBy(f => f.Path, StringComparer.Ordinal);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(file.Path)) continue;
            try { Process(order, file.Path, nodes, edges, diagnostics); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(WebTexts.ReadFailedCode, string.Format(WebTexts.ReadFailedMessage, file.Path), null, Id));
            }
        }
        return new GraphFragment(nodes, edges, diagnostics);
    }

    private static bool IsScript(string path) =>
        path.EndsWith(".js", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase);

    private void Process(WorkOrder order, string path, List<Node> nodes, List<Edge> edges, List<Diagnostic> diagnostics)
    {
        var full = order.ResolvePath(path);
        if (new FileInfo(full).Length > MaxFileBytes)
        {
            diagnostics.Add(new Diagnostic(WebTexts.SourceTooLargeCode, string.Format(WebTexts.SourceTooLargeMessage, path, MaxFileBytes), null, Id));
            return;
        }
        var text = File.ReadAllText(full);
        var fileId = "file::" + path;
        nodes.Add(new Node(fileId, NodeKinds.File, Path.GetFileName(path), null, Id, Version,
            new Dictionary<string, string> { ["core.language"] = "javascript" }));

        var result = JsCallScanner.Scan(text);
        if (result.Calls.Count > 0)
        {
            var starts = LineStarts(text);
            foreach (var call in result.Calls)
            {
                var (l1, c1) = At(starts, call.Start);
                var (l2, c2) = At(starts, call.End);
                var span = new SourceSpan(path, l1, c1, l2, c2);
                var dynamic = call.Path is null;
                var callPath = call.Path ?? WebTexts.DynamicPath;
                var id = $"callsite::{path}#{l1}:{c1}";
                nodes.Add(new Node(id, NodeKinds.CallSite, $"{call.Method} {callPath}", span, Id, Version, new Dictionary<string, string>
                {
                    ["http.method"] = call.Method,
                    ["http.path"] = callPath,
                    ["http.dynamic"] = dynamic ? "true" : "false",
                    ["core.language"] = "javascript",
                }));
                edges.Add(new Edge(fileId, id, EdgeKinds.Contains, null, Id, Confidence.Exact, new Dictionary<string, string>()));
            }
        }
        if (result.TooMany)
            diagnostics.Add(new Diagnostic(WebTexts.TooManyCallsCode, string.Format(WebTexts.TooManyCallsMessage, path, JsCallScanner.MaxCalls), null, Id));
    }

    private static List<int> LineStarts(string text)
    {
        var starts = new List<int> { 0 };
        for (var i = 0; i < text.Length; i++)
            if (text[i] == '\n') starts.Add(i + 1);
        return starts;
    }

    private static (int Line, int Column) At(List<int> starts, int offset)
    {
        var i = starts.BinarySearch(offset);
        if (i < 0) i = ~i - 1;
        return (i + 1, offset - starts[i] + 1);
    }
}
