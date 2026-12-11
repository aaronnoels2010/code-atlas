using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Model;

public sealed class ProgramModelTests
{
    private static SourceSpan S(int line) => new("a.cbl", line, 1, line, 5);

    private static ProgramModel Prog(string name) => new(name, S(1), [], [], [], [], []);

    [Fact]
    public void ModelHoldsTheFactsOfTheContract()
    {
        var child = new DataItemModel(5, "CUST-ID", S(4), "9(5)", "COMP-3", "10", null, DataArea.WorkingStorage, "copy/CUST.cpy", []);
        var group = new DataItemModel(1, "CUST", S(3), null, null, null, null, DataArea.WorkingStorage, null, [child]);
        var para = new ParagraphModel("MAIN", S(9), [
            new PerformStatement(S(10), PerformForm.Thru, "A", "B"),
            new CallStatement(S(11), "PAYROLL", false),
            new CallStatement(S(12), "WS-PGM", true),
            new GoToStatement(S(13), ["EXIT-PARA"]),
            new ExecStatement(S(14), "SQL", "EXEC SQL SELECT 1 END-EXEC")]);
        var p = new ProgramModel("DEMO", S(1), [group], [new FileControl("F1", "DD1", "SEQUENTIAL", "SEQUENTIAL", S(5), null)],
            [new SectionModel("S1", S(8), [para], [])], [], []);
        Assert.Equal(5, p.Sections[0].Paragraphs[0].Statements.Count);
        Assert.Equal("CUST-ID", p.DataItems[0].Children[0].Name);
        Assert.True(((CallStatement)para.Statements[2]).Dynamic);
    }

    [Fact]
    public void UnlinkedModelHasASortedProgramTable()
    {
        var files = new[]
        {
            new ParsedFile("z.cbl", [Prog("B")], []),
            new ParsedFile("a.cbl", [Prog("B"), Prog("A")], []),
        };
        var linked = LinkedModel.Unlinked(files);
        Assert.Equal([new ProgramEntry("A", "a.cbl"), new ProgramEntry("B", "a.cbl"), new ProgramEntry("B", "z.cbl")], linked.ProgramTable);
        Assert.Empty(linked.Resolutions);
    }

    [Fact]
    public void EmptyResultsOfEveryPhaseAreEmpty()
    {
        Assert.Empty(SourceFile.Empty("a").Lines);
        Assert.Empty(FormattedSource.Empty("a").Lines);
        var x = ExpandedSource.Empty("a");
        Assert.Empty(x.Lines);
        Assert.Empty(x.Copies);
        Assert.Empty(TokenStream.Empty("a").Tokens);
        Assert.Empty(ParsedFile.Empty("a").Programs);
    }

    [Fact]
    public void CopyReferenceCarriesTheStatementSpanAndReplacing()
    {
        var c = new CopyReference("CUST", "p.cbl", S(7), "copy/CUST.cpy", false, [new ReplacingPair("==:T:==", "==WS==")]);
        Assert.Equal("copy/CUST.cpy", c.ResolvedPath);
        Assert.Single(c.Replacing);
        Assert.Null(new CopyReference("X", "p.cbl", S(8), null, false, []).ResolvedPath);
    }
}
