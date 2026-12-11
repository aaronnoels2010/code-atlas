using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CodeAtlas.Core;
using CodeAtlas.Isolation;

// Test-only worker. Behaves by analyzer id: ok, hang, crash-exit-7, stack-overflow, garbage, flood, memory-hog, ignore-cancel.
// Hostile modes write their own pid and the pid of a grandchild to <RepoRoot>/pids.txt so tests can prove no process survives.
// `__host <mode> <repoRoot>` is an intermediate host: it runs a ProcessAnalyzer over the worker mode, so a test can kill the host.
if (args.Length == 3 && args[0] == "__host")
{
    var hostLauncher = WorkerLauncher.ForCurrentProcess();
    var hosted = new ProcessAnalyzer(new Misbehaving(args[1], _ => Fx.Empty), hostLauncher, new IsolationOptions(TimeSpan.FromSeconds(300)));
    hosted.Analyze(new WorkOrder(args[2], [], [], new Dictionary<string, string>()));
    return 0;
}

if (args.Length != 2 || args[0] != "__worker") return 64;
var mode = args[1];

if (mode == "grandchild") { HostWatcher.StartFromEnvironment(); Thread.Sleep(Timeout.Infinite); return 0; }

// Exits before it reads the order.
if (mode == "early-exit") return 0;

// Writes 100 MB to stderr, then gives a valid answer.
if (mode == "stderr-flood")
{
    DrainStdin();
    using var e = Console.OpenStandardError();
    var chunk = new byte[64 * 1024];
    Array.Fill(chunk, (byte)'e');
    for (var i = 0; i < 100 * 1024 * 1024 / chunk.Length; i++) e.Write(chunk);
    using var o = Console.OpenStandardOutput();
    using var w = new StreamWriter(o, new System.Text.UTF8Encoding(false)) { NewLine = "\n" };
    WorkerProtocol.WriteFragment(new GraphFragment([], [], [new Diagnostic("x.flood", "ok", null, "x")]), w);
    return 0;
}

if (mode == "garbage")
{
    DrainStdin();
    using var o = Console.OpenStandardOutput();
    o.Write("this is not an answer\n"u8);
    return 0;
}

if (mode == "flood")
{
    DrainStdin();
    using var o = Console.OpenStandardOutput();
    var line = new byte[64 * 1024];
    Array.Fill(line, (byte)'x');
    line[^1] = (byte)'\n';
    while (true) o.Write(line);
}

var analyzers = new IAnalyzer[]
{
    new Misbehaving("ok", _ =>
    {
        var span = new SourceSpan("src/\u00c4.cs", 1, 2, 3, 4);
        return new GraphFragment(
            [new Node("n:a", NodeKinds.Type, "\u00c4 \"q\" <x>", span, "x", "1", new Dictionary<string, string> { ["z.b"] = "2", ["a.a"] = "1" }),
             new Node("n:b", NodeKinds.File, "b", null, "x", "1", new Dictionary<string, string>())],
            [new Edge("n:a", "n:b", EdgeKinds.Calls, span, "x", Confidence.Heuristic, new Dictionary<string, string>())],
            [new Diagnostic("x.code", "msg \u00e9 \t end", null, "x")]);
    }),
    new Misbehaving("info", _ => new GraphFragment([], [], [new Diagnostic("info", $"{Directory.GetCurrentDirectory()}|{Environment.GetEnvironmentVariable("DOTNET_gcServer")}", null, "info")])),
    new Misbehaving("settings", o => new GraphFragment([], [], [new Diagnostic("x.settings",
        o.Settings is null ? "none" : string.Join("|", o.Settings.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => $"{kv.Key}={kv.Value}")), null, "x")])),
    new Misbehaving("hang", o => { Announce(o, spawnGrandchild: true); Thread.Sleep(Timeout.Infinite); return Fx.Empty; }),
    new Misbehaving("ignore-cancel", o =>
    {
        Announce(o, spawnGrandchild: true);
        using var a = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => c.Cancel = true);
        using var b = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => c.Cancel = true);
        using var c = PosixSignalRegistration.Create(PosixSignal.SIGHUP, c => c.Cancel = true);
        Thread.Sleep(Timeout.Infinite);
        return Fx.Empty;
    }),
    new Misbehaving("crash-exit-7", o =>
    {
        Announce(o, spawnGrandchild: false);
        Console.Error.WriteLine("crash marker");
        Environment.Exit(7);
        return Fx.Empty;
    }),
    new Misbehaving("stack-overflow", o => { Announce(o, spawnGrandchild: false); return new GraphFragment([], [], [new Diagnostic("x", Recurse(1).ToString(), null, "x")]); }),
    new Misbehaving("memory-hog", o =>
    {
        Announce(o, spawnGrandchild: false);
        List<byte[]> keep = [];
        for (var i = 0; i < 100; i++)
        {
            var chunk = new byte[50 * 1024 * 1024];
            for (var j = 0; j < chunk.Length; j += 4096) chunk[j] = 1;
            keep.Add(chunk);
            Thread.Sleep(20);
        }
        Thread.Sleep(Timeout.Infinite);
        return Fx.Empty;
    }),
};

return WorkerHost.Run(mode, analyzers, Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error, default);

static void DrainStdin() => Console.OpenStandardInput().CopyTo(Stream.Null);

static void Announce(WorkOrder order, bool spawnGrandchild)
{
    var lines = new List<string> { Environment.ProcessId.ToString() };
    if (spawnGrandchild)
    {
        var l = WorkerLauncher.ForCurrentProcess();
        var psi = new ProcessStartInfo(l.FileName) { UseShellExecute = false };
        foreach (var a in l.LeadingArguments) psi.ArgumentList.Add(a);
        psi.ArgumentList.Add("__worker");
        psi.ArgumentList.Add("grandchild");
        lines.Add(Process.Start(psi)!.Id.ToString());
    }
    File.WriteAllLines(Path.Combine(order.RepoRoot, "pids.txt"), lines);
}

[MethodImpl(MethodImplOptions.NoInlining)]
static long Recurse(long n) => Recurse(n + 1) + n;

internal sealed class Misbehaving(string id, Func<WorkOrder, GraphFragment> run) : IAnalyzer
{
    public string Id => id;
    public string Version => "1";
    public bool CanAnalyze(WorkOrder order) => true;
    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => run(order);
}

internal static class Fx
{
    public static readonly GraphFragment Empty = new([], [], []);
}
