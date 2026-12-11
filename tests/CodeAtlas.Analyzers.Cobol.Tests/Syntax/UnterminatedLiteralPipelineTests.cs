using CodeAtlas.Analyzers.Cobol.Tests.Source;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

/// <summary>One unterminated literal gives exactly one <c>cobol.literal-unterminated</c> through the whole analyzer (the Format phase reports it, the scanner does not).</summary>
public sealed class UnterminatedLiteralPipelineTests
{
    private static GraphFragment Run(SourceEnv env)
    {
        var files = env.Paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(env.Root, p)).Length)).ToList();
        return new CobolAnalyzer().Analyze(new WorkOrder(env.Root, files, []));
    }

    [Fact]
    public void AnUnterminatedLiteralOnOneLineGivesOneDiagnostic()
    {
        using var env = new SourceEnv().Add("a.cbl",
            "       IDENTIFICATION DIVISION.\n       PROGRAM-ID. P1.\n       PROCEDURE DIVISION.\n       A-PARA.\n           DISPLAY 'OPEN.\n           STOP RUN.\n");
        var f = Run(env);
        var d = Assert.Single(f.Diagnostics, x => x.Code == "cobol.literal-unterminated");
        Assert.Equal(5, d.Span!.StartLine);
        Assert.Contains(f.Nodes, n => n.Id == "cobol::a.cbl#P1/P:A-PARA");
    }

    [Fact]
    public void AnUnterminatedLiteralInFreeFormatGivesOneDiagnostic()
    {
        using var env = new SourceEnv().Add("a.cbl",
            ">>SOURCE FORMAT FREE\nIDENTIFICATION DIVISION.\nPROGRAM-ID. P1.\nPROCEDURE DIVISION.\nA-PARA.\n    DISPLAY 'OPEN.\n    STOP RUN.\n");
        Assert.Single(Run(env).Diagnostics, x => x.Code == "cobol.literal-unterminated");
    }
}
