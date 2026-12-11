using System.Text;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

public sealed class ReadTests
{
    private static readonly string Ls = ((char)0x2028).ToString(), Ps = ((char)0x2029).ToString();

    private static string[] Originals(SourceFile f) => f.Lines.Select(l => l.Original).ToArray();

    private static SourceFile ReadText(string text, string? settings = null)
    {
        using var env = new SourceEnv().Add("a.cbl", text).Build(settings);
        var f = env.Read("a.cbl");
        Assert.NotNull(f);
        return f!;
    }

    [Fact]
    public void ReadsLinesWithOriginalNumbers()
    {
        var f = ReadText("AAA\nBBB\nCCC");
        Assert.Equal(["AAA", "BBB", "CCC"], Originals(f));
        Assert.Equal([1, 2, 3], f.Lines.Select(l => l.Number));
        Assert.All(f.Lines, l => Assert.Equal("a.cbl", l.File));
        Assert.Equal("a.cbl", f.Path);
    }

    [Fact]
    public void TrailingBreakGivesNoExtraLineAndBlankLinesStay()
    {
        Assert.Equal(["A", "", "B"], Originals(ReadText("A\n\nB\n")));
        Assert.Empty(ReadText("").Lines);
    }

    [Theory]
    [InlineData("A\rB\rC")]
    [InlineData("A\r\nB\r\nC")]
    [InlineData("A\nB\nC")]
    [InlineData("A\rB\r\nC")]
    [InlineData("A\r\nB\nC\r")]
    public void EachBreakKindIsOneBreak(string text) => Assert.Equal(["A", "B", "C"], Originals(ReadText(text)));

    [Fact]
    public void MixedEndingsCountLinesOnce()
    {
        var f = ReadText("A\r\nB\rC\nD\r\n\r\nE");
        Assert.Equal(["A", "B", "C", "D", "", "E"], Originals(f));
        Assert.Equal(6, f.Lines[^1].Number);
    }

    [Fact]
    public void NelAndLineSeparatorAreNotBreaks()
    {
        var f = ReadText("A\u0085B" + Ls + "C" + Ps + "D\fE");
        Assert.Single(f.Lines);
        Assert.Equal("A\u0085B" + Ls + "C" + Ps + "D\fE", f.Lines[0].Original);
    }

    [Fact]
    public void BomIsRemovedAndNotCounted()
    {
        using var env = new SourceEnv().AddBytes("a.cbl", [0xEF, 0xBB, 0xBF, (byte)'A', (byte)'B', (byte)'\n', (byte)'C']).Build();
        var f = env.Read("a.cbl")!;
        Assert.True(f.HadBom);
        Assert.Equal("AB", f.Lines[0].Original);
        Assert.Equal(1, f.Lines[0].OriginalColumn(0));
        Assert.Equal(["AB", "C"], Originals(f));
    }

    [Fact]
    public void NoBomMeansHadBomFalse() => Assert.False(ReadText("A").HadBom);

    [Fact]
    public void TabsExpandToTheNextStopButColumnsAreOriginal()
    {
        var f = ReadText("\tMOVE\tA");
        Assert.Equal("        MOVE    A", f.Lines[0].Expanded);
        Assert.Equal("\tMOVE\tA", f.Lines[0].Original);
        Assert.Equal(2, f.Lines[0].OriginalColumn(8));   // the M
    }

    [Fact]
    public void TabStopComesFromTheProfile()
    {
        var f = ReadText("\tA", """{"tabStop":4}""");
        Assert.Equal("    A", f.Lines[0].Expanded);
    }

    [Fact]
    public void InvalidBytesBecomeReplacementCharacters()
    {
        using var env = new SourceEnv().AddBytes("a.cbl", [(byte)'A', 0xFF, 0xC3, (byte)'B']).Build();
        var f = env.Read("a.cbl")!;
        var text = f.Lines[0].Original;
        Assert.StartsWith("A�", text);
        Assert.EndsWith("B", text);
        Assert.DoesNotContain(text, c => char.IsSurrogate(c));
    }

    [Fact]
    public void EncodedLoneSurrogateBecomesReplacementCharacters()
    {
        using var env = new SourceEnv().AddBytes("a.cbl", [(byte)'X', 0xED, 0xA0, 0x80, (byte)'Y']).Build();
        var text = env.Read("a.cbl")!.Lines[0].Original;
        Assert.DoesNotContain(text, c => char.IsSurrogate(c));
        Assert.Contains('�', text);
        Assert.StartsWith("X", text);
        Assert.EndsWith("Y", text);
    }

    [Fact]
    public void ControlCharactersStayForTheSanitizerLater()
    {
        var f = ReadText("A\u0001B\u001BC\u007F");
        Assert.Equal("A\u0001B\u001BC\u007F", f.Lines[0].Original);
    }

    [Fact]
    public void BinaryFileIsSkippedWithADiagnostic()
    {
        var bytes = new byte[2000];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = (byte)(i % 7 == 0 ? 0 : 0x41);
        using var env = new SourceEnv().AddBytes("a.cbl", bytes).Add("b.cbl", "OK").Build();
        Assert.Null(env.Read("a.cbl"));
        var d = Assert.Single(env.Codes("cobol.file-binary"));
        Assert.Contains("a.cbl", d.Message);
        Assert.NotNull(env.Read("b.cbl"));
    }

    [Fact]
    public void FileOverOneMiBIsSkipped()
    {
        using var env = new SourceEnv().AddBytes("big.cbl", new byte[1024 * 1024 + 1].Select(_ => (byte)'A').ToArray()).Build();
        Assert.Null(env.Read("big.cbl"));
        var d = Assert.Single(env.Codes("cobol.file-too-large"));
        Assert.Contains("big.cbl", d.Message);
    }

    [Fact]
    public void FileOfExactlyOneMiBIsRead()
    {
        using var env = new SourceEnv().AddBytes("big.cbl", new byte[1024 * 1024].Select(_ => (byte)'A').ToArray()).Build();
        Assert.NotNull(env.Read("big.cbl"));
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void TotalByteBudgetSkipsTheFilesAfterIt()
    {
        var limits = BudgetLimits.Default with { TotalBytes = 10 };
        using var env = new SourceEnv().Add("a.cbl", "123456").Add("b.cbl", "123456").Add("c.cbl", "1").Build(limits: limits);
        Assert.NotNull(env.Read("a.cbl"));
        Assert.Null(env.Read("b.cbl"));
        Assert.Null(env.Read("c.cbl"));
        Assert.Single(env.Codes("cobol.file-too-large"));
    }

    [Fact]
    public void TwoHundredThousandLinesAreRead()
    {
        var text = string.Concat(Enumerable.Repeat("A\n", 200_000));
        var f = ReadText(text);
        Assert.Equal(200_000, f.Lines.Count);
    }

    [Fact]
    public void LinesOverTheBudgetAreCutWithOneDiagnostic()
    {
        var text = string.Concat(Enumerable.Repeat("A\n", 200_001));
        using var env = new SourceEnv().Add("a.cbl", text).Build();
        var f = env.Read("a.cbl")!;
        Assert.Equal(200_000, f.Lines.Count);
        Assert.Single(env.Codes("cobol.too-many-lines"));
    }

    [Fact]
    public void FileNotInTheWorkOrderIsNeverRead()
    {
        using var env = new SourceEnv().Add("a.cbl", "A").Build();
        File.WriteAllText(Path.Combine(env.Root, "other.cbl"), "SECRET");
        Assert.Null(env.Read("other.cbl"));
        Assert.Null(env.Read("../outside.cbl"));
        Assert.Equal(2, env.Diagnostics.Count);
        Assert.DoesNotContain(env.Diagnostics, d => d.Message.Contains(env.Root));
    }

    [Fact]
    public void MissingFileOnDiskIsADiagnosticNotAnException()
    {
        using var env = new SourceEnv().Add("a.cbl", "A").Build();
        File.Delete(Path.Combine(env.Root, "a.cbl"));
        Assert.Null(env.Read("a.cbl"));
        var d = Assert.Single(env.Diagnostics);
        Assert.DoesNotContain(env.Root, d.Message);
    }

    [Fact]
    public void ReadingTheSameFileTwiceCountsItOnce()
    {
        var limits = BudgetLimits.Default with { TotalBytes = 10 };
        using var env = new SourceEnv().Add("a.cbl", "123456").Build(limits: limits);
        Assert.NotNull(env.Read("a.cbl"));
        Assert.NotNull(env.Read("a.cbl"));
        Assert.Empty(env.Diagnostics);
    }

    [Fact]
    public void SameInputGivesTheSameLines()
    {
        var a = Originals(ReadText("A\r\nB\tC\rD"));
        var b = Originals(ReadText("A\r\nB\tC\rD"));
        Assert.Equal(a, b);
        _ = Encoding.UTF8;
    }
}
