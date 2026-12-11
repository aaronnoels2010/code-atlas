using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Support;

public sealed class DiagnosticBagTests
{
    [Fact]
    public void AddsWithExtractorAndSanitizedMessage()
    {
        var bag = new DiagnosticBag();
        bag.Add("cobol.syntax", "bad\u0001text", new SourceSpan("a/b\u0002.cbl", 1, 1, 1, 2));
        var d = Assert.Single(bag.ToList());
        Assert.Equal("cobol", d.Extractor);
        Assert.Equal("bad�text", d.Message);
        Assert.DoesNotContain('\u0002', d.Span!.FilePath);
    }

    [Fact]
    public void CapsEachCodeAt200AndKeepsOthers()
    {
        var bag = new DiagnosticBag();
        for (var i = 0; i < 250; i++) bag.Add("cobol.syntax", "x" + i);
        bag.Add("cobol.copy-missing", "y");
        var list = bag.ToList();
        Assert.Equal(200, list.Count(d => d.Code == "cobol.syntax"));
        Assert.Equal("x199", list.Last(d => d.Code == "cobol.syntax").Message);
        Assert.Single(list, d => d.Code == "cobol.copy-missing");
        Assert.Equal(50, bag.Dropped);
    }
}
