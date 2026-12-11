using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Model;

/// <summary>A run of <see cref="Length"/> characters of a logical line that came from one place.</summary>
/// <param name="Start">Offset in the logical text.</param>
/// <param name="Columns">Original column of each character, or null when the columns count up from <paramref name="FirstColumn"/>.</param>
/// <param name="Synthetic">True for text that is not in the file (a REPLACING result): every character maps to the one position.</param>
internal sealed record LineSegment(int Start, int Length, string File, int Line, int FirstColumn, int[]? Columns, bool Synthetic);

/// <summary>
/// Text for the scanner, built from pieces of physical lines (a joined continuation, an expanded COPY, a REPLACING result).
/// <see cref="Locate"/> gives the exact original file, line and column of any offset. Immutable after <see cref="Builder.Build"/>.
/// </summary>
internal sealed class LogicalLine
{
    private static readonly SourcePosition Nowhere = new("", 1, 1);

    private readonly SourcePosition _anchor;

    private LogicalLine(string text, IReadOnlyList<LineSegment> segments, SourcePosition anchor)
    {
        Text = text;
        Segments = segments;
        _anchor = anchor;
    }

    public string Text { get; }
    public IReadOnlyList<LineSegment> Segments { get; }

    /// <summary>The original position of the first character (or the anchor of an empty line).</summary>
    public SourcePosition Start => Locate(0);

    /// <summary>
    /// Original position of the character at <paramref name="offset"/>. An offset at or past the end gives the position after the last
    /// character (an exclusive end). A negative offset gives the first position.
    /// </summary>
    public SourcePosition Locate(int offset)
    {
        if (Segments.Count == 0) return _anchor;
        if (offset < 0) offset = 0;
        if (offset >= Text.Length) return After(Segments[^1]);
        return At(Segments[Find(offset)], offset);
    }

    /// <summary>The span of [start, endExclusive) in original coordinates. The end column is exclusive.</summary>
    public SourceSpan LocateSpan(int start, int endExclusive)
    {
        var s = Locate(start);
        SourcePosition e;
        if (endExclusive <= start || Segments.Count == 0) e = s;
        else if (endExclusive >= Text.Length) e = After(Segments[^1]);
        else
        {
            var seg = Segments[Find(endExclusive - 1)];
            var last = At(seg, endExclusive - 1);
            e = seg.Synthetic ? last : last with { Column = last.Column + 1 };
        }
        return new SourceSpan(s.File, s.Line, s.Column, e.Line, e.Column);
    }

    private int Find(int offset)
    {
        int lo = 0, hi = Segments.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >>> 1;
            if (Segments[mid].Start <= offset) lo = mid; else hi = mid - 1;
        }
        return lo;
    }

    private static SourcePosition At(LineSegment seg, int offset)
    {
        if (seg.Synthetic) return new SourcePosition(seg.File, seg.Line, seg.FirstColumn);
        var i = offset - seg.Start;
        return new SourcePosition(seg.File, seg.Line, seg.Columns is null ? seg.FirstColumn + i : seg.Columns[i]);
    }

    private static SourcePosition After(LineSegment seg)
    {
        var last = At(seg, seg.Start + Math.Max(seg.Length - 1, 0));
        return seg.Synthetic || seg.Length == 0 ? last : last with { Column = last.Column + 1 };
    }

    /// <summary>Collects pieces in order. Not thread-safe.</summary>
    public sealed class Builder
    {
        private readonly StringBuilder _text = new();
        private readonly List<LineSegment> _segments = [];
        private SourcePosition? _anchor;

        /// <summary>Current length of the text.</summary>
        public int Length => _text.Length;

        /// <summary>Sets the position that an empty line locates to.</summary>
        public void Anchor(SourcePosition position) => _anchor = position;

        /// <summary>Appends <paramref name="length"/> characters from index <paramref name="start"/> of <see cref="PhysicalLine.Expanded"/>.</summary>
        public void Append(PhysicalLine line, int start, int length)
        {
            if (start < 0 || length < 0 || start + length > line.Expanded.Length) throw new ArgumentOutOfRangeException(nameof(length));
            _anchor ??= new SourcePosition(line.File, line.Number, line.OriginalColumn(Math.Min(start, Math.Max(line.Expanded.Length - 1, 0))));
            if (length == 0) return;
            _segments.Add(new LineSegment(_text.Length, length, line.File, line.Number, line.OriginalColumn(start), line.SliceColumns(start, length), false));
            _text.Append(line.Expanded, start, length);
        }

        /// <summary>Appends text that is not in the file. Every character maps to <paramref name="at"/>.</summary>
        public void AppendSynthetic(string text, SourcePosition at)
        {
            _anchor ??= at;
            if (text.Length == 0) return;
            _segments.Add(new LineSegment(_text.Length, text.Length, at.File, at.Line, at.Column, null, true));
            _text.Append(text);
        }

        public LogicalLine Build() => new(_text.ToString(), _segments.ToArray(), _anchor ?? Nowhere);
    }
}
