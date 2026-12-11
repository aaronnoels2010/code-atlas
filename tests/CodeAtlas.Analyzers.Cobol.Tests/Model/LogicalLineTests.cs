using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Model;

public sealed class LogicalLineTests
{
    private static LogicalLine Single(PhysicalLine line, int start, int length)
    {
        var b = new LogicalLine.Builder();
        b.Append(line, start, length);
        return b.Build();
    }

    [Fact]
    public void LocateGivesTheOriginalLineAndColumnOfEveryCharacter()
    {
        var p = PhysicalLine.Create("a.cbl", 5, "       MOVE A TO B.", 8);
        var l = Single(p, 7, 12);                  // "MOVE A TO B."
        Assert.Equal("MOVE A TO B.", l.Text);
        Assert.Equal(new SourcePosition("a.cbl", 5, 8), l.Locate(0));
        Assert.Equal(new SourcePosition("a.cbl", 5, 13), l.Locate(5));
    }

    [Fact]
    public void OffsetAtTheEndGivesTheColumnAfterTheLastCharacter()
    {
        var l = Single(PhysicalLine.Create("a.cbl", 1, "ABC", 8), 0, 3);
        Assert.Equal(new SourcePosition("a.cbl", 1, 4), l.Locate(3));
        Assert.Equal(new SourcePosition("a.cbl", 1, 4), l.Locate(99));
        Assert.Equal(new SourcePosition("a.cbl", 1, 1), l.Locate(-4));
    }

    [Fact]
    public void LocateSpanHasAnExclusiveEndColumn()
    {
        var l = Single(PhysicalLine.Create("a.cbl", 2, "  ABC DEF", 8), 0, 9);
        Assert.Equal(new SourceSpan("a.cbl", 2, 3, 2, 6), l.LocateSpan(2, 5));
        Assert.Equal(new SourceSpan("a.cbl", 2, 7, 2, 10), l.LocateSpan(6, 9));
    }

    [Fact]
    public void TabsExpandToTheNextStopButColumnsAreOriginal()
    {
        var p = PhysicalLine.Create("t.cbl", 1, "\tMOVE A", 8);
        Assert.Equal("        MOVE A", p.Expanded);
        var l = Single(p, 0, p.Expanded.Length);
        Assert.Equal(new SourcePosition("t.cbl", 1, 1), l.Locate(0));
        Assert.Equal(new SourcePosition("t.cbl", 1, 1), l.Locate(7));     // inside the tab
        Assert.Equal(new SourcePosition("t.cbl", 1, 2), l.Locate(8));     // the M
        Assert.Equal(new SourcePosition("t.cbl", 1, 7), l.Locate(13));    // the A
        Assert.Equal(new SourceSpan("t.cbl", 1, 2, 1, 6), l.LocateSpan(8, 12));
    }

    [Fact]
    public void TabAfterTextExpandsToTheNextMultipleOfTheStop()
    {
        var p = PhysicalLine.Create("t.cbl", 1, "AB\tC", 4);
        Assert.Equal("AB  C", p.Expanded);
        var l = Single(p, 0, 5);
        Assert.Equal(4, l.Locate(4).Column);                              // C is original column 4
        Assert.Equal(3, l.Locate(2).Column);                              // first space of the tab
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(16)]
    public void TabStopIsAParameter(int stop)
    {
        var p = PhysicalLine.Create("t.cbl", 1, "\tX", stop);
        Assert.Equal(stop + 1, p.Expanded.Length);
        Assert.Equal(2, Single(p, 0, p.Expanded.Length).Locate(stop).Column);
    }

    [Fact]
    public void ASliceOfATabLineKeepsTheOriginalColumns()
    {
        var p = PhysicalLine.Create("t.cbl", 1, "\tMOVE A", 8);
        var l = Single(p, 8, 4);                                          // "MOVE"
        Assert.Equal("MOVE", l.Text);
        Assert.Equal(new SourcePosition("t.cbl", 1, 2), l.Locate(0));
        Assert.Equal(new SourcePosition("t.cbl", 1, 5), l.Locate(3));
    }

    [Fact]
    public void AByteOrderMarkOnTheFirstLineIsNotCounted()
    {
        var first = PhysicalLine.Create("b.cbl", 1, "﻿ABC", 8, isFirstLine: true);
        Assert.Equal("ABC", first.Expanded);
        Assert.Equal(new SourcePosition("b.cbl", 1, 1), Single(first, 0, 3).Locate(0));
        Assert.Equal(new SourcePosition("b.cbl", 1, 3), Single(first, 0, 3).Locate(2));
        var other = PhysicalLine.Create("b.cbl", 2, "﻿ABC", 8);
        Assert.Equal("﻿ABC", other.Expanded);                         // only the first line loses it
    }

    [Fact]
    public void ABomAndATabOnTheFirstLineCombine()
    {
        var p = PhysicalLine.Create("b.cbl", 1, "﻿\tX", 8, isFirstLine: true);
        Assert.Equal("        X", p.Expanded);
        Assert.Equal(2, Single(p, 0, 9).Locate(8).Column);
    }

    [Fact]
    public void AContinuationJoinMapsEachPartToItsOwnLine()
    {
        var l1 = PhysicalLine.Create("c.cbl", 10, "       01 A PIC X(5) VALUE \"AB", 8);
        var l2 = PhysicalLine.Create("c.cbl", 11, "      -    \"CD\".", 8);
        var b = new LogicalLine.Builder();
        b.Append(l1, 7, l1.Expanded.Length - 7);
        var joinAt = b.Length;
        b.Append(l2, 12, l2.Expanded.Length - 12);                         // after the quote that reopens the literal
        var l = b.Build();
        Assert.Equal("01 A PIC X(5) VALUE \"ABCD\".", l.Text);
        Assert.Equal(new SourcePosition("c.cbl", 10, 8), l.Locate(0));
        Assert.Equal(new SourcePosition("c.cbl", 10, l1.Expanded.Length), l.Locate(joinAt - 1));
        Assert.Equal(new SourcePosition("c.cbl", 11, 13), l.Locate(joinAt));
        Assert.Equal(new SourcePosition("c.cbl", 11, 14), l.Locate(joinAt + 1));
        var span = l.LocateSpan(0, l.Text.Length);
        Assert.Equal(new SourceSpan("c.cbl", 10, 8, 11, l2.Expanded.Length + 1), span);
    }

    [Fact]
    public void SyntheticTextMapsEveryCharacterToTheGivenPosition()
    {
        var p = PhysicalLine.Create("r.cbl", 3, "       MOVE OLD-NAME TO X.", 8);
        var b = new LogicalLine.Builder();
        b.Append(p, 7, 5);                                                 // "MOVE "
        b.AppendSynthetic("NEW-LONGER-NAME", new SourcePosition("r.cbl", 3, 13));
        b.Append(p, 20, 6);                                                // " TO X."
        var l = b.Build();
        Assert.Equal("MOVE NEW-LONGER-NAME TO X.", l.Text);
        Assert.Equal(new SourcePosition("r.cbl", 3, 13), l.Locate(5));
        Assert.Equal(new SourcePosition("r.cbl", 3, 13), l.Locate(19));
        Assert.Equal(new SourcePosition("r.cbl", 3, 21), l.Locate(20));
        Assert.Equal(new SourceSpan("r.cbl", 3, 13, 3, 13), l.LocateSpan(5, 20));   // empty at the origin: start == end
    }

    [Fact]
    public void CopiedTextPointsIntoTheCopybook()
    {
        var host = PhysicalLine.Create("p.cbl", 20, "       COPY CUST.", 8);
        var copy = PhysicalLine.Create("copy/CUST.cpy", 4, "       05 NAME PIC X(10).", 8);
        var b = new LogicalLine.Builder();
        b.Append(copy, 7, copy.Expanded.Length - 7);
        var l = b.Build();
        Assert.Equal(new SourcePosition("copy/CUST.cpy", 4, 8), l.Locate(0));
        Assert.Equal("p.cbl", host.File);
        Assert.Equal(new SourceSpan("copy/CUST.cpy", 4, 11, 4, 15), l.LocateSpan(3, 7));
    }

    [Fact]
    public void ColumnsCountUtf16Units()
    {
        var l = Single(PhysicalLine.Create("u.cbl", 1, "\U0001F600AB", 8), 0, 4);
        Assert.Equal(3, l.Locate(2).Column);
        Assert.Equal(5, l.Locate(4).Column);
    }

    [Fact]
    public void ManySegmentsAreSearchedCorrectly()
    {
        var b = new LogicalLine.Builder();
        for (var i = 1; i <= 300; i++) b.Append(PhysicalLine.Create("m.cbl", i, "XY", 8), 0, 2);
        var l = b.Build();
        Assert.Equal(600, l.Text.Length);
        Assert.Equal(new SourcePosition("m.cbl", 1, 1), l.Locate(0));
        Assert.Equal(new SourcePosition("m.cbl", 150, 2), l.Locate(299));
        Assert.Equal(new SourcePosition("m.cbl", 300, 2), l.Locate(599));
        Assert.Equal(new SourcePosition("m.cbl", 300, 3), l.Locate(600));
    }

    [Fact]
    public void EmptyLineLocatesToItsAnchor()
    {
        var b = new LogicalLine.Builder();
        b.Anchor(new SourcePosition("e.cbl", 9, 1));
        var l = b.Build();
        Assert.Equal("", l.Text);
        Assert.Equal(new SourcePosition("e.cbl", 9, 1), l.Locate(0));
        Assert.Equal(new SourceSpan("e.cbl", 9, 1, 9, 1), l.LocateSpan(0, 0));
        Assert.Equal(new SourcePosition("", 1, 1), new LogicalLine.Builder().Build().Locate(0));
    }

    [Fact]
    public void BuilderRejectsAnOutOfRangeSlice()
    {
        var p = PhysicalLine.Create("a.cbl", 1, "ABC", 8);
        var b = new LogicalLine.Builder();
        Assert.Throws<ArgumentOutOfRangeException>(() => b.Append(p, 2, 5));
        Assert.Throws<ArgumentOutOfRangeException>(() => b.Append(p, -1, 1));
    }

    [Fact]
    public void FirstPositionOfALineIsReadableWithoutLocate()
    {
        var l = Single(PhysicalLine.Create("a.cbl", 7, "  X", 8), 2, 1);
        Assert.Equal(new SourcePosition("a.cbl", 7, 3), l.Start);
    }
}
