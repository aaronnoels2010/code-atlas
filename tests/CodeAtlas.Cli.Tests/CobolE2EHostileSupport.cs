using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Cli.Tests;

/// <summary>One scan of a hostile repo through the real CLI child process.</summary>
internal sealed record HostileRun(int Code, string Out, string Err, double Seconds, string SnapshotDir, string Repo)
{
    public string Id => Out.Trim();
    public Graph Graph => SnapshotReader.Read(SnapshotDir).Graph;
}

/// <summary>A copy of the built CLI in a unique folder. Its folder name is the marker that finds a leftover worker process.
/// One fixture per test class, so a class never sees the workers of another class that runs in parallel.</summary>
public sealed class HostileCli : IDisposable
{
    private readonly string _dir = Path.Combine(CliHarness.TempDir(), "hcli-" + Guid.NewGuid().ToString("N"));
    private static readonly object Gate = new();
    private static readonly List<(string Label, double Seconds)> Times = [];

    public string Marker => Path.GetFileName(_dir);

    public HostileCli() => CliHarness.CopyDirectory(AppContext.BaseDirectory, _dir);

    internal async Task<HostileRun> Run(string repo, string label, bool inProcess = false, params string[] extra)
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        string[] args = ["scan", repo, "--out", snap, .. (inProcess ? new[] { "--in-process" } : []), .. extra];
        var psi = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add(Path.Combine(_dir, "CodeAtlas.Cli.dll"));
        foreach (var a in args) psi.ArgumentList.Add(a);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using var p = System.Diagnostics.Process.Start(psi)!;
        p.StandardInput.Close();
        var outTask = p.StandardOutput.ReadToEndAsync();
        var errTask = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(150));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch (InvalidOperationException) { /* gone */ }
            Assert.Fail($"[{label}] the scan did not end within 150 s");
        }
        var seconds = clock.Elapsed.TotalSeconds;
        lock (Gate) Times.Add(($"{label}{(inProcess ? " (in-process)" : "")}", seconds));
        Console.WriteLine($"HOSTILE-TIME {seconds:F1} s  {label}{(inProcess ? " (in-process)" : "")}");
        Assert.True(seconds < 60, $"[{label}] the scan took {seconds:F1} s (limit 60 s)");
        return new HostileRun(p.ExitCode, await outTask, await errTask, seconds, snap, repo);
    }

    public async Task NoWorkerLeft(string label) =>
        Assert.True(await E2ESupport.WaitFor(() => E2ESupport.Pids(Marker + ".*__worker").Count == 0, 5_000), $"[{label}] a worker process is left");

    public void Dispose()
    {
        E2ESupport.KillAll(Marker);
        try { Directory.Delete(Path.GetDirectoryName(_dir)!, true); } catch (IOException) { /* temp */ }
    }
}

internal static class CobolHostile
{
    public const string CleanPath = "clean/CLEAN.cbl";
    public const string CleanProgramId = "cobol::clean/CLEAN.cbl#CLEAN";

    /// <summary>Fixed format: columns 1 to 6 sequence area, column 7 indicator, text from column 8.</summary>
    public static string F(params string[] lines) => string.Concat(lines.Select(l => "       " + l + "\n"));

    public static readonly string CleanCobol = F(
        "IDENTIFICATION DIVISION.",
        "PROGRAM-ID. CLEAN.",
        "DATA DIVISION.",
        "WORKING-STORAGE SECTION.",
        "01 CLEAN-ITEM PIC X(4).",
        "PROCEDURE DIVISION.",
        "MAIN-PARA.",
        "    PERFORM WORK-PARA.",
        "    CALL 'EXTSUB' USING CLEAN-ITEM.",
        "    GOBACK.",
        "WORK-PARA.",
        "    MOVE 'A' TO CLEAN-ITEM.");

    public const string CleanCsProj = "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>";
    public const string CleanCs = "namespace CleanLib;\n\npublic class Calc\n{\n    public int Add(int a, int b) => a + b;\n}\n";

    /// <summary>A fresh temp repo with the unrelated clean COBOL program, the clean C# project pair, an optional config and the hostile files.</summary>
    public static string Repo(string? config, params (string Path, byte[] Bytes)[] files)
    {
        var repo = Path.Combine(CliHarness.TempDir(), "repo");
        Directory.CreateDirectory(repo);
        Put(repo, CleanPath, Encoding.UTF8.GetBytes(CleanCobol));
        Put(repo, "cs/CleanLib.csproj", Encoding.UTF8.GetBytes(CleanCsProj));
        Put(repo, "cs/Calc.cs", Encoding.UTF8.GetBytes(CleanCs));
        if (config is not null) Put(repo, ".codeatlas.json", Encoding.UTF8.GetBytes(config));
        foreach (var (p, b) in files) Put(repo, p, b);
        return repo;
    }

    public static string Repo(string? config, params (string Path, string Text)[] files) =>
        Repo(config, files.Select(f => (f.Path, Encoding.UTF8.GetBytes(f.Text))).ToArray());

    private static void Put(string repo, string rel, byte[] bytes)
    {
        var full = System.IO.Path.Combine(repo, rel);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
    }

    /// <summary>The common assertions of exit test 3. Every message names <paramref name="label"/>.</summary>
    public static Graph AssertSane(HostileRun run, string label, params string[] expectedCodes)
    {
        Assert.True(run.Code == 0, $"[{label}] exit {run.Code}: {Cut(run.Err)}");
        Assert.True(Regex.IsMatch(run.Out.Trim(), "^[0-9a-f]{64}$"), $"[{label}] stdout is not a snapshot id: {Cut(run.Out)}");
        Assert.DoesNotMatch(@"Unhandled exception|^\s+at \S+\(|Exception:", run.Err);
        var g = run.Graph;
        Assert.Empty(SchemaValidator.Validate(g));
        var iso = g.Diagnostics.Where(d => d.Code.StartsWith("isolation.", StringComparison.Ordinal)).Select(d => d.Code + ": " + Cut(d.Message)).ToList();
        Assert.True(iso.Count == 0, $"[{label}] isolation diagnostics: {string.Join(" | ", iso)}");
        Assert.True(g.Nodes.Any(n => n.Id == CleanProgramId), $"[{label}] the clean COBOL program is missing");
        Assert.True(g.Nodes.Any(n => n.Id == CleanProgramId + "/P:MAIN-PARA"), $"[{label}] the clean COBOL paragraph is missing");
        Assert.True(g.Edges.Any(e => e.Kind == "calls" && e.To == "ext::cobol:program:EXTSUB" && e.Extractor == "cobol"), $"[{label}] the clean CALL edge is missing");
        Assert.True(g.Nodes.Any(n => n.Extractor == "csharp-roslyn" && n.Kind == "type" && n.Name == "Calc"), $"[{label}] the C# type Calc is missing");
        if (Environment.GetEnvironmentVariable("HOSTILE_DUMP") == "1")
            foreach (var d in g.Diagnostics.Where(d => !d.Code.StartsWith("csharp", StringComparison.Ordinal)).Take(60))
                Console.WriteLine($"HOSTILE-DIAG [{label}] {d.Code} {d.Span?.FilePath}:{d.Span?.StartLine} {Cut(d.Message)}");
        if (Environment.GetEnvironmentVariable("HOSTILE_DUMP") == "2")
            foreach (var n in g.Nodes.Where(n => n.Extractor == "cobol" && n.Id.Contains("long.cbl", StringComparison.Ordinal) || n.Id.StartsWith("ext::", StringComparison.Ordinal)))
                Console.WriteLine($"HOSTILE-NODE [{label}] {n.Kind} {n.Id.Length} {n.Id[..Math.Min(40, n.Id.Length)] + "..." + n.Id[Math.Max(0, n.Id.Length - 30)..]}");
        if (Environment.GetEnvironmentVariable("HOSTILE_DUMP") == "3")
            foreach (var e in g.Edges.Where(e => e.Extractor == "cobol" && e.From.Contains("long.cbl", StringComparison.Ordinal)))
                Console.WriteLine($"HOSTILE-EDGE [{label}] {e.Kind} {e.From.Length}:{e.From[^12..]} -> {e.To.Length}:{e.To[..Math.Min(30, e.To.Length)]}...{e.To[^12..]} {string.Join(",", e.Facets.Select(f => f.Key + "=" + (f.Value.Length > 20 ? f.Value[..20] + "..." : f.Value)))}");
        var temp = Path.GetTempPath().TrimEnd('/');
        foreach (var d in g.Diagnostics)
        {
            Assert.True(d.Message.Length <= 2048 || !d.Code.StartsWith("cobol.", StringComparison.Ordinal), $"[{label}] {d.Code} message has {d.Message.Length} chars");
            foreach (var bad in new[] { run.Repo, temp, "codeatlas-cli-", "/private/var", "/Users/" })
                Assert.True(!d.Message.Contains(bad, StringComparison.Ordinal), $"[{label}] {d.Code} message holds a path ({bad}): {Cut(d.Message)}");
            if (d.Span is not null) Assert.True(!System.IO.Path.IsPathRooted(d.Span.FilePath), $"[{label}] {d.Code} span path is absolute: {d.Span.FilePath}");
        }
        foreach (var n in g.Nodes) AssertClean(n.Id, label, "node id"); 
        foreach (var n in g.Nodes) AssertClean(n.Name, label, "node name");
        foreach (var d in g.Diagnostics) AssertClean(d.Message, label, "diagnostic message");
        var codes = string.Join(", ", g.Diagnostics.Select(d => d.Code).Distinct().OrderBy(x => x, StringComparer.Ordinal));
        foreach (var code in expectedCodes)
            Assert.True(g.Diagnostics.Any(d => d.Code == code), $"[{label}] diagnostic {code} is missing; present: {codes}");
        foreach (var c in g.Diagnostics.Where(d => d.Code.StartsWith("cobol.", StringComparison.Ordinal)).GroupBy(d => d.Code))
            Assert.True(c.Count() <= 200, $"[{label}] {c.Key} appears {c.Count()} times (cap 200)");
        return g;
    }

    /// <summary>No control character, no U+2028/U+2029, no lone surrogate in a string of the answer.</summary>
    private static void AssertClean(string text, string label, string what)
    {
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var bad = char.IsControl(c) || c is '\u2028' or '\u2029'
                || (char.IsHighSurrogate(c) && !(i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])))
                || (char.IsLowSurrogate(c) && !(i > 0 && char.IsHighSurrogate(text[i - 1])));
            Assert.True(!bad, $"[{label}] {what} holds U+{(int)c:X4}: {Cut(text)}");
        }
    }

    public static string Cut(string s) => s.Length <= 300 ? s : s[..300] + "...";

    /// <summary>Scans, asserts, scans again (same id), checks no worker is left. Optionally compares with --in-process.</summary>
    public static async Task<(Graph Graph, HostileRun Run)> Check(HostileCli cli, string repo, string label, bool inProcess, params string[] expectedCodes)
    {
        var run = await cli.Run(repo, label);
        var g = AssertSane(run, label, expectedCodes);
        var again = await cli.Run(repo, label + " #2");
        Assert.True(again.Code == 0 && again.Id == run.Id, $"[{label}] the second run gives another id: {run.Id} vs {again.Id}");
        if (inProcess)
        {
            var inproc = await cli.Run(repo, label, inProcess: true);
            Assert.True(inproc.Code == 0, $"[{label}] --in-process exit {inproc.Code}: {Cut(inproc.Err)}");
            Assert.True(inproc.Id == run.Id, $"[{label}] --in-process id {inproc.Id} differs from isolated {run.Id}");
        }
        await cli.NoWorkerLeft(label);
        return (g, run);
    }

    public static bool HasNode(Graph g, string id) => g.Nodes.Any(n => n.Id == id);

    public static string Describe(Graph g, string pathPart) =>
        string.Join(" | ", g.Nodes.Where(n => n.Id.Contains(pathPart, StringComparison.Ordinal)).Take(8).Select(n => n.Id)
            .Concat(g.Diagnostics.Where(d => d.Span?.FilePath.Contains(pathPart, StringComparison.Ordinal) == true || d.Message.Contains(pathPart, StringComparison.Ordinal)).Take(8).Select(d => d.Code)));

    public static string Lines(int n, Func<int, string> line)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < n; i++) sb.Append(line(i)).Append('\n');
        return sb.ToString();
    }

    public static string Culture(int n) => n.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Collects every failed case of a group, so one broken case does not hide the others.</summary>
internal sealed class Soft
{
    private readonly List<string> _fails = [];
    public void True(bool condition, string message) { if (!condition) _fails.Add(message); }
    public void Done() => Assert.True(_fails.Count == 0, "\n" + string.Join("\n", _fails));
}
