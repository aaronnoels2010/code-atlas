using System.Text;
using System.Text.Json;
using CodeAtlas.Core;
using CodeAtlas.Mcp;

namespace CodeAtlas.Mcp.Tests;

internal static class TestGraphs
{
    public const string AddInt = "cs:Lib:Lib/Calculator/Add(int,int)";
    public const string AddDouble = "cs:Lib:Lib/Calculator/Add(double,double)";
    public const string Twice = "cs:Lib:Lib/Calculator/Twice(int)";
    public const string Run = "cs:App:App/Runner/Run()";
    public const string Sqrt = "ext::System.Math.Sqrt";

    private static readonly IReadOnlyDictionary<string, string> NoFacets = new Dictionary<string, string>();

    public static Node N(string id, string kind, string name, int line = 1) =>
        new(id, kind, name, new SourceSpan("src/" + name + ".cs", line, 1, line + 1, 2), "test", "1", NoFacets);

    public static Edge E(string from, string to, Confidence c, int line = 5) =>
        new(from, to, EdgeKinds.Calls, new SourceSpan("src/call.cs", line, 3, line, 9), "test", c, NoFacets);

    public static Graph Small()
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(
            [
                N("cs:Lib:Lib/Calculator", NodeKinds.Type, "Calculator"),
                N(AddInt, NodeKinds.Callable, "Add"),
                N(AddDouble, NodeKinds.Callable, "Add", 10),
                N(Twice, NodeKinds.Callable, "Twice", 20),
                N("cs:App:App/Runner", NodeKinds.Type, "Runner"),
                N(Run, NodeKinds.Callable, "Run"),
                N(Sqrt, NodeKinds.External, "System.Math.Sqrt"),
            ],
            [
                E(Twice, AddInt, Confidence.Exact),
                E(Run, AddInt, Confidence.Heuristic, 7),
                E(Run, Twice, Confidence.Exact, 8),
                E(AddInt, Sqrt, Confidence.Exact),
            ], []));
        return b.Build();
    }

    public static Graph Many(int count)
    {
        var b = new GraphBuilder();
        b.Add(new GraphFragment(Enumerable.Range(0, count).Select(i => N($"cs:Big:Big/Item{i:D3}", NodeKinds.Type, $"Item{i:D3}")).ToList(), [], []));
        return b.Build();
    }

    public static string Write(Graph g)
    {
        var dir = Path.Combine(Path.GetTempPath(), "codeatlas-mcp-" + Guid.NewGuid().ToString("N"));
        SnapshotWriter.Write(g, new SnapshotInputs(new Dictionary<string, string> { ["test"] = "1" }, "cfg", null), dir);
        return dir;
    }

    /// <summary>Feeds every line to the server, waits for EOF, returns one parsed response per output line.</summary>
    public static async Task<List<JsonElement>> Drive(string snapshotDir, params string[] lines)
    {
        var input = new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
        var output = new MemoryStream();
        await McpQueryServer.RunAsync(input, output, snapshotDir, CancellationToken.None);
        return Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
    }

    public static string Call(int id, string tool, string argsJson) =>
        "{\"jsonrpc\":\"2.0\",\"id\":" + id + ",\"method\":\"tools/call\",\"params\":{\"name\":\"" + tool + "\",\"arguments\":" + argsJson + "}}";
}
