using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>Builds the inputs of the syntax phases by hand (no Source phase): text lines become logical lines with exact origin positions.</summary>
internal static class SyntaxKit
{
    public static DialectProfile Profile => DialectProfiles.Default;

    public static PhaseContext Context(out DiagnosticBag diagnostics, BudgetLimits? limits = null, DialectProfile? _ = null)
    {
        diagnostics = new DiagnosticBag();
        var budgets = new BudgetTracker(diagnostics, limits);
        return new PhaseContext(new WorkOrder("/nonexistent-root", [], []), CobolSettings.Empty, diagnostics, budgets, CancellationToken.None);
    }

    /// <summary>One logical line per text line, column = index + 1, file = <paramref name="file"/>.</summary>
    public static IReadOnlyList<LogicalLine> Lines(string file, params string[] lines)
    {
        var result = new List<LogicalLine>();
        for (var i = 0; i < lines.Length; i++)
        {
            var physical = PhysicalLine.Create(file, i + 1, lines[i], 8, isFirstLine: i == 0);
            var b = new LogicalLine.Builder();
            b.Append(physical, 0, physical.Expanded.Length);
            result.Add(b.Build());
        }
        return result;
    }

    public static ExpandedSource Source(string path, params string[] lines) => new(path, Lines(path, lines), []);

    /// <summary>Lines of several files in one stream (a copybook expansion): each entry is (file, text).</summary>
    public static ExpandedSource Mixed(string path, params (string File, int Line, string Text)[] lines)
    {
        var result = new List<LogicalLine>();
        foreach (var (file, number, text) in lines)
        {
            var physical = PhysicalLine.Create(file, number, text, 8);
            var b = new LogicalLine.Builder();
            b.Append(physical, 0, physical.Expanded.Length);
            result.Add(b.Build());
        }
        return new ExpandedSource(path, result, []);
    }

    public static TokenStream Scan(string path, params string[] lines) => Scan(path, out _, lines);

    public static TokenStream Scan(string path, out DiagnosticBag diagnostics, params string[] lines)
    {
        var ctx = Context(out diagnostics);
        return SyntaxPhases.Scan(ctx, Source(path, lines), Profile);
    }

    public static ParsedFile Parse(string path, params string[] lines) => Parse(path, out _, lines);

    public static ParsedFile Parse(string path, out DiagnosticBag diagnostics, params string[] lines) =>
        Parse(path, Profile, null, out diagnostics, lines);

    public static ParsedFile Parse(string path, DialectProfile profile, BudgetLimits? limits, out DiagnosticBag diagnostics, params string[] lines)
    {
        var ctx = Context(out diagnostics, limits);
        var tokens = SyntaxPhases.Scan(ctx, Source(path, lines), profile);
        return SyntaxPhases.Parse(ctx, tokens, profile);
    }

    /// <summary>Wraps procedure lines in a minimal program.</summary>
    public static string[] Program(string name, params string[] procedure) =>
        new[] { "IDENTIFICATION DIVISION.", $"PROGRAM-ID. {name}.", "PROCEDURE DIVISION." }.Concat(procedure).ToArray();

    public static (GraphFragment Fragment, DiagnosticBag Diagnostics) Pipeline(BudgetLimits? limits = null, params (string Path, string[] Lines)[] files)
    {
        var ctx = Context(out var diagnostics, limits);
        var parsed = files.Select(f =>
        {
            var tokens = SyntaxPhases.Scan(ctx, Source(f.Path, f.Lines), Profile);
            return SyntaxPhases.Parse(ctx, tokens, Profile);
        }).ToList();
        var linked = SyntaxPhases.Link(ctx, parsed);
        return (SyntaxPhases.Emit(ctx, linked), diagnostics);
    }

    public static GraphFragment Emit(params (string Path, string[] Lines)[] files) => Pipeline(null, files).Fragment;

    public static ProgramModel OnlyProgram(ParsedFile file) => Assert.Single(file.Programs);

    public static Node Node(GraphFragment f, string id) => Assert.Single(f.Nodes, n => n.Id == id);

    public static Edge[] Edges(GraphFragment f, string kind) => f.Edges.Where(e => e.Kind == kind).ToArray();

    public static string Words(TokenStream s) => string.Join(" ", s.Tokens.Select(t => t.Kind switch
    {
        TokenKind.Period => ".",
        TokenKind.ExecBlock => "<EXEC>",
        _ => t.Text,
    }));
}
