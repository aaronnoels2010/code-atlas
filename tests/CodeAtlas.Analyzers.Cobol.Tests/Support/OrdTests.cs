using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Tests.Support;

public sealed class OrdTests
{
    [Fact]
    public void UpperUsesInvariantCulture()
    {
        var old = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.Equal("INIT-I", Ord.Upper("init-i"));
        }
        finally { Thread.CurrentThread.CurrentCulture = old; }
    }

    [Fact]
    public void SortIsOrdinalAndStable()
    {
        var items = new[] { ("b", 1), ("B", 2), ("a", 3), ("b", 4) };
        Assert.Equal([("B", 2), ("a", 3), ("b", 1), ("b", 4)], Ord.Sort(items, x => x.Item1));
    }

    [Fact]
    public void SortedDistinctIsOrdinal() => Assert.Equal(["B", "a", "b"], Ord.SortedDistinct(["b", "a", "B", "b"]));

    [Fact]
    public void CompareIsOrdinal()
    {
        Assert.True(Ord.Compare("Z", "a") < 0);
        Assert.Equal(0, Ord.Compare("x", "x"));
    }
}
