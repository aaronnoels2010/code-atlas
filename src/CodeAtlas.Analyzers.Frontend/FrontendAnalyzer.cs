using System.Text;
using System.Text.Json;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Frontend;

/// <summary>
/// TypeScript and Vue analyzer. It runs the TypeScript compiler API in one Node child process per run
/// (JSON request on stdin, JSON answer on stdout) and maps the answer to graph facts.
/// </summary>
public sealed class FrontendAnalyzer : IAnalyzer
{
    private const int MinimumNodeMajor = 18;
    private const string TypeScript = "typescript";
    private const string Vue = "vue";
    private const string AngularTemplate = "angular-template";

    private static readonly FrontendOptions Defaults = new();

    private readonly FrontendOptions _options;
    private readonly ToolchainLocator _locator;

    public FrontendAnalyzer() : this(new FrontendOptions()) { }

    internal FrontendAnalyzer(FrontendOptions options) : this(options, new ToolchainLocator()) { }

    internal FrontendAnalyzer(FrontendOptions options, ToolchainLocator locator)
    {
        _options = options;
        _locator = locator;
    }

    public string Id => FrontendTexts.Extractor;
    public string Version => FrontendTexts.Version;

    public bool CanAnalyze(WorkOrder order) => order.Files.Any(f => f.Language is TypeScript or Vue);

    public GraphFragment Analyze(WorkOrder order, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var all = order.Files.Where(IsFrontend).OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var files = all.Where(f => !order.IsInExtraRoot(f.Path)).ToList();
        var fragment = AnalyzeFiles(order, files, ct);
        var skipped = all.Count - files.Count;
        if (skipped == 0) return fragment;
        var note = Diag(FrontendTexts.ExtraRootSkippedCode, string.Format(System.Globalization.CultureInfo.InvariantCulture, FrontendTexts.ExtraRootSkippedMessage, skipped));
        return new GraphFragment(fragment.Nodes, fragment.Edges, fragment.Diagnostics.Append(note).ToList());
    }

    private GraphFragment AnalyzeFiles(WorkOrder order, List<ScannedFile> files, CancellationToken ct)
    {
        if (files.Count == 0) return Empty([]);

        var node = _options.NodePath ?? _locator.FindNode();
        var major = node is null ? null : NodeRunner.MajorVersion(node);
        if (node is null || major is null) return Failure(FrontendTexts.NodeMissingCode, FrontendTexts.NodeMissingMessage);
        if (major < MinimumNodeMajor)
            return Failure(FrontendTexts.NodeTooOldCode, string.Format(FrontendTexts.NodeTooOldMessage, major, MinimumNodeMajor));

        var toolchain = _options.ToolchainDir is { } dir ? ToolchainLocator.Inspect(dir) : _locator.FindToolchain(node);
        if (toolchain is null) return Failure(FrontendTexts.ToolchainMissingCode, FrontendTexts.ToolchainMissingMessage);

        var vueFiles = files.Where(f => f.Language == Vue).ToList();
        var sent = toolchain.HasVueSfc ? files : files.Where(f => f.Language != Vue).ToList();
        string? vueSfc = null;
        var fragment = sent.Count == 0 ? Empty([]) : RunNode(order, node, toolchain, sent, out vueSfc, ct);
        if (vueFiles.Count == 0 || (toolchain.HasVueSfc && vueSfc is not null)) return fragment;
        if (fragment.Diagnostics.Any(d => d.Code is FrontendTexts.NodeFailedCode or FrontendTexts.NodeProtocolCode or FrontendTexts.NodeTimeoutCode)) return fragment;
        return WithoutVueCompiler(fragment, vueFiles, toolchain.TypeScriptVersion);
    }

    private GraphFragment RunNode(WorkOrder order, string node, Toolchain toolchain, List<ScannedFile> files, out string? vueSfc, CancellationToken ct)
    {
        vueSfc = null;
        var script = Path.GetFullPath(_options.ScriptPath ?? Path.Combine(AppContext.BaseDirectory, "node", "analyze.mjs"));
        var deadlineMs = _options.NodeDeadlineMs > 0 ? _options.NodeDeadlineMs : Defaults.NodeDeadlineMs;
        var graceMs = _options.NodeKillGraceMs >= 0 ? _options.NodeKillGraceMs : Defaults.NodeKillGraceMs;
        // The host pid proves "my parent is the host" to Node. A wrapper or a script shim breaks that, so send it only for a direct binary found on PATH.
        var sendHostPid = _options.NodePath is null && !_locator.NodeIsNamedByVariable && !ToolchainLocator.IsScript(node);
        var result = NodeRunner.Run(node, ["--max-old-space-size=3072", script], order.RepoRoot, Request(order, toolchain, files, _options, deadlineMs, sendHostPid), _options.MaxOutputBytes, ct,
            timeoutMs: (int)Math.Min(int.MaxValue, (long)deadlineMs + graceMs));
        if (result.TimedOut)
            return Failure(FrontendTexts.NodeTimeoutCode, string.Format(System.Globalization.CultureInfo.InvariantCulture, FrontendTexts.NodeTimeoutMessage, ((long)deadlineMs + graceMs) / 1000.0));
        if (result.Overflow)
            return Failure(FrontendTexts.NodeProtocolCode, string.Format(FrontendTexts.NodeProtocolMessage, string.Format(FrontendTexts.OutputTooLargeMessage, _options.MaxOutputBytes)));
        if (result.ExitCode != 0)
            return Failure(FrontendTexts.NodeFailedCode, string.Format(FrontendTexts.NodeFailedMessage, result.ExitCode, FrontendMapper.CleanText(result.StderrTail, 2048, keepEnd: true)));

        var mapped = FrontendMapper.Map(result.Stdout);
        if (mapped.Fragment is null) return Failure(FrontendTexts.NodeProtocolCode, string.Format(FrontendTexts.NodeProtocolMessage, mapped.Error));
        vueSfc = mapped.VueSfc;
        return mapped.Fragment;
    }

    /// <summary>Vue files give file nodes only, because nothing can read their blocks. TypeScript facts stay.</summary>
    private static GraphFragment WithoutVueCompiler(GraphFragment fragment, List<ScannedFile> vueFiles, string typescript)
    {
        var version = $"{FrontendTexts.Version}+ts{typescript}";
        var known = fragment.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var nodes = fragment.Nodes.ToList();
        nodes.AddRange(vueFiles.Where(f => !known.Contains("file::" + f.Path)).Select(f =>
            new Node("file::" + f.Path, NodeKinds.File, Path.GetFileName(f.Path), null, FrontendTexts.Extractor, version,
                new Dictionary<string, string> { ["core.language"] = Vue })));
        var diagnostics = fragment.Diagnostics.Append(Diag(FrontendTexts.VueCompilerMissingCode, FrontendTexts.VueCompilerMissingMessage)).ToList();
        return new GraphFragment(nodes, fragment.Edges, diagnostics);
    }

    private static string Request(WorkOrder order, Toolchain toolchain, List<ScannedFile> files, FrontendOptions options, int deadlineMs, bool sendHostPid)
    {
        using var stream = new MemoryStream();
        using (var w = new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();
            w.WriteNumber("protocol", 1);
            w.WriteString("repoRoot", order.RepoRoot);
            w.WriteString("toolchainDir", toolchain.Dir);
            w.WriteStartArray("files");
            foreach (var f in files)
            {
                w.WriteStartObject();
                w.WriteString("path", f.Path);
                w.WriteString("language", f.Language);
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("limits");
            w.WriteNumber("maxFileBytes", 1024 * 1024);
            w.WriteNumber("maxFiles", 20000);
            w.WriteNumber("maxCalls", 20000);
            w.WriteNumber("maxDiagnosticsPerCode", 200);
            w.WriteNumber("deadlineMs", deadlineMs);
            w.WriteNumber("maxTotalBytes", options.MaxTotalBytes);
            w.WriteNumber("maxAnswerBytes", options.MaxOutputBytes / 4 * 3);
            w.WriteEndObject();
            if (sendHostPid) w.WriteNumber("hostPid", Environment.ProcessId);
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static bool IsFrontend(ScannedFile f) => f.Language is TypeScript or Vue or AngularTemplate;

    private static Diagnostic Diag(string code, string message) => new(code, message, null, FrontendTexts.Extractor);

    private static GraphFragment Failure(string code, string message) => Empty([Diag(code, message)]);

    private static GraphFragment Empty(IReadOnlyList<Diagnostic> diagnostics) => new([], [], diagnostics);
}
