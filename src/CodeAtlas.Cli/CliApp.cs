using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Analyzers.Cobol;
using CodeAtlas.Analyzers.CSharp;
using CodeAtlas.Analyzers.Frontend;
using CodeAtlas.Analyzers.Jcl;
using CodeAtlas.Analyzers.Web;
using CodeAtlas.Core;
using CodeAtlas.Dashboard;
using CodeAtlas.History;
using CodeAtlas.Insights;
using CodeAtlas.Rules;
using CodeAtlas.Isolation;
using CodeAtlas.Linkers;
using CodeAtlas.Mcp;
using CodeAtlas.Scanner;

namespace CodeAtlas.Cli;

/// <summary>The analyzers and linkers <c>scan</c> runs. Internal test seam; the public entry points use <see cref="Default"/>.</summary>
internal sealed record ScanPipeline(IReadOnlyList<IAnalyzer> Analyzers, IReadOnlyList<ILinker> Linkers)
{
    public static ScanPipeline Default => new([new CSharpAnalyzer(), new WebFormsAnalyzer(), new JsHttpAnalyzer(), new FrontendAnalyzer(), new CobolAnalyzer(), new JclAnalyzer()], [new HttpRouteLinker(), new JclLinker()]);
}

public static class CliApp
{
    private const int Ok = 0, Failure = 1, UsageError = 2, Cancelled = 130;
    private const string SnapshotEnvironmentVariable = "CODEATLAS_SNAPSHOT";
    private const string SnapshotsRootEnvironmentVariable = "CODEATLAS_SNAPSHOTS";

    /// <summary>How isolated scans start a worker. Internal seam: under a test host the current process is not the CLI.</summary>
    internal static Func<WorkerLauncher> WorkerLauncherFactory { get; set; } = WorkerLauncher.ForCurrentProcess;

    public static Task<int> RunAsync(string[] args, TextReader stdin, TextWriter stdout, TextWriter stderr, CancellationToken ct,
        IReadOnlyDictionary<string, string?>? environment = null) =>
        RunCoreAsync(args, new TextReaderStream(stdin), new TextWriterStream(stdout), stdout, stderr, ct, environment, null);

    internal static Task<int> RunAsync(string[] args, TextReader stdin, TextWriter stdout, TextWriter stderr, ScanPipeline pipeline, CancellationToken ct) =>
        RunCoreAsync(args, new TextReaderStream(stdin), new TextWriterStream(stdout), stdout, stderr, ct, null, pipeline);

    public static Task<int> RunAsync(string[] args, Stream stdin, Stream stdout, TextWriter stderr, CancellationToken ct,
        IReadOnlyDictionary<string, string?>? environment = null)
    {
        var text = new StreamWriter(stdout, new System.Text.UTF8Encoding(false), 1024, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        return RunCoreAsync(args, stdin, stdout, text, stderr, ct, environment, null);
    }

    private static async Task<int> RunCoreAsync(string[] args, Stream stdin, Stream stdoutStream, TextWriter stdout, TextWriter stderr,
        CancellationToken ct, IReadOnlyDictionary<string, string?>? environment, ScanPipeline? pipeline)
    {
        if (ct.IsCancellationRequested) return Cancelled;
        if (args.Length == 0)
        {
            stderr.WriteLine(CliTexts.Usage);
            return UsageError;
        }

        if (args[0] == WorkerLauncher.WorkerArgument)
            return args.Length == 2 ? WorkerMain(args[1], stdin, stdoutStream, stderr, ct) : UsageError;

        var command = args[0];
        if (command is not ("scan" or "search" or "callers" or "callees" or "diff" or "impact" or "insights" or "audit" or "health" or "graph" or "mcp"))
        {
            stderr.WriteLine(CliTexts.UnknownCommand(command));
            stderr.WriteLine(CliTexts.Usage);
            return UsageError;
        }

        if (command == "diff")
        {
            if (!TryParseDiff(args[1..], stderr, out var a, out var b, out var ignoreMoves)) return UsageError;
            return Diff(a, b, ignoreMoves, stdout, stderr);
        }

        if (command == "impact")
        {
            if (!TryParseImpact(args[1..], stderr, out var impactArgs)) return UsageError;
            return Impact(impactArgs!, stdout, stderr);
        }

        if (command == "insights")
        {
            if (!TryParseInsights(args[1..], stderr, out var snapshotDir, out var configPath, out var historyConfigPath, out var repoPath, out var outFile)) return UsageError;
            return Insights(snapshotDir, configPath, historyConfigPath, repoPath, outFile, stdout, stderr);
        }

        if (command == "audit")
        {
            if (!TryParseAudit(args[1..], stderr, out var auditArgs)) return UsageError;
            return Audit(auditArgs!, stdout, stderr);
        }

        if (command == "health")
        {
            if (!TryParseHealth(args[1..], stderr, out var healthArgs)) return UsageError;
            return Health(healthArgs!, stdout, stderr);
        }

        if (command == "graph")
        {
            if (!TryParseGraph(args[1..], stderr, out var graphArgs)) return UsageError;
            return Graph(graphArgs!, stdout, stderr);
        }

        var positionalName = command switch { "scan" => "<repo>", "mcp" => null, "search" => "<text>", _ => "<symbol>" };
        var scanOptions = ScanFlags.Default;
        var rest = args[1..];
        if (command == "scan" && !TryParseScanFlags(ref rest, stderr, out scanOptions)) return UsageError;
        var optionName = command == "scan" ? "--out" : "--snapshot";
        var root = Lookup(environment, SnapshotsRootEnvironmentVariable);
        Func<string?, string?> fallback = command switch
        {
            "mcp" => _ => Lookup(environment, SnapshotEnvironmentVariable) ?? root,
            "scan" when scanOptions.PreScan => _ => "",
            "scan" => repo => root is not null && repo is not null && RepositoryFolderName(repo) is { } name ? Path.Combine(root, name) : null,
            _ => _ => null,
        };
        if (!TryParse(rest, command, positionalName, optionName, fallback, stderr, out var positional, out var option, "dir"))
            return UsageError;

        try
        {
            return command switch
            {
                "scan" => Scan(positional!, option, ResolvePipeline(pipeline, scanOptions), scanOptions, name => Lookup(environment, name), stdout, stderr, ct),
                "mcp" => await Mcp(option, stdin, stdoutStream, ct),
                _ => Query(command, positional!, option, stdout, stderr),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return Cancelled;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            stderr.WriteLine(CliTexts.ScanFailed(e.Message));
            return Failure;
        }
    }

    private sealed record ScanFlags(bool InProcess, int DeadlineSeconds, IReadOnlyList<string> References, IReadOnlyList<ScanRoot> Roots, bool PreScan, int? IoThreads = null)
    {
        public static ScanFlags Default { get; } = new(false, DefaultDeadlineSeconds, [], [], false);
    }

    private const int DefaultDeadlineSeconds = 300, MaxDeadlineSeconds = 86400;

    private static int WorkerMain(string analyzerId, Stream stdin, Stream stdout, TextWriter stderr, CancellationToken ct) =>
        WorkerHost.Run(analyzerId, ScanPipeline.Default.Analyzers, stdin, stdout, stderr, ct);

    /// <summary>The internal test seam keeps its analyzers as given. The default pipeline runs each analyzer in a worker process unless <c>--in-process</c>.</summary>
    private static ScanPipeline ResolvePipeline(ScanPipeline? seam, ScanFlags flags)
    {
        if (seam is not null) return seam;
        var pipeline = ScanPipeline.Default;
        if (flags.InProcess) return pipeline;
        var launcher = WorkerLauncherFactory();
        var options = new IsolationOptions(TimeSpan.FromSeconds(flags.DeadlineSeconds));
        return pipeline with { Analyzers = pipeline.Analyzers.Select(a => (IAnalyzer)new ProcessAnalyzer(a, launcher, options)).ToList() };
    }

    private static bool TryParseScanFlags(ref string[] rest, TextWriter stderr, out ScanFlags flags)
    {
        flags = ScanFlags.Default;
        var inProcess = false;
        var deadlineGiven = false;
        var deadline = DefaultDeadlineSeconds;
        List<string> references = [];
        List<ScanRoot> roots = [];
        var preScan = false;
        int? ioThreads = null;
        List<string> remaining = [];
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == CliTexts.InProcessOption) inProcess = true;
            else if (rest[i] == CliTexts.PreScanOption) preScan = true;
            else if (rest[i] == CliTexts.IoThreadsOption)
            {
                if (i + 1 >= rest.Length) { stderr.WriteLine(CliTexts.MissingArgument("scan", CliTexts.IoThreadsOption + " <n>")); return false; }
                var text = rest[++i];
                if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) || n < 1 || n > RepositoryScanner.MaxConcurrencyLimit)
                {
                    stderr.WriteLine(CliTexts.InvalidIoThreads(text, RepositoryScanner.MaxConcurrencyLimit));
                    return false;
                }
                ioThreads = n;
            }
            else if (rest[i] == CliTexts.RootOption)
            {
                if (i + 1 >= rest.Length) { stderr.WriteLine(CliTexts.MissingArgument("scan", CliTexts.RootOption + " [<name>=]<dir>")); return false; }
                if (!TryParseRoot(rest[++i], roots, out var root, out var problem)) { stderr.WriteLine(problem); return false; }
                roots.Add(root);
            }
            else if (rest[i] == CliTexts.ReferencesOption)
            {
                if (i + 1 >= rest.Length) { stderr.WriteLine(CliTexts.MissingArgument("scan", CliTexts.ReferencesOption + " <dir>")); return false; }
                var path = Path.GetFullPath(rest[++i]);
                if (!Directory.Exists(path) && !File.Exists(path)) { stderr.WriteLine(CliTexts.ReferencesNotFound(rest[i])); return false; }
                references.Add(path);
            }
            else if (rest[i] == CliTexts.DeadlineOption)
            {
                if (i + 1 >= rest.Length) { stderr.WriteLine(CliTexts.MissingArgument("scan", CliTexts.DeadlineOption + " <seconds>")); return false; }
                var text = rest[++i];
                deadlineGiven = true;
                if (!int.TryParse(text, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out deadline)
                    || deadline is < 1 or > MaxDeadlineSeconds)
                {
                    stderr.WriteLine(CliTexts.InvalidDeadline(text, MaxDeadlineSeconds));
                    return false;
                }
            }
            else remaining.Add(rest[i]);
        }
        if (inProcess && deadlineGiven) { stderr.WriteLine(CliTexts.DeadlineWithInProcess); return false; }
        rest = remaining.ToArray();
        flags = new ScanFlags(inProcess, deadline, references, roots, preScan, ioThreads);
        return true;
    }

    /// <summary><c>name=dir</c>, or just <c>dir</c> when the folder name is a valid root name. The directory is made absolute here.</summary>
    private static bool TryParseRoot(string text, IReadOnlyList<ScanRoot> given, out ScanRoot root, out string problem)
    {
        root = null!;
        problem = "";
        var eq = text.IndexOf('=');
        string? name = null;
        var path = text;
        if (eq > 0 && ScanRoot.IsValidName(text[..eq])) (name, path) = (text[..eq], text[(eq + 1)..]);
        if (path.Length == 0) { problem = CliTexts.RootNeedsPath; return false; }
        var full = Path.GetFullPath(path);
        name ??= Path.GetFileName(Path.TrimEndingDirectorySeparator(full));
        if (!ScanRoot.IsValidName(name)) { problem = CliTexts.RootNameInvalid(text); return false; }
        if (given.Any(r => string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase))) { problem = CliTexts.RootNameDuplicate(name); return false; }
        root = new ScanRoot(name, full);
        return true;
    }

    private static string? Lookup(IReadOnlyDictionary<string, string?>? environment, string name)
    {
        var value = environment is null ? Environment.GetEnvironmentVariable(name) : environment.GetValueOrDefault(name);
        return string.IsNullOrEmpty(value) ? null : value;
    }

    private static string? RepositoryFolderName(string repo)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repo)));
        return string.IsNullOrEmpty(name) ? null : name;
    }

    private static bool TryParse(string[] rest, string command, string? positionalName, string optionName, Func<string?, string?> optionFallback, TextWriter stderr,
        out string? positional, out string option, string optionValueName = "dir")
    {
        positional = null;
        option = "";
        string? optionValue = null;
        for (var i = 0; i < rest.Length; i++)
        {
            if (rest[i] == optionName)
            {
                if (i + 1 >= rest.Length) { stderr.WriteLine(CliTexts.MissingArgument(command, $"{optionName} <{optionValueName}>")); return false; }
                optionValue = rest[++i];
            }
            else if (IsOption(rest[i])) { stderr.WriteLine(CliTexts.UnknownOption(command, rest[i])); return false; }
            else if (positional is null && positionalName is not null) positional = rest[i];
            else { stderr.WriteLine(CliTexts.UnknownOption(command, rest[i])); return false; }
        }
        if (positionalName is not null && positional is null) { stderr.WriteLine(CliTexts.MissingArgument(command, positionalName)); return false; }
        optionValue ??= optionFallback(positional);
        if (optionValue is null) { stderr.WriteLine(CliTexts.MissingArgument(command, $"{optionName} <{optionValueName}>")); return false; }
        option = optionValue;
        return true;
    }

    private static bool IsOption(string token) => token.Length > 1 && token[0] == '-';

    private static bool TryParseDiff(string[] rest, TextWriter stderr, out string a, out string b, out bool ignoreMoves)
    {
        const string command = "diff";
        a = b = "";
        ignoreMoves = false;
        List<string> positionals = [];
        foreach (var arg in rest)
        {
            if (arg == CliTexts.IgnoreMovesOption) ignoreMoves = true;
            else if (IsOption(arg) || positionals.Count == 2) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else positionals.Add(arg);
        }
        if (positionals.Count < 2) { stderr.WriteLine(CliTexts.DiffNeedsTwoSnapshots(command)); return false; }
        (a, b) = (positionals[0], positionals[1]);
        return true;
    }

    private static int Diff(string pathA, string pathB, bool ignoreMoves, TextWriter stdout, TextWriter stderr)
    {
        Graph before, after;
        var current = pathA;
        try
        {
            before = SnapshotReader.Read(current).Graph;
            current = pathB;
            after = SnapshotReader.Read(current).Graph;
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(current, e.Message));
            return Failure;
        }

        var d = SnapshotDiff.Compare(before, after);
        if (d.IsEmpty(ignoreMoves)) return Ok;
        foreach (var id in d.AddedNodes) stdout.WriteLine($"+ node {id}");
        foreach (var id in d.RemovedNodes) stdout.WriteLine($"- node {id}");
        foreach (var c in d.ChangedNodes) stdout.WriteLine($"~ node {c.Id} {string.Join(',', c.Fields)}");
        if (!ignoreMoves) foreach (var id in d.MovedNodes) stdout.WriteLine($"> node {id}");
        foreach (var e in d.AddedEdges) stdout.WriteLine($"+ edge {e.From} {e.Kind} {e.To}");
        foreach (var e in d.RemovedEdges) stdout.WriteLine($"- edge {e.From} {e.Kind} {e.To}");
        if (!ignoreMoves) foreach (var e in d.MovedEdges) stdout.WriteLine($"> edge {e.From} {e.Kind} {e.To}");
        foreach (var x in d.AddedDiagnostics) stdout.WriteLine($"+ diag {x}");
        foreach (var x in d.RemovedDiagnostics) stdout.WriteLine($"- diag {x}");
        return Failure;
    }

    private static int Scan(string repo, string outDir, ScanPipeline pipeline, ScanFlags flags, Func<string, string?> environment,
        TextWriter stdout, TextWriter stderr, CancellationToken ct)
    {
        var referencePaths = flags.References;
        if (!Directory.Exists(repo))
        {
            stderr.WriteLine(CliTexts.RepositoryNotFound(repo));
            return Failure;
        }

        RepoConfig? config;
        try
        {
            config = RepoConfig.Load(repo);
        }
        catch (RepoConfigException e)
        {
            stderr.WriteLine(CliTexts.ConfigInvalid(e.Code, e.Message));
            return UsageError;
        }

        if (flags.Roots.Count > 0)
        {
            var configured = config?.Roots ?? [];
            if (flags.Roots.FirstOrDefault(r => configured.Any(c => string.Equals(c.Name, r.Name, StringComparison.OrdinalIgnoreCase))) is { } clash)
            {
                stderr.WriteLine(CliTexts.RootNameDuplicate(clash.Name));
                return UsageError;
            }
            config = (config ?? new RepoConfig([], new Dictionary<string, string>())) with { ScanRoots = [.. configured, .. flags.Roots] };
        }
        // A missing root stops the scan: a share that is down must not give a snapshot that silently lacks its files.
        if (config?.Roots.FirstOrDefault(r => !Directory.Exists(r.Path)) is { } missing)
        {
            stderr.WriteLine(CliTexts.RootNotFound(missing.Name));
            return Failure;
        }

        var settings = AnalyzerSettings.Resolve(config, pipeline.Analyzers);
        if (settings.Problems.Count > 0)
        {
            foreach (var problem in settings.Problems) stderr.WriteLine(CliTexts.ConfigInvalid(RepoConfig.CodeAnalyzerRejected, problem));
            return UsageError;
        }

        var scan = RepositoryScanner.Scan(repo, new ScanOptions(Config: config, ComputeHashes: !flags.PreScan, MaxConcurrency: flags.IoThreads), ct);
        var order = new WorkOrder(Path.GetFullPath(repo), scan.Files, scan.Projects, scan.DiskPaths,
            Roots: scan.Roots.Count > 0 ? scan.Roots : null);
        if (flags.PreScan)
        {
            var workers = pipeline.Analyzers.Count(a => a is ProcessAnalyzer && a.CanAnalyze(settings.OrderFor(a, order)));
            foreach (var line in CliTexts.PreScanLines(PreScanReport.Create(repo, scan, workers))) stdout.WriteLine(line);
            return Ok;
        }
        if (scan.IgnoredLinks.Count > 0) stderr.WriteLine(CliTexts.IgnoredLinks(scan.IgnoredLinks.Count));

        var references = ReferenceResolver.Resolve(scan.Projects, referencePaths, environment);
        foreach (var note in references.Notes) stderr.WriteLine(note);
        order = order with { References = references.Set };

        var builder = new GraphBuilder();
        builder.Add(new GraphFragment([], [], scan.Diagnostics));
        builder.Add(new GraphFragment([], [], settings.UnknownIds.Select(id => new Diagnostic(CliTexts.UnknownAnalyzerCode, CliTexts.UnknownAnalyzer(id), null, CliTexts.Extractor)).ToList()));
        var versions = new SortedDictionary<string, string>(StringComparer.Ordinal) { [CliTexts.ScannerKey] = CliTexts.ScannerVersion };
        foreach (var (analyzer, analyzerOrder) in pipeline.Analyzers.Select(a => (a, settings.OrderFor(a, order))).Where(x => x.a.CanAnalyze(x.Item2)))
        {
            builder.Add(analyzer.Analyze(analyzerOrder, ct));
            versions[analyzer.Id] = analyzer.Version;
        }

        var (merged, analyzerConflicts) = builder.BuildLenient();
        var (linked, linkerConflicts) = LinkerRunner.Run(merged, pipeline.Linkers, ct);
        var conflicted = analyzerConflicts.Union(linkerConflicts).Order(StringComparer.Ordinal).ToList();
        foreach (var linker in pipeline.Linkers)
        {
            // http-routes is always recorded, so old snapshot IDs keep their value. A later linker is recorded only when it adds output.
            var extractor = "link:" + linker.Id;
            var contributed = linked.Nodes.Any(n => n.Extractor == extractor)
                || linked.Edges.Any(e => e.Extractor == extractor)
                || linked.Diagnostics.Any(d => d.Extractor == extractor);
            if (linker.Id == "http-routes" || contributed) versions[CliTexts.LinkerKeyPrefix + linker.Id] = linker.Version;
        }

        var (graph, notes) = GraphRepair.Repair(linked);
        var repairs = RepairDiagnostics(conflicted, notes);
        if (repairs.Count > 0)
        {
            var b = new GraphBuilder();
            b.Add(new GraphFragment(graph.Nodes, graph.Edges, graph.Diagnostics.Concat(repairs).ToList()));
            graph = b.Build();
        }

        var issues = SchemaValidator.Validate(graph);
        if (issues.Count > 0)
        {
            foreach (var issue in issues) stderr.WriteLine(CliTexts.SchemaIssue(issue.Code, issue.Subject, issue.Message));
            return Failure;
        }
        var repaired = conflicted.Count + notes.Count;
        if (repaired > 0) stderr.WriteLine(CliTexts.Repaired(repaired));

        var configHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OptionsText(settings.ApplyTo(config)) + references.HashText)));
        var id = SnapshotWriter.Write(graph, new SnapshotInputs(versions, configHash, null), outDir);

        stderr.WriteLine(CliTexts.ScanSummary(scan.Files.Count, scan.Projects.Count, graph.Nodes.Count, graph.Edges.Count, graph.Diagnostics.Count));
        stdout.WriteLine(id.ToString());
        return Ok;
    }

    /// <summary>The text behind the config hash. Unchanged for no config or an empty one, so existing snapshot IDs stay the same.</summary>
    private static string OptionsText(RepoConfig? config) =>
        config is null || config.IsEmpty ? CliTexts.CanonicalOptions : CliTexts.CanonicalOptions + ";config=" + config.Canonical();

    private const int MaxRepairDiagnostics = 100;

    /// <summary>Analyzer and linker defects become diagnostics: four categories, each capped, each with one "-more" diagnostic past the cap.</summary>
    private static List<Diagnostic> RepairDiagnostics(IReadOnlyList<string> conflicted, IReadOnlyList<RepairNote> notes)
    {
        var result = new List<Diagnostic>();
        void Category(string code, string moreCode, IReadOnlyList<string> messages)
        {
            result.AddRange(messages.Take(MaxRepairDiagnostics).Select(m => new Diagnostic(code, m, null, CliTexts.Extractor)));
            if (messages.Count > MaxRepairDiagnostics)
                result.Add(new Diagnostic(moreCode, CliTexts.RepairsMore(messages.Count - MaxRepairDiagnostics), null, CliTexts.Extractor));
        }

        IReadOnlyList<string> Of(string kind) => notes.Where(n => n.Kind == kind).Select(n => CliTexts.RepairNoteMessage(n.Code, n.Subject, n.Message)).ToList();
        Category(CliTexts.DanglingEdgeCode, CliTexts.DanglingEdgeMoreCode, notes.Where(n => n.Kind == "dangling-edge").Select(n => CliTexts.DanglingEdgeDropped(n.Subject, n.Message)).ToList());
        Category(CliTexts.ElementDroppedCode, CliTexts.ElementDroppedMoreCode, Of("element-dropped"));
        Category(CliTexts.ElementRepairedCode, CliTexts.ElementRepairedMoreCode, Of("element-repaired"));
        Category(CliTexts.NodeConflictCode, CliTexts.NodeConflictMoreCode, conflicted.Select(CliTexts.NodeConflict).ToList());
        return result;
    }

    private static int Query(string command, string text, string snapshotDir, TextWriter stdout, TextWriter stderr)
    {
        IGraphQuery query;
        try
        {
            query = new InMemoryGraphQuery(SnapshotReader.Read(snapshotDir).Graph);
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(snapshotDir, e.Message));
            return Failure;
        }

        if (command == "search")
        {
            var hits = query.Search(text);
            if (hits.Count == 0)
            {
                stderr.WriteLine(CliTexts.NoSearchResults(text));
                return Failure;
            }
            foreach (var n in hits) stdout.WriteLine(n.Id);
            return Ok;
        }

        var matches = SymbolResolver.Resolve(query, text);
        if (matches.Count == 0)
        {
            stderr.WriteLine(CliTexts.NoSymbolFound(text));
            return Failure;
        }
        if (matches.Count > 1)
        {
            stderr.WriteLine(CliTexts.Ambiguous(text, matches.Count));
            foreach (var n in matches) stdout.WriteLine(n.Id);
            return UsageError;
        }

        var id = matches[0].Id;
        var callers = command == "callers";
        var lines = (callers ? query.Callers(id) : query.Callees(id))
            .Select(e => (Other: callers ? e.From : e.To, e.Confidence, e.Span))
            .OrderBy(x => x.Other, StringComparer.Ordinal)
            .ThenBy(x => x.Span?.FilePath, StringComparer.Ordinal)
            .ThenBy(x => x.Span?.StartLine)
            .Select(x => $"{x.Confidence}\t{x.Other}\t{(x.Span is null ? CliTexts.NoLocation : $"{x.Span.FilePath}:{x.Span.StartLine}")}")
            .Distinct(StringComparer.Ordinal);
        foreach (var line in lines) stdout.WriteLine(line);
        return Ok;
    }

    private static bool TryParseInsights(string[] rest, TextWriter stderr, out string snapshot, out string? config,
        out string? historyConfig, out string? repo, out string? outFile)
    {
        const string command = "insights";
        snapshot = "";
        config = null;
        historyConfig = null;
        repo = null;
        outFile = null;
        string? snapshotValue = null;
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg is "--config" or "--history-config" or "--repo" or "--out")
            {
                if (i + 1 >= rest.Length)
                {
                    var valueName = arg switch
                    {
                        "--config" or "--history-config" => "<file>",
                        "--repo" => "<dir>",
                        _ => "<file>",
                    };
                    stderr.WriteLine(CliTexts.MissingArgument(command, $"{arg} {valueName}"));
                    return false;
                }
                var value = rest[++i];
                switch (arg)
                {
                    case "--config":
                        if (config is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        config = value;
                        break;
                    case "--history-config":
                        if (historyConfig is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        historyConfig = value;
                        break;
                    case "--repo":
                        if (repo is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        repo = value;
                        break;
                    case "--out":
                        if (outFile is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        outFile = value;
                        break;
                }
            }
            else if (IsOption(arg)) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else if (snapshotValue is null) snapshotValue = arg;
            else { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
        }
        if (snapshotValue is null) { stderr.WriteLine(CliTexts.MissingArgument(command, "<snapshot>")); return false; }
        if (historyConfig is not null && repo is null)
        {
            stderr.WriteLine(CliTexts.HistoryConfigRequiresRepo);
            return false;
        }
        snapshot = snapshotValue;
        return true;
    }

    private static int Insights(string snapshotDir, string? configPath, string? historyConfigPath, string? repoPath,
        string? outFile, TextWriter stdout, TextWriter stderr)
    {
        AnalysisConfig? config = null;
        if (configPath is not null)
        {
            try
            {
                config = AnalysisConfig.Load(configPath);
            }
            catch (AnalysisConfigException e)
            {
                stderr.WriteLine(CliTexts.InsightConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }

        HistoryConfig? historyConfig = null;
        if (historyConfigPath is not null)
        {
            try
            {
                historyConfig = HistoryConfig.Load(historyConfigPath);
            }
            catch (HistoryConfigException e)
            {
                stderr.WriteLine(CliTexts.HistoryConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }

        Graph graph;
        SnapshotManifest manifest;
        try
        {
            (graph, manifest) = SnapshotReader.Read(snapshotDir);
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(snapshotDir, e.Message));
            return Failure;
        }

        var builder = new InsightBuilder(config);
        var insight = repoPath is null
            ? builder.Build(graph, manifest)
            : builder.Build(graph, manifest, new GitHistoryReader().Read(repoPath, historyConfig ?? HistoryConfig.Empty));
        var json = InsightJson.Render(insight);
        if (outFile is null)
        {
            stdout.Write(json);
            return Ok;
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(outFile));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(outFile, json, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            stderr.WriteLine(CliTexts.OutputNotWritable(outFile, e.Message));
            return Failure;
        }

        stdout.WriteLine(outFile);
        return Ok;
    }

    private sealed record AuditArguments(
        string Snapshot,
        string? Config,
        string? Rules,
        string? Baseline,
        string Format,
        string? Out,
        FindingSeverity? FailOn);

    private sealed record GraphArguments(string Snapshot, string? Config, string? Rules, string? Baseline, string Out, string? BaseSnapshot, string? HealthConfig);
    private sealed record HealthArguments(string Snapshot, string? Config, string? Rules, string? Baseline, string? HealthConfig, string? Out);

    private sealed record ImpactArguments(string BaseSnapshot, string HeadSnapshot, string? Config, int MaxDepth, int MaxNodes, int MaxGaps, string? Out);

    private static bool TryParseImpact(string[] rest, TextWriter stderr, out ImpactArguments? arguments)
    {
        const string command = "impact";
        arguments = null;
        string? baseSnapshot = null, headSnapshot = null, config = null, outFile = null;
        var maxDepth = ChangeImpactOptions.DefaultMaxDepth;
        var maxNodes = ChangeImpactOptions.DefaultMaxNodes;
        var maxGaps = ChangeImpactOptions.DefaultMaxGaps;
        var seenDepth = false;
        var seenNodes = false;
        var seenGaps = false;
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg is "--config" or "--max-depth" or "--max-nodes" or "--max-gaps" or "--out")
            {
                if (i + 1 >= rest.Length)
                {
                    stderr.WriteLine(CliTexts.MissingArgument(command, $"{arg} <value>"));
                    return false;
                }
                var value = rest[++i];
                switch (arg)
                {
                    case "--config":
                        if (config is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        config = value;
                        break;
                    case "--out":
                        if (outFile is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        outFile = value;
                        break;
                    case "--max-depth":
                        if (seenDepth) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        if (!TryParseBounded(value, 0, ChangeImpactOptions.MaxDepthLimit, out maxDepth)) { stderr.WriteLine(CliTexts.ImpactInvalidInteger(arg, value, 0, ChangeImpactOptions.MaxDepthLimit)); return false; }
                        seenDepth = true;
                        break;
                    case "--max-nodes":
                        if (seenNodes) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        if (!TryParseBounded(value, 1, ChangeImpactOptions.MaxNodesLimit, out maxNodes)) { stderr.WriteLine(CliTexts.ImpactInvalidInteger(arg, value, 1, ChangeImpactOptions.MaxNodesLimit)); return false; }
                        seenNodes = true;
                        break;
                    case "--max-gaps":
                        if (seenGaps) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        if (!TryParseBounded(value, 0, ChangeImpactOptions.MaxGapsLimit, out maxGaps)) { stderr.WriteLine(CliTexts.ImpactInvalidInteger(arg, value, 0, ChangeImpactOptions.MaxGapsLimit)); return false; }
                        seenGaps = true;
                        break;
                }
            }
            else if (IsOption(arg)) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else if (baseSnapshot is null) baseSnapshot = arg;
            else if (headSnapshot is null) headSnapshot = arg;
            else { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
        }
        if (baseSnapshot is null || headSnapshot is null) { stderr.WriteLine(CliTexts.ImpactNeedsTwoSnapshots); return false; }
        arguments = new ImpactArguments(baseSnapshot, headSnapshot, config, maxDepth, maxNodes, maxGaps, outFile);
        return true;
    }

    private static bool TryParseBounded(string value, int min, int max, out int number) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number) && number >= min && number <= max;

    private static int Impact(ImpactArguments args, TextWriter stdout, TextWriter stderr)
    {
        AnalysisConfig? analysis = null;
        if (args.Config is not null)
        {
            try { analysis = AnalysisConfig.Load(args.Config); }
            catch (AnalysisConfigException e)
            {
                stderr.WriteLine(CliTexts.InsightConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }

        Graph baseGraph, headGraph;
        SnapshotManifest baseManifest, headManifest;
        try
        {
            (baseGraph, baseManifest) = SnapshotReader.Read(args.BaseSnapshot);
            (headGraph, headManifest) = SnapshotReader.Read(args.HeadSnapshot);
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            var path = e.Message.Contains(args.HeadSnapshot, StringComparison.Ordinal) ? args.HeadSnapshot : args.BaseSnapshot;
            stderr.WriteLine(CliTexts.SnapshotUnreadable(path, e.Message));
            return Failure;
        }

        var baseInsight = new InsightBuilder(analysis).Build(baseGraph, baseManifest);
        var headInsight = new InsightBuilder(analysis).Build(headGraph, headManifest);
        var options = new ChangeImpactOptions(args.MaxDepth, args.MaxNodes, args.MaxGaps);
        var report = ChangeImpactAnalyzer.Analyze(baseGraph, baseManifest, headGraph, headManifest, headInsight, baseInsight, options);
        var json = ChangeImpactJson.Render(report);
        if (args.Out is null)
        {
            stdout.Write(json);
            return Ok;
        }

        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(args.Out));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(args.Out, json, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            stderr.WriteLine(CliTexts.OutputNotWritable(args.Out, e.Message));
            return Failure;
        }
        stdout.WriteLine(args.Out);
        return Ok;
    }

    private static bool TryParseAudit(string[] rest, TextWriter stderr, out AuditArguments? arguments)
    {
        const string command = "audit";
        arguments = null;
        string? snapshot = null, config = null, rules = null, baseline = null, format = null, outFile = null, failOn = null;
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg is "--config" or "--rules" or "--baseline" or "--format" or "--out" or "--fail-on")
            {
                if (i + 1 >= rest.Length)
                {
                    var valueName = arg switch
                    {
                        "--format" => "<json|sarif>",
                        "--fail-on" => "<error|warning|note|never>",
                        _ => "<file>",
                    };
                    stderr.WriteLine(CliTexts.MissingArgument(command, $"{arg} {valueName}"));
                    return false;
                }
                var value = rest[++i];
                switch (arg)
                {
                    case "--config":
                        if (config is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        config = value;
                        break;
                    case "--rules":
                        if (rules is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        rules = value;
                        break;
                    case "--baseline":
                        if (baseline is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        baseline = value;
                        break;
                    case "--format":
                        if (format is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        format = value;
                        break;
                    case "--out":
                        if (outFile is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        outFile = value;
                        break;
                    case "--fail-on":
                        if (failOn is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        failOn = value;
                        break;
                }
            }
            else if (IsOption(arg)) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else if (snapshot is null) snapshot = arg;
            else { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
        }
        if (snapshot is null) { stderr.WriteLine(CliTexts.MissingArgument(command, "<snapshot>")); return false; }
        format ??= "json";
        if (format is not ("json" or "sarif"))
        {
            stderr.WriteLine(CliTexts.InvalidAuditFormat(format));
            return false;
        }
        failOn ??= "warning";
        FindingSeverity? threshold;
        if (failOn == "never") threshold = null;
        else if (failOn == "note") threshold = FindingSeverity.Note;
        else if (failOn == "warning") threshold = FindingSeverity.Warning;
        else if (failOn == "error") threshold = FindingSeverity.Error;
        else
        {
            stderr.WriteLine(CliTexts.InvalidAuditFailOn(failOn));
            return false;
        }
        arguments = new AuditArguments(snapshot, config, rules, baseline, format, outFile, threshold);
        return true;
    }

    private static int Audit(AuditArguments args, TextWriter stdout, TextWriter stderr)
    {
        AnalysisConfig? analysis = null;
        if (args.Config is not null)
        {
            try
            {
                analysis = AnalysisConfig.Load(args.Config);
            }
            catch (AnalysisConfigException e)
            {
                stderr.WriteLine(CliTexts.InsightConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }

        RulesConfig rules;
        try
        {
            rules = args.Rules is null ? RulesConfig.Empty : RulesConfig.Load(args.Rules);
        }
        catch (RulesConfigException e)
        {
            stderr.WriteLine(CliTexts.RulesConfigInvalid(e.Code, e.Message));
            return UsageError;
        }

        Baseline baseline;
        try
        {
            baseline = args.Baseline is null ? Baseline.Empty : Baseline.Load(args.Baseline);
        }
        catch (BaselineException e)
        {
            stderr.WriteLine(CliTexts.BaselineInvalid(e.Code, e.Message));
            return UsageError;
        }

        Graph graph;
        SnapshotManifest manifest;
        try
        {
            (graph, manifest) = SnapshotReader.Read(args.Snapshot);
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(args.Snapshot, e.Message));
            return Failure;
        }

        var insight = new InsightBuilder(analysis).Build(graph, manifest);
        var result = new RuleEngine().Analyze(insight, rules, baseline);
        var output = args.Format == "sarif" ? result.ToSarif() : result.ToJson();
        if (args.Out is null)
        {
            stdout.Write(output);
        }
        else
        {
            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(args.Out));
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(args.Out, output, new UTF8Encoding(false));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                stderr.WriteLine(CliTexts.OutputNotWritable(args.Out, e.Message));
                return Failure;
            }
            stdout.WriteLine(args.Out);
        }

        if (args.FailOn is { } threshold && result.Findings.Any(f => f.Severity >= threshold)) return Failure;
        return Ok;
    }

    private static bool TryParseHealth(string[] rest, TextWriter stderr, out HealthArguments? arguments)
    {
        const string command = "health";
        arguments = null;
        string? snapshot = null, config = null, rules = null, baseline = null, healthConfig = null, outFile = null;
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg is "--config" or "--rules" or "--baseline" or "--health-config" or "--out")
            {
                if (i + 1 >= rest.Length)
                {
                    stderr.WriteLine(CliTexts.MissingArgument(command, $"{arg} <file>"));
                    return false;
                }
                var value = rest[++i];
                switch (arg)
                {
                    case "--config":
                        if (config is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        config = value;
                        break;
                    case "--rules":
                        if (rules is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        rules = value;
                        break;
                    case "--baseline":
                        if (baseline is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        baseline = value;
                        break;
                    case "--health-config":
                        if (healthConfig is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        healthConfig = value;
                        break;
                    case "--out":
                        if (outFile is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        outFile = value;
                        break;
                }
            }
            else if (IsOption(arg)) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else if (snapshot is null) snapshot = arg;
            else { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
        }
        if (snapshot is null) { stderr.WriteLine(CliTexts.MissingArgument(command, "<snapshot>")); return false; }
        arguments = new HealthArguments(snapshot, config, rules, baseline, healthConfig, outFile);
        return true;
    }

    private static int Health(HealthArguments args, TextWriter stdout, TextWriter stderr)
    {
        AnalysisConfig? analysis = null;
        if (args.Config is not null)
        {
            try { analysis = AnalysisConfig.Load(args.Config); }
            catch (AnalysisConfigException e)
            {
                stderr.WriteLine(CliTexts.InsightConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }
        RulesConfig rules;
        try { rules = args.Rules is null ? RulesConfig.Empty : RulesConfig.Load(args.Rules); }
        catch (RulesConfigException e)
        {
            stderr.WriteLine(CliTexts.RulesConfigInvalid(e.Code, e.Message));
            return UsageError;
        }
        Baseline baseline;
        try { baseline = args.Baseline is null ? Baseline.Empty : Baseline.Load(args.Baseline); }
        catch (BaselineException e)
        {
            stderr.WriteLine(CliTexts.BaselineInvalid(e.Code, e.Message));
            return UsageError;
        }
        HealthConfig healthConfig;
        try { healthConfig = args.HealthConfig is null ? HealthConfig.Empty : HealthConfig.Load(args.HealthConfig); }
        catch (HealthConfigException e)
        {
            stderr.WriteLine(CliTexts.HealthConfigInvalid(e.Code, e.Message));
            return UsageError;
        }
        Graph graph;
        SnapshotManifest manifest;
        try { (graph, manifest) = SnapshotReader.Read(args.Snapshot); }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(args.Snapshot, e.Message));
            return Failure;
        }
        var insight = new InsightBuilder(analysis).Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight, rules, baseline);
        var health = HealthEvaluator.Evaluate(audit, healthConfig);
        var json = health.ToJson();
        if (args.Out is null)
        {
            stdout.Write(json);
            return Ok;
        }
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(args.Out));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(args.Out, json, new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            stderr.WriteLine(CliTexts.OutputNotWritable(args.Out, e.Message));
            return Failure;
        }
        stdout.WriteLine(args.Out);
        return Ok;
    }

    private static bool TryParseGraph(string[] rest, TextWriter stderr, out GraphArguments? arguments)
    {
        const string command = "graph";
        arguments = null;
        string? snapshot = null, config = null, rules = null, baseline = null, outFile = null, baseSnapshot = null, healthConfig = null;
        for (var i = 0; i < rest.Length; i++)
        {
            var arg = rest[i];
            if (arg is "--config" or "--rules" or "--baseline" or "--out" or "--base" or "--health-config")
            {
                if (i + 1 >= rest.Length)
                {
                    stderr.WriteLine(CliTexts.MissingArgument(command, $"{arg} <file>"));
                    return false;
                }

                var value = rest[++i];
                switch (arg)
                {
                    case "--config":
                        if (config is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        config = value;
                        break;
                    case "--rules":
                        if (rules is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        rules = value;
                        break;
                    case "--baseline":
                        if (baseline is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        baseline = value;
                        break;
                    case "--base":
                        if (baseSnapshot is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        baseSnapshot = value;
                        break;
                    case "--health-config":
                        if (healthConfig is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        healthConfig = value;
                        break;
                    default:
                        if (outFile is not null) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
                        outFile = value;
                        break;
                }
            }
            else if (IsOption(arg)) { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
            else if (snapshot is null) snapshot = arg;
            else { stderr.WriteLine(CliTexts.UnknownOption(command, arg)); return false; }
        }

        if (snapshot is null) { stderr.WriteLine(CliTexts.MissingArgument(command, "<snapshot>")); return false; }
        if (outFile is null) { stderr.WriteLine(CliTexts.MissingArgument(command, "--out <file>")); return false; }
        arguments = new GraphArguments(snapshot, config, rules, baseline, outFile, baseSnapshot, healthConfig);
        return true;
    }

    /// <summary>Writes the self-contained dashboard page for one snapshot. Prints the written path.</summary>
    private static int Graph(GraphArguments args, TextWriter stdout, TextWriter stderr)
    {
        AnalysisConfig? analysis = null;
        if (args.Config is not null)
        {
            try { analysis = AnalysisConfig.Load(args.Config); }
            catch (AnalysisConfigException e)
            {
                stderr.WriteLine(CliTexts.InsightConfigInvalid(e.Code, e.Message));
                return UsageError;
            }
        }

        RulesConfig rules;
        try { rules = args.Rules is null ? RulesConfig.Empty : RulesConfig.Load(args.Rules); }
        catch (RulesConfigException e)
        {
            stderr.WriteLine(CliTexts.RulesConfigInvalid(e.Code, e.Message));
            return UsageError;
        }

        Baseline baseline;
        try { baseline = args.Baseline is null ? Baseline.Empty : Baseline.Load(args.Baseline); }
        catch (BaselineException e)
        {
            stderr.WriteLine(CliTexts.BaselineInvalid(e.Code, e.Message));
            return UsageError;
        }

        HealthConfig healthConfig;
        try { healthConfig = args.HealthConfig is null ? HealthConfig.Empty : HealthConfig.Load(args.HealthConfig); }
        catch (HealthConfigException e)
        {
            stderr.WriteLine(CliTexts.HealthConfigInvalid(e.Code, e.Message));
            return UsageError;
        }

        Graph graph;
        SnapshotManifest manifest;
        try
        {
            (graph, manifest) = SnapshotReader.Read(args.Snapshot);
        }
        catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
        {
            stderr.WriteLine(CliTexts.SnapshotUnreadable(args.Snapshot, e.Message));
            return Failure;
        }

        var insight = new InsightBuilder(analysis).Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight, rules, baseline);
        var health = HealthEvaluator.Evaluate(audit, healthConfig);
        ChangeImpactReport? impact = null;
        if (args.BaseSnapshot is not null)
        {
            Graph baseGraph;
            SnapshotManifest baseManifest;
            try
            {
                (baseGraph, baseManifest) = SnapshotReader.Read(args.BaseSnapshot);
            }
            catch (Exception e) when (e is SnapshotCorruptException or IOException or UnauthorizedAccessException)
            {
                stderr.WriteLine(CliTexts.SnapshotUnreadable(args.BaseSnapshot, e.Message));
                return Failure;
            }
            var baseInsight = new InsightBuilder(analysis).Build(baseGraph, baseManifest);
            impact = ChangeImpactAnalyzer.Analyze(baseGraph, baseManifest, graph, manifest, insight, baseInsight);
        }
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(args.Out));
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(args.Out, DashboardHtml.Render(graph, manifest, insight, audit, impact, health), new UTF8Encoding(false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            stderr.WriteLine(CliTexts.OutputNotWritable(args.Out, e.Message));
            return Failure;
        }

        stdout.WriteLine(args.Out);
        return Ok;
    }

    private static async Task<int> Mcp(string snapshotDir, Stream input, Stream output, CancellationToken ct)
    {
        // A console stdin read cannot be cancelled, so race the server against the token.
        var server = McpQueryServer.RunAsync(input, output, snapshotDir, ct);
        var cancelled = new TaskCompletionSource();
        await using (ct.Register(() => cancelled.TrySetResult()))
        {
            if (await Task.WhenAny(server, cancelled.Task) == server)
            {
                await server;
                return ct.IsCancellationRequested ? Cancelled : Ok;
            }
        }
        _ = server.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        return Cancelled;
    }
}
