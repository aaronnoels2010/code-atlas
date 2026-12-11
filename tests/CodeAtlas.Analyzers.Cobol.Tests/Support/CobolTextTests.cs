using System.Runtime.InteropServices;
using System.Security.Cryptography;
using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Tests.Support;

public sealed class CobolTextTests
{
    private static string Hash(string original) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(original.AsSpan())))[..8].ToLowerInvariant();

    [Theory]
    [InlineData('\u0000')] [InlineData('\u0001')] [InlineData('\t')] [InlineData('\n')] [InlineData('\r')] [InlineData('\u001F')]
    [InlineData('\u007F')]
    [InlineData('\u0080')] [InlineData('\u0085')] [InlineData('\u009F')]
    [InlineData('\u2028')] [InlineData('\u2029')]
    public void ControlCharactersBecomeReplacementCharacter(char bad)
    {
        Assert.Equal("A�B", CobolText.Clean($"A{bad}B"));
    }

    // bidirectional controls: they can reorder a name on screen, so they are replaced like the other controls
    [Theory]
    [InlineData('\u202A')] [InlineData('\u202B')] [InlineData('\u202C')] [InlineData('\u202D')] [InlineData('\u202E')]
    [InlineData('\u2066')] [InlineData('\u2067')] [InlineData('\u2068')] [InlineData('\u2069')]
    [InlineData('\u200E')] [InlineData('\u200F')] [InlineData('\u061C')]
    public void BidiControlsBecomeReplacementCharacterInEveryEntryPoint(char bad)
    {
        var text = $"A{bad}B";
        Assert.Equal("A�B", CobolText.Clean(text));
        Assert.Equal("A�B", CobolText.Name(text));
        Assert.Equal("A�B", CobolText.Facet(text));
        Assert.Equal("A�B", CobolText.Message(text));
        Assert.Equal("A�B~" + Hash(text), CobolText.Id(text));
    }

    [Fact]
    public void TheIdOfABidiNameIsDistinctFromTheIdOfTheReplacementCharacterName()
    {
        var bidi = CobolText.Id("A\u202EB");
        Assert.NotEqual("A�B", bidi);
        Assert.NotEqual(CobolText.Id("A�B"), bidi);
        Assert.NotEqual(CobolText.Id("A\u202DB"), bidi);
    }

    [Fact]
    public void LoneSurrogatesBecomeReplacementCharacterButPairsStay()
    {
        Assert.Equal("A�B", CobolText.Clean("A\uD800B"));
        Assert.Equal("A�B", CobolText.Clean("A\uDC00B"));
        Assert.Equal("A�", CobolText.Clean("A\uD800"));
        Assert.Equal("��", CobolText.Clean("\uDC00\uD800"));
        Assert.Equal("A\U0001F600B", CobolText.Clean("A\U0001F600B"));
    }

    [Theory]
    [InlineData("PAY-ROLL_1")]
    [InlineData(" é中")]
    [InlineData("a b")]
    [InlineData("")]
    public void OrdinaryTextIsUnchanged(string text)
    {
        Assert.Equal(text, CobolText.Clean(text));
        Assert.Equal(text, CobolText.Id(text));
        Assert.Equal(text, CobolText.Name(text));
        Assert.Equal(text, CobolText.Message(text));
    }

    [Fact]
    public void NullGivesEmpty() => Assert.Equal("", CobolText.Id(null));

    [Fact]
    public void IdChangedByCleaningGetsHashSuffixOfTheOriginal()
    {
        var original = "A\u0001B";
        Assert.Equal("A�B~" + Hash(original), CobolText.Id(original));
    }

    [Fact]
    public void TwoDifferentDirtyIdsStayDifferent()
    {
        Assert.NotEqual(CobolText.Id("A\u0001B"), CobolText.Id("A\u0002B"));
        Assert.NotEqual(CobolText.Id("A\uD800"), CobolText.Id("A\uDC00"));
    }

    [Fact]
    public void IdOf2048CharactersIsKept()
    {
        var id = new string('A', 2048);
        Assert.Equal(id, CobolText.Id(id));
    }

    [Fact]
    public void IdLongerThan2048IsCutTo2039PlusSuffix()
    {
        var original = new string('A', 2049);
        var id = CobolText.Id(original);
        Assert.Equal(2048, id.Length);
        Assert.Equal(new string('A', 2039) + "~" + Hash(original), id);
    }

    [Fact]
    public void DirtyIdOfMaximumLengthIsCutSoTheSuffixFits()
    {
        var original = new string('A', 2047) + "\u0001";
        var id = CobolText.Id(original);
        Assert.Equal(2048, id.Length);
        Assert.EndsWith("~" + Hash(original), id);
    }

    [Fact]
    public void CutNeverSplitsASurrogatePair()
    {
        var original = new string('A', 2038) + "\U0001F600" + new string('B', 20);   // pair at 2038..2039, cut point 2039 falls inside it
        var id = CobolText.Id(original);
        Assert.True(id.Length <= 2048);
        Assert.Equal(id, CobolText.Clean(id));                         // no lone surrogate left
        Assert.EndsWith("~" + Hash(original), id);
    }

    [Fact]
    public void NameIsCutTo512WithoutSuffix()
    {
        Assert.Equal(new string('N', 512), CobolText.Name(new string('N', 600)));
        Assert.Equal("a�b", CobolText.Name("a\u0000b"));
    }

    [Fact]
    public void MessageIsCutTo2048()
    {
        Assert.Equal(2048, CobolText.Message(new string('M', 3000)).Length);
        Assert.Equal("x�y", CobolText.Message("x\u2028y"));
    }

    [Fact]
    public void FacetFollowsTheNameRule() => Assert.Equal(512, CobolText.Facet(new string('F', 999)).Length);

    [Theory]
    [InlineData("A\u0001B")]
    [InlineData("𐀀\uD800")]
    [InlineData("plain")]
    public void IdIsIdempotent(string original)
    {
        var once = CobolText.Id(original);
        Assert.Equal(once, CobolText.Id(once));
    }

    [Fact]
    public void LongIdIsIdempotent()
    {
        var once = CobolText.Id(new string('A', 5000) + "\u0003");
        Assert.Equal(once, CobolText.Id(once));
        var name = CobolText.Name(new string('A', 5000));
        Assert.Equal(name, CobolText.Name(name));
    }

    [Fact]
    public void SuffixIsLowerCaseHex()
    {
        var id = CobolText.Id("\u0001");
        var hex = id[(id.LastIndexOf('~') + 1)..];
        Assert.Equal(8, hex.Length);
        Assert.Matches("^[0-9a-f]{8}$", hex);
    }
}
