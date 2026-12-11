using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>
/// Phase format: fixed or free format per file, comment lines dropped, continuation lines joined with exact origin mapping, debug lines
/// applied. Linear in the size of the file: a logical line is a list of pieces of physical lines and is built once.
/// </summary>
internal static class SourceFormatter
{
    private const int DetectWindow = 200;
    private const string Fixed = "fixed", Free = "free";

    /// <summary>A piece of a logical line: a slice of a physical line, or text that is not in the file (padding of a literal).</summary>
    private sealed class Piece(PhysicalLine? line, int start, int length, string? synthetic, SourcePosition at)
    {
        public PhysicalLine? Line { get; } = line;
        public int Start { get; } = start;
        public int Length { get; set; } = length;
        public string? Synthetic { get; set; } = synthetic;
        public SourcePosition At { get; } = at;
    }

    private sealed class Pending
    {
        public List<Piece> Pieces { get; } = [];
        public bool InLiteral { get; set; }
        public char Quote { get; set; }
        public PhysicalLine? LiteralLine { get; set; }
        public int LiteralIndex { get; set; }
        public PhysicalLine? LastLine { get; set; }
        public int LastEnd { get; set; }
        public bool HasContent => Pieces.Count > 0;
    }

    public static FormattedSource Format(PhaseContext ctx, SourceFile file, DialectProfile profile)
    {
        var free = DecideFree(ctx, file, profile);
        var lines = free ? FormatFree(ctx, file, profile) : FormatFixed(ctx, file, profile);
        return new FormattedSource(file.Path, lines);
    }

    // ---- format decision

    private static bool DecideFree(PhaseContext ctx, SourceFile file, DialectProfile profile)
    {
        if (profile.SourceFormat == Fixed) return false;
        if (profile.SourceFormat == Free) return true;
        // auto: the directive first, then the heuristic; a tie goes to the profile default
        bool? directive = profile.HonorFormatDirective ? FindDirective(file) : null;
        var isFree = directive ?? Heuristic(file, profile) ?? profile.TieFormat == Free;
        var defaultFree = profile.TieFormat == Free;
        if (isFree != defaultFree && SourceState.Of(ctx).FormatDiagnosed.Add(file.Path))
        {
            var how = directive is not null ? SourceTexts.ByDirective : SourceTexts.ByHeuristic;
            ctx.Diagnostics.Add(CobolTexts.CodeFormatDetected, string.Format(SourceTexts.FormatDetected, file.Path, isFree ? Free : Fixed, how),
                new SourceSpan(file.Path, 1, 1, 1, 1));
        }
        return isFree;
    }

    /// <summary>The first <c>&gt;&gt;SOURCE FORMAT [IS] FREE|FIXED</c> directive in the first lines: true = free, false = fixed.</summary>
    private static bool? FindDirective(SourceFile file)
    {
        var seen = 0;
        foreach (var line in file.Lines)
        {
            var text = line.Expanded.AsSpan().Trim();
            if (text.IsEmpty) continue;
            if (++seen > DetectWindow) break;
            if (!text.StartsWith(">>")) continue;
            var words = text[2..].ToString().Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var i = 0;
            if (i >= words.Length || !words[i++].Equals("SOURCE", StringComparison.OrdinalIgnoreCase)) continue;
            if (i < words.Length && words[i].Equals("FORMAT", StringComparison.OrdinalIgnoreCase)) i++;
            if (i < words.Length && words[i].Equals("IS", StringComparison.OrdinalIgnoreCase)) i++;
            if (i >= words.Length) continue;
            if (words[i].Equals("FREE", StringComparison.OrdinalIgnoreCase)) return true;
            if (words[i].Equals("FIXED", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return null;
    }

    /// <summary>True = free, false = fixed, null = tie. Lines that fit the fixed rules against lines that do not, over the first non-blank lines.</summary>
    private static bool? Heuristic(SourceFile file, DialectProfile profile)
    {
        int fixedLines = 0, otherLines = 0, seen = 0;
        foreach (var line in file.Lines)
        {
            if (line.Expanded.AsSpan().IsWhiteSpace()) continue;
            if (++seen > DetectWindow) break;
            if (LooksFixed(line.Expanded, profile.Fixed)) fixedLines++; else otherLines++;
        }
        if (fixedLines == otherLines) return null;
        return otherLines > fixedLines;
    }

    private static bool LooksFixed(string s, FixedColumns cols)
    {
        for (var i = 0; i < cols.SequenceArea && i < s.Length; i++)
            if (s[i] != ' ' && !char.IsAsciiDigit(s[i])) return false;
        if (s.Length >= cols.IndicatorColumn && " *-/DdEe".IndexOf(s[cols.IndicatorColumn - 1]) < 0) return false;
        return s.AsSpan().TrimEnd().Length <= Math.Max(cols.TextEnd, 80);
    }


    // ---- fixed format

    private static List<LogicalLine> FormatFixed(PhaseContext ctx, SourceFile file, DialectProfile profile)
    {
        var cols = profile.Fixed;
        var output = new List<LogicalLine>();
        var pending = new Pending();
        var count = 0;
        foreach (var line in file.Lines)
        {
            if ((++count & 0x3FFF) == 0) ctx.Cancellation.ThrowIfCancellationRequested();
            var s = line.Expanded;
            if (s.Length < cols.IndicatorColumn) continue;
            var start = cols.IndicatorColumn;
            var end = Math.Min(s.Length, cols.TextEnd);
            if (s.AsSpan(start, Math.Max(end - start, 0)).IsWhiteSpace()) continue;
            var region = s.AsSpan(start, end - start).TrimStart();
            if (region.StartsWith(">>") || s.AsSpan().TrimStart().StartsWith(">>")) continue;
            if (profile.IgnoreSetDirectives && s.AsSpan(cols.IndicatorColumn - 1).TrimStart().StartsWith("$SET", StringComparison.OrdinalIgnoreCase)) continue;
            var indicator = s[cols.IndicatorColumn - 1];
            if (indicator is '*' or '/') continue;
            if ((indicator is 'D' or 'd') && profile.DebugLines != "code") continue;
            if (indicator == '-' && pending.HasContent)
            {
                Continue(pending, line, start, end, cols.TextEnd);
                continue;
            }
            Flush(ctx, pending, output);
            AddPiece(pending, line, start, end);
        }
        Flush(ctx, pending, output);
        return output;
    }

    private static void Continue(Pending p, PhysicalLine line, int start, int end, int textEnd)
    {
        var s = line.Expanded;
        var first = start;
        while (first < end && char.IsWhiteSpace(s[first])) first++;
        if (p.InLiteral)
        {
            var pad = textEnd - p.LastEnd;
            if (pad > 0 && p.LastLine is { } last)
            {
                var at = new SourcePosition(last.File, last.Number, last.OriginalColumn(Math.Max(p.LastEnd - 1, 0)) + (p.LastEnd > 0 ? 1 : 0));
                p.Pieces.Add(new Piece(null, 0, pad, new string(' ', pad), at));
            }
            if (s[first] is '\'' or '"') first++;
        }
        else
        {
            TrimTail(p);
        }
        AddPiece(p, line, first, end);
    }

    // ---- free format

    private static List<LogicalLine> FormatFree(PhaseContext ctx, SourceFile file, DialectProfile profile)
    {
        var output = new List<LogicalLine>();
        var pending = new Pending();
        var count = 0;
        foreach (var line in file.Lines)
        {
            if ((++count & 0x3FFF) == 0) ctx.Cancellation.ThrowIfCancellationRequested();
            var s = line.Expanded;
            var start = 0;
            var trimmed = s.AsSpan().TrimStart();
            if (trimmed.IsEmpty) continue;
            if (trimmed.StartsWith(">>"))
            {
                var isDebug = trimmed.Length > 3 && (trimmed[2] is 'D' or 'd') && char.IsWhiteSpace(trimmed[3]);
                if (!isDebug || profile.DebugLines != "code") continue;
                start = s.Length - trimmed.Length + 3;
                while (start < s.Length && char.IsWhiteSpace(s[start])) start++;
            }
            else if (profile.IgnoreSetDirectives && trimmed.StartsWith("$SET", StringComparison.OrdinalIgnoreCase)) continue;
            AddPiece(pending, line, start, s.Length);
            Flush(ctx, pending, output);
        }
        return output;
    }

    // ---- logical line assembly

    /// <summary>Scans a slice for literals and the inline comment marker, then adds the part before the comment.</summary>
    private static void AddPiece(Pending p, PhysicalLine line, int start, int end)
    {
        var s = line.Expanded;
        for (var i = start; i < end; i++)
        {
            var c = s[i];
            if (p.InLiteral)
            {
                if (c != p.Quote) continue;
                if (i + 1 < end && s[i + 1] == p.Quote) i++; else p.InLiteral = false;
            }
            else if (c is '\'' or '"')
            {
                p.InLiteral = true;
                p.Quote = c;
                p.LiteralLine = line;
                p.LiteralIndex = i;
            }
            else if (c == '*' && i + 1 < end && s[i + 1] == '>')
            {
                end = i;
                break;
            }
        }
        if (end > start) p.Pieces.Add(new Piece(line, start, end - start, null, default));
        p.LastLine = line;
        p.LastEnd = end;
    }

    private static void TrimTail(Pending p)
    {
        while (p.Pieces.Count > 0)
        {
            var piece = p.Pieces[^1];
            if (piece.Synthetic is not null)
            {
                piece.Synthetic = piece.Synthetic.TrimEnd();
                piece.Length = piece.Synthetic.Length;
            }
            else
            {
                var text = piece.Line!.Expanded;
                while (piece.Length > 0 && char.IsWhiteSpace(text[piece.Start + piece.Length - 1])) piece.Length--;
            }
            if (piece.Length > 0) return;
            p.Pieces.RemoveAt(p.Pieces.Count - 1);
        }
    }

    private static void Flush(PhaseContext ctx, Pending p, List<LogicalLine> output)
    {
        if (p.InLiteral && p.LiteralLine is { } l)
        {
            var col = l.OriginalColumn(p.LiteralIndex);
            ctx.Diagnostics.Add(CobolTexts.CodeLiteralUnterminated, SourceTexts.LiteralUnterminated, new SourceSpan(l.File, l.Number, col, l.Number, col + 1));
        }
        else TrimTail(p);
        if (p.HasContent)
        {
            var b = new LogicalLine.Builder();
            foreach (var piece in p.Pieces)
            {
                if (piece.Synthetic is not null) b.AppendSynthetic(piece.Synthetic, piece.At);
                else b.Append(piece.Line!, piece.Start, piece.Length);
            }
            output.Add(b.Build());
        }
        p.Pieces.Clear();
        p.InLiteral = false;
        p.LiteralLine = null;
        p.LastLine = null;
        p.LastEnd = 0;
    }
}
