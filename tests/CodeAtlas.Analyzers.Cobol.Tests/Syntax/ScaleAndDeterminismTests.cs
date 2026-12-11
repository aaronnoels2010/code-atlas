using System.Diagnostics;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class ScaleAndDeterminismTests
{
    private static readonly string[] Sample =
    [
        "IDENTIFICATION DIVISION.", "PROGRAM-ID. SAMPLE.", "ENVIRONMENT DIVISION.", "FILE-CONTROL.", "SELECT F1 ASSIGN TO DD1 ORGANIZATION IS SEQUENTIAL.",
        "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 REC.", "   05 FILLER PIC X.", "   05 A PIC 9(3) OCCURS 4 TIMES.", "PROCEDURE DIVISION.", "S1 SECTION.", "P1.",
        "  PERFORM P2 THRU P3.", "  CALL 'X'.", "  EXEC SQL SELECT 1 INTO :H FROM T1 END-EXEC.", "P2.", "  GO TO P3.", "P3.", "  EXIT.",
    ];

    [Fact]
    public void EveryPhaseIsDeterministic()
    {
        string Run()
        {
            var ctx = SyntaxKit.Context(out _);
            var tokens = SyntaxPhases.Scan(ctx, SyntaxKit.Source("a.cbl", Sample), SyntaxKit.Profile);
            var parsed = SyntaxPhases.Parse(ctx, tokens, SyntaxKit.Profile);
            var linked = SyntaxPhases.Link(ctx, [parsed]);
            var fragment = SyntaxPhases.Emit(ctx, linked);
            return Dump.Of(tokens) + Dump.Of(parsed) + Dump.Of(linked) + Dump.Of(fragment);
        }
        Assert.Equal(Run(), Run());
    }

    [Fact]
    public void DataItemBudgetOfOneHundredThousandStopsTheParserWithOneDiagnostic()
    {
        var lines = new List<string> { "IDENTIFICATION DIVISION.", "PROGRAM-ID. BIG.", "DATA DIVISION.", "WORKING-STORAGE SECTION." };
        lines.AddRange(Enumerable.Range(0, 100_010).Select(i => $"01 A{i} PIC X."));
        var sw = Stopwatch.StartNew();
        var f = SyntaxKit.Parse("a.cbl", out var d, lines.ToArray());
        Assert.Equal(100_000, SyntaxKit.OnlyProgram(f).DataItems.Count);
        Assert.Equal("cobol.too-many-items", Assert.Single(d.ToList()).Code);
        Assert.True(sw.ElapsedMilliseconds < 20_000, $"{sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ParagraphBudgetOfTwentyThousandStopsTheParserWithOneDiagnostic()
    {
        var lines = new List<string>();
        lines.AddRange(Enumerable.Range(0, 20_010).SelectMany(i => new[] { $"P{i}.", "  EXIT." }));
        var f = SyntaxKit.Parse("a.cbl", out var d, SyntaxKit.Program("BIG", lines.ToArray()));
        Assert.Equal(20_000, SyntaxKit.OnlyProgram(f).Paragraphs.Count);
        Assert.Equal("cobol.too-many-items", Assert.Single(d.ToList()).Code);
    }

    [Fact]
    public void ManyItemsAndParagraphsGoThroughLinkAndEmitInReasonableTime()
    {
        var data = Enumerable.Range(0, 30_000).Select(i => $"01 A{i} PIC X.");
        var proc = Enumerable.Range(0, 5_000).SelectMany(i => new[] { $"P{i}.", $"  PERFORM P{(i + 1) % 5000}." });
        var lines = new[] { "IDENTIFICATION DIVISION.", "PROGRAM-ID. BIG.", "DATA DIVISION.", "WORKING-STORAGE SECTION." }.Concat(data)
            .Concat(["PROCEDURE DIVISION."]).Concat(proc).ToArray();
        var sw = Stopwatch.StartNew();
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", lines));
        Assert.True(f.Nodes.Count > 35_000);
        Assert.Equal(5_000, f.Edges.Count(e => e.Kind == "calls"));        // a PERFORM cycle over every paragraph
        Assert.True(sw.ElapsedMilliseconds < 20_000, $"{sw.ElapsedMilliseconds} ms");
    }

    private static PhaseContext ClockContext(out DiagnosticBag diagnostics, int okChecks)
    {
        diagnostics = new DiagnosticBag();
        var calls = 0;
        var budgets = new BudgetTracker(diagnostics, null, () => ++calls > okChecks + 1 ? 121_000 : 0);
        return new PhaseContext(new WorkOrder("/x", [], []), CodeAtlas.Analyzers.Cobol.Dialect.CobolSettings.Empty, diagnostics, budgets, CancellationToken.None);
    }

    [Fact]
    public void TheWallClockStopsScanWithOneDiagnosticAndAPartialAnswer()
    {
        var lines = SyntaxKit.Program("P", Enumerable.Range(0, 3000).SelectMany(i => new[] { $"P{i}.", "  EXIT." }).ToArray());
        var full = SyntaxKit.Scan("a.cbl", lines);
        var ctx = ClockContext(out var d, 1);
        var partial = SyntaxPhases.Scan(ctx, SyntaxKit.Source("a.cbl", lines), SyntaxKit.Profile);
        Assert.Equal("cobol.deadline-exceeded", Assert.Single(d.ToList()).Code);
        Assert.InRange(partial.Tokens.Count, 1, full.Tokens.Count - 1);
    }

    [Fact]
    public void TheWallClockStopsParseWithOneDiagnosticAndAPartialAnswer()
    {
        var lines = SyntaxKit.Program("P", Enumerable.Range(0, 6000).SelectMany(i => new[] { $"P{i}.", "  EXIT." }).ToArray());
        var tokens = SyntaxKit.Scan("a.cbl", lines);
        var ctx = ClockContext(out var d, 1);
        var parsed = SyntaxPhases.Parse(ctx, tokens, SyntaxKit.Profile);
        Assert.Equal("cobol.deadline-exceeded", Assert.Single(d.ToList()).Code);
        Assert.InRange(parsed.Programs.Sum(p => p.Paragraphs.Count), 1, 5999);
    }
}
