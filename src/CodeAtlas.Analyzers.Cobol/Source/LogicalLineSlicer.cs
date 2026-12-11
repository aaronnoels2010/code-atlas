using CodeAtlas.Analyzers.Cobol.Model;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>
/// Cuts ranges out of a <see cref="LogicalLine"/> and appends them to a builder, keeping the exact original position of every
/// character. The model has no slice operation, so each piece is rebuilt from the segment data (columns stay original).
/// </summary>
internal static class LogicalLineSlicer
{
    public static LogicalLine Slice(LogicalLine line, int start, int end)
    {
        var b = new LogicalLine.Builder();
        Append(b, line, start, end);
        return b.Build();
    }

    /// <summary>Appends the characters [start, end) of <paramref name="line"/> to <paramref name="b"/>.</summary>
    public static void Append(LogicalLine.Builder b, LogicalLine line, int start, int end)
    {
        start = Math.Max(start, 0);
        end = Math.Min(end, line.Text.Length);
        if (start >= end)
        {
            if (line.Text.Length == 0 || start > 0) return;
        }
        var segments = line.Segments;
        for (var i = FirstSegment(segments, start); i < segments.Count; i++)
        {
            var seg = segments[i];
            if (seg.Start >= end) break;
            var a = Math.Max(start, seg.Start);
            var z = Math.Min(end, seg.Start + seg.Length);
            if (a < z) AppendSegmentPart(b, line, seg, a, z);
        }
    }

    private static int FirstSegment(IReadOnlyList<LineSegment> segments, int offset)
    {
        int lo = 0, hi = segments.Count - 1;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) >>> 1;
            if (segments[mid].Start <= offset) lo = mid; else hi = mid - 1;
        }
        return Math.Max(lo, 0);
    }

    private static void AppendSegmentPart(LogicalLine.Builder b, LogicalLine line, LineSegment seg, int a, int z)
    {
        var text = line.Text;
        if (seg.Synthetic)
        {
            b.AppendSynthetic(text.Substring(a, z - a), new SourcePosition(seg.File, seg.Line, seg.FirstColumn));
            return;
        }
        if (seg.Columns is null)
        {
            AppendRun(b, line, seg, a, z, seg.FirstColumn + (a - seg.Start));
            return;
        }
        // tab expanded text: split into runs of consecutive columns (each space of a tab has its own run)
        var runStart = a;
        for (var i = a + 1; i <= z; i++)
        {
            if (i < z && seg.Columns[i - seg.Start] == seg.Columns[i - 1 - seg.Start] + 1) continue;
            AppendRun(b, line, seg, runStart, i, seg.Columns[runStart - seg.Start]);
            runStart = i;
        }
    }

    private static void AppendRun(LogicalLine.Builder b, LogicalLine line, LineSegment seg, int a, int z, int firstColumn)
    {
        var text = line.Text;
        var stand = StandIns.For(line)?.GetValueOrDefault((seg.File, seg.Line));
        if (stand is not null)
        {
            b.Append(stand, firstColumn - 1, z - a);
            return;
        }
        // a stand-in physical line whose index i maps to column i + 1 (the slow path: a tab in the text, or a column with two characters)
        var one = PhysicalLine.Create(seg.File, seg.Line, new string(' ', firstColumn - 1) + text.Substring(a, z - a), 8);
        b.Append(one, firstColumn - 1, z - a);
    }

    /// <summary>
    /// One stand-in physical line per original (file, line) of a logical line, built once per logical line: index i maps to column i + 1.
    /// Without it every piece would copy a padding of "column" characters, which is quadratic for a long line cut in many pieces.
    /// The last logical line is cached; the cache is per thread.
    /// </summary>
    private static class StandIns
    {
        [ThreadStatic] private static LogicalLine? _line;
        [ThreadStatic] private static Dictionary<(string File, int Line), PhysicalLine>? _byOrigin;

        /// <summary>The stand-ins of <paramref name="line"/>, or null when the line must take the slow path.</summary>
        public static Dictionary<(string File, int Line), PhysicalLine>? For(LogicalLine line)
        {
            if (ReferenceEquals(_line, line)) return _byOrigin;
            _line = line;
            return _byOrigin = Build(line);
        }

        private static Dictionary<(string File, int Line), PhysicalLine>? Build(LogicalLine line)
        {
            var text = line.Text;
            if (text.Contains('\t')) return null;
            var widths = new Dictionary<(string, int), int>();
            foreach (var seg in line.Segments)
            {
                if (seg.Synthetic || seg.Length == 0) continue;
                var max = seg.Columns is null ? seg.FirstColumn + seg.Length - 1 : MaxOf(seg.Columns);
                var key = (seg.File, seg.Line);
                widths[key] = widths.TryGetValue(key, out var w) ? Math.Max(w, max) : max;
            }
            var chars = new Dictionary<(string, int), (char[] Text, bool[] Set)>();
            foreach (var (key, w) in widths)
            {
                var t = new char[w];
                Array.Fill(t, ' ');
                chars[key] = (t, new bool[w]);
            }
            foreach (var seg in line.Segments)
            {
                if (seg.Synthetic || seg.Length == 0) continue;
                var (t, set) = chars[(seg.File, seg.Line)];
                for (var k = 0; k < seg.Length; k++)
                {
                    var col = (seg.Columns is null ? seg.FirstColumn + k : seg.Columns[k]) - 1;
                    var c = text[seg.Start + k];
                    if (set[col] && t[col] != c) return null;
                    t[col] = c;
                    set[col] = true;
                }
            }
            var result = new Dictionary<(string File, int Line), PhysicalLine>();
            foreach (var (key, (t, _)) in chars) result[key] = PhysicalLine.Create(key.Item1, key.Item2, new string(t), 8);
            return result;
        }

        private static int MaxOf(int[] columns)
        {
            var max = 0;
            foreach (var c in columns) if (c > max) max = c;
            return max;
        }
    }
}
