using System.Text;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// Hand scanner (no regex, no backtracking, one pass). Tokens keep their ORIGINAL span through <see cref="LogicalLine.LocateSpan"/>.
/// <c>EXEC name ... END-EXEC</c> becomes one raw <see cref="TokenKind.ExecBlock"/> token. A picture string is one token, so a period inside
/// it (<c>9(5).99</c>) does not end the sentence.
/// </summary>
internal sealed class CobolScanner(PhaseContext ctx, ExpandedSource source)
{
    private readonly List<Token> _tokens = [];
    private readonly StringBuilder _raw = new();
    private bool _inExec;
    private SourceSpan? _execStart;
    private SourceSpan? _execLastEnd;
    private int _execFromColumnOffset;
    private int _picState;          // 0 none, 1 after PIC, 2 after PIC IS

    public TokenStream Run()
    {
        var lines = source.Lines;
        for (var i = 0; i < lines.Count; i++)
        {
            if ((i & 0x3FF) == 0 && !ctx.Budgets.CheckResources()) break;
            ctx.Cancellation.ThrowIfCancellationRequested();
            ScanLine(lines[i]);
        }
        if (_inExec) CloseExec(null, unterminated: true);
        return new TokenStream(source.Path, _tokens, source.Copies);
    }

    private void ScanLine(LogicalLine line)
    {
        var text = line.Text;
        var n = text.Length;
        var i = 0;
        if (_inExec) _execFromColumnOffset = 0;
        while (i < n)
        {
            var c = text[i];
            if (IsSoft(c))
            {
                var e = i + 1;
                while (e < n && IsSoft(text[e])) e++;       // the run is skipped once, so a long run costs linear time
                i = e;                                      // a SOFT run outside a word is white space (also inside a PIC clause)
                continue;
            }
            if (char.IsWhiteSpace(c)) { i++; continue; }

            if (_picState != 0)
            {
                var runEnd = i;
                while (runEnd < n && !char.IsWhiteSpace(text[runEnd])) runEnd++;
                if (_picState == 1 && IsWord(text, i, runEnd, "IS"))
                {
                    Emit(line, TokenKind.Word, i, runEnd);
                    _picState = 2;
                    i = runEnd;
                    continue;
                }
                _picState = 0;
                var end = runEnd;
                var trailingPeriod = end - 1 > i && text[end - 1] == '.';
                if (trailingPeriod) end--;
                Emit(line, TokenKind.Word, i, end);
                if (trailingPeriod) Emit(line, TokenKind.Period, end, end + 1);
                i = runEnd;
                continue;
            }

            if (c == '*' && i + 1 < n && text[i + 1] == '>') break;     // inline comment to the end of the line

            if (c is '\'' or '"') { i = Literal(line, i, i); continue; }

            if (IsWordChar(c) || IsStray(text, i))
            {
                var prefixEnd = LiteralPrefixEnd(text, i);
                if (prefixEnd > 0) { i = Literal(line, i, prefixEnd); continue; }
                i = WordOrNumber(line, i);
                continue;
            }

            if (c == '.') { Emit(line, TokenKind.Period, i, i + 1); i++; continue; }

            Emit(line, TokenKind.Other, i, i + 1);
            i++;
        }
        if (_inExec) _raw.Append(text, Math.Min(_execFromColumnOffset, n), Math.Max(n - _execFromColumnOffset, 0)).Append('\n');
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '-' or '_';

    /// <summary>
    /// SOFT characters: U+0085, U+2028, U+2029, U+000B and U+000C. <see cref="char.IsWhiteSpace(char)"/> is true for them, so they are white space
    /// (EBCDIC conversions end lines with NEL, listings use form feed), but <see cref="CobolText"/> replaces them (they are not line breaks in this
    /// analyzer). U+001C to U+001F are NOT white space in .NET: they are plain strays.
    /// </summary>
    internal static bool IsSoft(char c) => c is '\u0085' or '\u2028' or '\u2029' or '\u000B' or '\u000C';

    /// <summary>
    /// A character that <see cref="CobolText"/> replaces (control, C1, bidi control, lone surrogate) or U+FFFD. U+FFFD is not replaced, but the byte decoder
    /// writes it for an invalid byte, so a name with invalid bytes would be cut there like a name with a control character.
    /// </summary>
    internal static bool IsStray(string text, int i) => text[i] == '\uFFFD' || CobolText.IsBadAt(text, i);

    /// <summary>
    /// Word rule (clarification C1; one look at each character). A character continues a word when it is a letter, digit, '-' or '_', or a stray that is
    /// not white space (control, C1, bidi control, lone surrogate, U+FFFD): a stray is part of the word at the start, in the middle and at the end.
    /// A SOFT run is part of the word only BETWEEN two such characters (see <see cref="WordOrNumber"/>); at the edge of a word it stays white space,
    /// so <c>END-EXEC&lt;FF&gt;.</c> still closes the EXEC block. Space, tab, CR, LF, periods, quotes, parentheses and <c>*&gt;</c> end a word.
    /// </summary>
    private static bool ContinuesWord(string text, int j) => IsWordChar(text[j]) || (IsStray(text, j) && !char.IsWhiteSpace(text[j]));

    private static bool IsWord(string text, int start, int end, string word) =>
        end - start == word.Length && string.Compare(text, start, word, 0, word.Length, StringComparison.OrdinalIgnoreCase) == 0;

    /// <summary>When a literal prefix (X, N, Z, B, G, H, NX, BX, GX) sits directly before a quote, the index of that quote; else 0.</summary>
    private static int LiteralPrefixEnd(string text, int i)
    {
        var j = i;
        while (j < text.Length && j - i < 2 && "XNZBGHxnzbgh".IndexOf(text[j]) >= 0) j++;
        return j > i && j < text.Length && text[j] is '\'' or '"' ? j : 0;
    }

    private int Literal(LogicalLine line, int start, int quoteAt)
    {
        var text = line.Text;
        var q = text[quoteAt];
        var j = quoteAt + 1;
        while (j < text.Length)
        {
            if (text[j] == q)
            {
                if (j + 1 < text.Length && text[j + 1] == q) { j += 2; continue; }
                j++;
                break;
            }
            j++;
        }
        // An unterminated literal ends at the end of the line. The Format phase reports it (once), not the scanner.
        Emit(line, TokenKind.Literal, start, j);
        return j;
    }

    private int WordOrNumber(LogicalLine line, int start)
    {
        var text = line.Text;
        var j = start;
        var allDigits = true;
        while (j < text.Length)
        {
            if (IsSoft(text[j]))
            {
                var e = j + 1;
                while (e < text.Length && IsSoft(text[e])) e++;   // the whole run is looked at once
                if (e >= text.Length || !ContinuesWord(text, e)) break;   // at the edge of the word: white space, left for ScanLine
                allDigits = false;
                j = e;
                continue;
            }
            if (!ContinuesWord(text, j)) break;
            if (!char.IsAsciiDigit(text[j])) allDigits = false;
            j++;
        }
        if (allDigits && j + 1 < text.Length && text[j] == '.' && char.IsAsciiDigit(text[j + 1]))
        {
            j++;
            while (j < text.Length && char.IsAsciiDigit(text[j])) j++;
        }
        var kind = allDigits ? TokenKind.Number : TokenKind.Word;
        if (kind == TokenKind.Word && (IsWord(text, start, j, "PIC") || IsWord(text, start, j, "PICTURE")) && !_inExec) _picState = 1;
        if (!_inExec && kind == TokenKind.Word && IsWord(text, start, j, "EXEC") && StartsExec(line, start, j)) return j;
        Emit(line, kind, start, j);
        return j;
    }

    private bool StartsExec(LogicalLine line, int start, int end)
    {
        _inExec = true;
        _raw.Clear();
        _execStart = line.LocateSpan(start, end);
        _execLastEnd = _execStart;
        _execFromColumnOffset = start;
        return true;
    }

    /// <summary>Emits a token, or adds it to the raw EXEC block. Returns its span.</summary>
    private SourceSpan Emit(LogicalLine line, TokenKind kind, int start, int end)
    {
        var span = line.LocateSpan(start, end);
        if (_inExec)
        {
            if (kind == TokenKind.Word && IsWord(line.Text, start, end, "END-EXEC"))
            {
                _raw.Append(line.Text, _execFromColumnOffset, end - _execFromColumnOffset);
                _execLastEnd = span;
                CloseExec(span, unterminated: false);
                return span;
            }
            if (kind == TokenKind.Word && IsDivisionStart(line.Text, start, end))
            {
                // An unterminated block ends before the next division. Re-scan the division words as ordinary tokens.
                CloseExec(null, unterminated: true);
                _tokens.Add(new Token(kind, line.Text[start..end], span));
                return span;
            }
            _execLastEnd = span;
            return span;
        }
        _tokens.Add(new Token(kind, line.Text[start..end], span));
        return span;
    }

    private static bool IsDivisionStart(string text, int start, int end)
    {
        if (!(IsWord(text, start, end, "IDENTIFICATION") || IsWord(text, start, end, "ENVIRONMENT") || IsWord(text, start, end, "DATA")
              || IsWord(text, start, end, "PROCEDURE"))) return false;
        var j = end;
        while (j < text.Length && char.IsWhiteSpace(text[j])) j++;
        var k = j;
        while (k < text.Length && IsWordChar(text[k])) k++;
        return IsWord(text, j, k, "DIVISION");
    }

    private void CloseExec(SourceSpan? endToken, bool unterminated)
    {
        var start = _execStart!;
        var last = endToken ?? _execLastEnd ?? start;
        var span = last.FilePath == start.FilePath
            ? new SourceSpan(start.FilePath, start.StartLine, start.StartColumn, last.EndLine, last.EndColumn)
            : start;
        var rawText = _raw.ToString();
        if (unterminated)
        {
            rawText = rawText.TrimEnd();
            // the raw text of the line that holds the division word is cut at the division word by the caller
            ctx.Diagnostics.Add(CobolTexts.CodeExecUnterminated, SyntaxTexts.ExecUnterminated, start);
        }
        _tokens.Add(new Token(TokenKind.ExecBlock, rawText, span));
        _inExec = false;
        _raw.Clear();
        _execStart = null;
        _execLastEnd = null;
    }
}
