using System.Diagnostics;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class ScannerTests
{
    private static TokenStream Scan(params string[] lines) => SyntaxKit.Scan("a.cbl", lines);

    [Fact]
    public void NamesNumbersPeriodsAndPunctuation()
    {
        var s = Scan("MOVE A-B TO C(3).");
        Assert.Equal(new[] { TokenKind.Word, TokenKind.Word, TokenKind.Word, TokenKind.Word, TokenKind.Other, TokenKind.Number, TokenKind.Other, TokenKind.Period },
            s.Tokens.Select(t => t.Kind));
        Assert.Equal("MOVE A-B TO C ( 3 ) .", SyntaxKit.Words(s));
    }

    [Fact]
    public void TokensCarryExactSpansWithExclusiveEnd()
    {
        var s = Scan("    PERFORM STEP-A.");
        Assert.Equal(new SourceSpan("a.cbl", 1, 5, 1, 12), s.Tokens[0].Span);
        Assert.Equal(new SourceSpan("a.cbl", 1, 13, 1, 19), s.Tokens[1].Span);
        Assert.Equal(new SourceSpan("a.cbl", 1, 19, 1, 20), s.Tokens[2].Span);
    }

    [Fact]
    public void TokensKeepTheOriginFileOfTheirLine()
    {
        var source = SyntaxKit.Mixed("a.cbl", ("a.cbl", 3, "01 A."), ("copy/B.cpy", 7, "   05 B PIC X."));
        var s = ScanSource(source);
        Assert.Equal("a.cbl", s.Tokens[0].Span.FilePath);
        var b = s.Tokens.First(t => t.Text == "B");
        Assert.Equal(new SourceSpan("copy/B.cpy", 7, 7, 7, 8), b.Span);
    }

    private static TokenStream ScanSource(ExpandedSource source)
    {
        var ctx = SyntaxKit.Context(out _);
        return SyntaxPhases.Scan(ctx, source, SyntaxKit.Profile);
    }

    [Theory]
    [InlineData("'ABC'")]
    [InlineData("\"ABC\"")]
    [InlineData("'IT''S'")]
    [InlineData("\"SAY \"\"HI\"\"\"")]
    [InlineData("X'F0F1'")]
    [InlineData("N'ABC'")]
    [InlineData("Z'ABC'")]
    [InlineData("NX'00C1'")]
    [InlineData("x'f0'")]
    public void EachLiteralFormIsOneToken(string literal)
    {
        var s = Scan("CALL " + literal + " USING A.");
        Assert.Equal(TokenKind.Literal, s.Tokens[1].Kind);
        Assert.Equal(literal, s.Tokens[1].Text);
        Assert.Equal("USING", s.Tokens[2].Text);
    }

    [Fact]
    public void LiteralHoldsPeriodsAndSpaces()
    {
        var s = Scan("DISPLAY 'A. B.  C'.");
        Assert.Equal(TokenKind.Literal, s.Tokens[1].Kind);
        Assert.Equal(TokenKind.Period, s.Tokens[2].Kind);
    }

    [Fact]
    public void UnterminatedLiteralEndsAtTheEndOfTheLineAndTheScannerGivesNoDiagnostic()
    {
        var s = SyntaxKit.Scan("a.cbl", out var diagnostics, "DISPLAY 'OPEN.", "STOP RUN.");
        Assert.Empty(diagnostics.ToList());   // the Format phase reports it, once
        Assert.Equal(TokenKind.Literal, s.Tokens[1].Kind);
        Assert.Equal("STOP", s.Tokens[2].Text);
    }

    [Fact]
    public void DecimalNumberIsOneTokenAndAPeriodAfterANumberEndsTheSentence()
    {
        var s = Scan("ADD 1.5 TO X. ADD 2.");
        Assert.Equal("ADD 1.5 TO X . ADD 2 .", SyntaxKit.Words(s));
        Assert.Equal(TokenKind.Number, s.Tokens[1].Kind);
    }

    [Fact]
    public void WordStartingWithDigitsIsAWordAndPureDigitsAreANumber()
    {
        var s = Scan("0100-INIT. 9999.");
        Assert.Equal(TokenKind.Word, s.Tokens[0].Kind);
        Assert.Equal(TokenKind.Number, s.Tokens[2].Kind);
    }

    [Fact]
    public void PictureStringWithAPeriodIsOneToken()
    {
        var s = Scan("05 A PIC 9(5).99.", "05 B PICTURE IS ZZ,ZZ9.99 COMP-3.");
        Assert.Contains(s.Tokens, t => t.Text == "9(5).99" && t.Kind == TokenKind.Word);
        Assert.Contains(s.Tokens, t => t.Text == "ZZ,ZZ9.99");
        Assert.Equal(2, s.Tokens.Count(t => t.Kind == TokenKind.Period));
    }

    [Fact]
    public void PictureStringEndingInAPeriodGivesAPeriodToken()
    {
        var s = Scan("05 A PIC X(10).");
        Assert.Equal("05 A PIC X(10) .", SyntaxKit.Words(s));
        Assert.Equal(new SourceSpan("a.cbl", 1, 15, 1, 16), s.Tokens[^1].Span);
    }

    [Fact]
    public void InlineCommentIsSkipped()
    {
        var s = Scan("PERFORM A *> PERFORM NOWHERE", "PERFORM B.");
        Assert.DoesNotContain(s.Tokens, t => t.Text == "NOWHERE");
        Assert.Contains(s.Tokens, t => t.Text == "B");
    }

    [Fact]
    public void ExecBlockIsOneRawTokenWithAMultiLineSpan()
    {
        var s = Scan("    EXEC SQL", "      SELECT A FROM T", "    END-EXEC.");
        Assert.Equal(2, s.Tokens.Count);
        var block = s.Tokens[0];
        Assert.Equal(TokenKind.ExecBlock, block.Kind);
        Assert.StartsWith("EXEC SQL", block.Text);
        Assert.EndsWith("END-EXEC", block.Text);
        Assert.Contains("SELECT A FROM T", block.Text);
        Assert.Equal(new SourceSpan("a.cbl", 1, 5, 3, 13), block.Span);
        Assert.Equal(TokenKind.Period, s.Tokens[1].Kind);
    }

    [Fact]
    public void ExecKeywordsAreCaseInsensitiveAndAnEndExecInAStringDoesNotCloseTheBlock()
    {
        var s = Scan("exec sql select 'END-EXEC' from t end-exec.");
        Assert.Equal(TokenKind.ExecBlock, s.Tokens[0].Kind);
        Assert.Contains("'END-EXEC' from t", s.Tokens[0].Text);
        Assert.Equal(2, s.Tokens.Count);
    }

    [Fact]
    public void UnterminatedExecAtTheEndOfTheFile()
    {
        var s = SyntaxKit.Scan("a.cbl", out var diagnostics, "MOVE A TO B.", "EXEC SQL SELECT A", "FROM T");
        var d = Assert.Single(diagnostics.ToList());
        Assert.Equal("cobol.exec-unterminated", d.Code);
        Assert.Equal(2, d.Span!.StartLine);
        var block = s.Tokens.Last();
        Assert.Equal(TokenKind.ExecBlock, block.Kind);
        Assert.Equal(3, block.Span.EndLine);
    }

    [Fact]
    public void UnterminatedExecEndsAtTheNextDivision()
    {
        var s = SyntaxKit.Scan("a.cbl", out var diagnostics, "PROCEDURE DIVISION.", "EXEC SQL SELECT A", "DATA DIVISION.", "WORKING-STORAGE SECTION.");
        Assert.Equal("cobol.exec-unterminated", Assert.Single(diagnostics.ToList()).Code);
        var block = s.Tokens.Single(t => t.Kind == TokenKind.ExecBlock);
        Assert.DoesNotContain("DIVISION", block.Text);
        Assert.Equal(2, block.Span.EndLine);
        Assert.Equal("PROCEDURE DIVISION . <EXEC> DATA DIVISION . WORKING-STORAGE SECTION .", SyntaxKit.Words(s));
    }

    [Fact]
    public void CopiesOfTheSourceAreKept()
    {
        var copy = new CopyReference("X", "a.cbl", new SourceSpan("a.cbl", 1, 1, 1, 8), "copy/X.cpy", false, []);
        var ctx = SyntaxKit.Context(out _);
        var s = SyntaxPhases.Scan(ctx, new ExpandedSource("a.cbl", SyntaxKit.Lines("a.cbl", "A."), [copy]), SyntaxKit.Profile);
        Assert.Same(copy, Assert.Single(s.Copies));
    }

    [Fact]
    public void ControlCharactersAndLoneSurrogatesNeverThrow()
    {
        var s = Scan("MOVE \u0001A\ud800 TO \udc00B\u0085C.", "DISPLAY '\ud800\u2028'.");
        Assert.NotEmpty(s.Tokens);
    }

    [Fact]
    public void HundredThousandTokensScanInLinearTime()
    {
        var lines = Enumerable.Range(0, 20_000).Select(i => "MOVE A-" + i + " TO B(1).").ToArray();
        var sw = Stopwatch.StartNew();
        var s = Scan(lines);
        sw.Stop();
        Assert.Equal(20_000 * 8, s.Tokens.Count);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"took {sw.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void ScanIsDeterministic()
    {
        var a = Scan("A B 'C'.", "EXEC SQL X END-EXEC.");
        var b = Scan("A B 'C'.", "EXEC SQL X END-EXEC.");
        Assert.Equal(a.Tokens, b.Tokens);
    }
}
