using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Source;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol;

/// <summary>Internal test seams: they are set only by tests through the internal constructor, never from source text or config.</summary>
internal sealed class AnalyzerHooks
{
    /// <summary>Called before each phase run with (phase, file); returning true makes that phase throw.</summary>
    public Func<CobolPhase, string, bool>? FaultPhase { get; init; }
    public Func<long>? ClockMs { get; init; }
    public Func<long>? HeapBytes { get; init; }
    public BudgetLimits? Limits { get; init; }
    /// <summary>Replaces the glob match of every settings instance the analyzer builds; a timeout is simulated by throwing.</summary>
    public Func<GlobMatcher, string, bool, bool>? MatchForTest { get; init; }
}

/// <summary>
/// COBOL analyzer (id <c>cobol</c>): programs, sections, paragraphs, data items, copybooks, CALL, PERFORM, GO TO, EXEC SQL and CICS.
/// Reads the dialect from the section <c>analyzers.cobol</c> of the repo config. Phases (contract section 5), each in its own try/catch:
/// read, format, preprocess, scan, parse per file; then link and emit once.
/// </summary>
public sealed class CobolAnalyzer : IConfigurableAnalyzer
{
    private readonly AnalyzerHooks _hooks;

    public CobolAnalyzer() : this(new AnalyzerHooks()) { }

    internal CobolAnalyzer(AnalyzerHooks hooks) => _hooks = hooks;

    public string Id => "cobol";
    public string Version => "0.1.0";
    public string SettingsKey => "cobol";

    public SettingsCheck CheckSettings(string settingsJson) =>
        CobolSettings.TryParse(settingsJson, out var settings, out var problems)
            ? SettingsCheck.Ok(settings!.CanonicalJson)
            : SettingsCheck.Problems(problems);

    public bool CanAnalyze(WorkOrder order)
    {
        var settings = ReadSettings(order, null);
        return order.Files.Any(f => settings.IsCobolPath(f.Path));
    }

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
    {
        var diagnostics = new DiagnosticBag();
        var settings = ReadSettings(order, diagnostics);
        var budgets = new BudgetTracker(diagnostics, _hooks.Limits, _hooks.ClockMs, _hooks.HeapBytes);
        var runner = new PhaseRunner(diagnostics, _hooks.FaultPhase);
        var ctx = new PhaseContext(order, settings, diagnostics, budgets, cancellationToken);

        var parsed = new List<ParsedFile>();
        var paths = Ord.SortedDistinct(order.Files.Select(f => f.Path).Where(settings.IsCobolPath));
        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!budgets.CheckResources()) break;
            var file = AnalyzeFile(ctx, runner, path);
            if (file is not null) parsed.Add(file);
        }
        foreach (var i in settings.TimedOutOverrides)
            diagnostics.Add(CobolTexts.CodeElementDropped, string.Format(CobolSettings.OverrideTimedOutMessage, i));

        var linked = runner.Run(CobolPhase.Link, "", () => SyntaxPhases.Link(ctx, parsed), () => LinkedModel.Unlinked(parsed));
        var emitted = runner.Run(CobolPhase.Emit, "", () => SyntaxPhases.Emit(ctx, linked), () => new GraphFragment([], [], []));

        var all = diagnostics.ToList().Concat(emitted.Diagnostics).ToList();
        return new GraphFragment(emitted.Nodes, PartialAnswer.DropDanglingEdges(emitted.Nodes, emitted.Edges), all);
    }

    private static ParsedFile? AnalyzeFile(PhaseContext ctx, PhaseRunner runner, string path)
    {
        var profile = ctx.Settings.Resolve(path);
        var source = runner.Run(CobolPhase.Read, path, () => SourcePhases.Read(ctx, path, profile), () => null);
        if (source is null) return null;
        var formatted = runner.Run(CobolPhase.Format, path, () => SourcePhases.Format(ctx, source, profile), () => FormattedSource.Empty(path));
        var expanded = runner.Run(CobolPhase.Preprocess, path, () => SourcePhases.Preprocess(ctx, formatted, profile), () => ExpandedSource.Empty(path));
        var tokens = runner.Run(CobolPhase.Scan, path, () => SyntaxPhases.Scan(ctx, expanded, profile), () => TokenStream.Empty(path));
        return runner.Run(CobolPhase.Parse, path, () => SyntaxPhases.Parse(ctx, tokens, profile), () => ParsedFile.Empty(path));
    }

    /// <summary>The settings of the work order, or the defaults when absent or unreadable (the CLI validated them before; a bad value here adds one diagnostic).</summary>
    private CobolSettings ReadSettings(WorkOrder order, DiagnosticBag? diagnostics)
    {
        if (order.Settings is null || !order.Settings.TryGetValue(SettingsKey, out var json)) return CobolSettings.Empty;
        if (CobolSettings.TryParse(json, out var settings, out _))
        {
            settings!.MatchForTest = _hooks.MatchForTest;
            return settings;
        }
        diagnostics?.Add(CobolTexts.CodeElementDropped, CobolTexts.SettingsIgnored);
        return CobolSettings.Empty;
    }
}
