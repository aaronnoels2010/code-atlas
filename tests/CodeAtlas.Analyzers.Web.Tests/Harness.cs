using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Web.Tests;

/// <summary>Writes JavaScript sources to a temp directory, runs the analyzer, and cleans up.</summary>
internal static class Harness
{
    public static GraphFragment Run(string source, string path = "web/app.js") => RunFiles((path, source));

    public static GraphFragment RunFiles(params (string Path, string Content)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "atlas-web-" + Guid.NewGuid().ToString("N"));
        try
        {
            var scanned = new List<ScannedFile>();
            foreach (var (p, content) in files)
            {
                var full = Path.Combine(root, p.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                File.WriteAllText(full, content);
                scanned.Add(new ScannedFile(p, Languages.For(p), "hash", new FileInfo(full).Length));
            }
            return new JsHttpAnalyzer().Analyze(new WorkOrder(root, scanned, []));
        }
        finally { Directory.Delete(root, true); }
    }

    public static (GraphFragment Fragment, TimeSpan Elapsed) Timed(string source)
    {
        var sw = Stopwatch.StartNew();
        var f = Run(source);
        return (f, sw.Elapsed);
    }

    public static List<Node> Sites(GraphFragment f) =>
        f.Nodes.Where(n => n.Kind == NodeKinds.CallSite).OrderBy(n => n.Span!.StartLine).ThenBy(n => n.Span!.StartColumn).ToList();

    /// <summary>Compact form: "METHOD path @line:col".</summary>
    public static List<string> Summary(GraphFragment f) =>
        Sites(f).Select(n => $"{n.Name} @{n.Span!.StartLine}:{n.Span.StartColumn}").ToList();

    public static string FixtureRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "web-js");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("fixtures/web-js not found above " + AppContext.BaseDirectory);
    }

    private static class Languages
    {
        public static string For(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".js" or ".mjs" => "javascript",
            ".ts" => "typescript",
            _ => "other",
        };
    }
}
