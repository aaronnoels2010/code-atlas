using CodeAtlas.Core;

namespace CodeAtlas.Isolation.Tests;

internal static class Samples
{
    public static WorkOrder Order(string root = "/repo") => new(root,
        [new ScannedFile("src/Ä.cs", "csharp", "abc", 12)],
        [new ProjectInfo("src/A.csproj", "A", ProjectKinds.ClassLibrary, false, ["src/Ä.cs"], ["src/B.csproj"], ["Newtonsoft.Json"],
            new Dictionary<string, string> { ["k"] = "v" })],
        new Dictionary<string, string> { ["src/Ä.cs"] = "src/Ä.cs" });

    public static GraphFragment Fragment()
    {
        var span = new SourceSpan("src/Ä.cs", 1, 2, 3, 4);
        return new GraphFragment(
            [new Node("n:a", NodeKinds.Type, "Ä \"q\" <x>", span, "x", "1", new Dictionary<string, string> { ["z.b"] = "2", ["a.a"] = "1" }),
             new Node("n:b", NodeKinds.File, "b", null, "x", "1", new Dictionary<string, string>())],
            [new Edge("n:a", "n:b", EdgeKinds.Calls, span, "x", Confidence.Heuristic, new Dictionary<string, string>())],
            [new Diagnostic("x.code", "msg \u00e9 \t end", null, "x")]);
    }

    public static string Written(GraphFragment f)
    {
        var w = new StringWriter { NewLine = "\n" };
        WorkerProtocol.WriteFragment(f, w);
        return w.ToString();
    }
}
