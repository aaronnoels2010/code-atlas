using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Jcl.Tests;

/// <summary>Writes JCL sources to a temp directory, runs the analyzer, and cleans up.</summary>
internal static class Harness
{
    public static GraphFragment Run(string source, string path = "jobs/BASIC.jcl") => RunFiles((path, source));

    public static GraphFragment RunFiles(params (string Path, string Content)[] files)
    {
        var root = Path.Combine(Path.GetTempPath(), "atlas-jcl-" + Guid.NewGuid().ToString("N"));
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
            return new JclAnalyzer().Analyze(new WorkOrder(root, scanned, []));
        }
        finally { Directory.Delete(root, true); }
    }

    public static Node Node(GraphFragment f, string id) => Assert.Single(f.Nodes, n => n.Id == id);

    public static Node Step(GraphFragment f, string name) =>
        Assert.Single(f.Nodes, n => n.Kind == NodeKinds.Callable && n.Facets.TryGetValue("jcl.kind", out var v) && v == "step" && n.Name == name);

    private static class Languages
    {
        public static string For(string path) => Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".jcl" => "jcl",
            _ => "other",
        };
    }
}
