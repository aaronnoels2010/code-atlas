using System.Text;

namespace CodeAtlas.Analyzers.Cobol.Model;

/// <summary>
/// One physical line of an original file, with tabs expanded for column logic. <see cref="Expanded"/> is what the format phase slices;
/// <see cref="OriginalColumn"/> maps an index of it back to the 1-based UTF-16 column of the original line (BOM not counted).
/// </summary>
internal sealed class PhysicalLine
{
    private readonly int[]? _columns;   // null when the line has no tab: the column is index + 1

    private PhysicalLine(string file, int number, string original, string expanded, int[]? columns)
    {
        File = file;
        Number = number;
        Original = original;
        Expanded = expanded;
        _columns = columns;
    }

    public string File { get; }
    /// <summary>1-based line number in the original file.</summary>
    public int Number { get; }
    /// <summary>The line text without line break and without a leading BOM (first line).</summary>
    public string Original { get; }
    public string Expanded { get; }

    /// <summary>
    /// Creates a line. A leading U+FEFF is dropped when <paramref name="isFirstLine"/> is true. Each tab becomes spaces up to the next
    /// multiple of <paramref name="tabStop"/> (1 to 16); every space of a tab maps to the column of the tab.
    /// </summary>
    public static PhysicalLine Create(string file, int number, string text, int tabStop, bool isFirstLine = false)
    {
        var original = isFirstLine && text.Length > 0 && text[0] == '﻿' ? text[1..] : text;
        if (original.IndexOf('\t') < 0) return new PhysicalLine(file, number, original, original, null);
        var stop = Math.Clamp(tabStop, 1, 16);
        var sb = new StringBuilder(original.Length + 16);
        var cols = new List<int>(original.Length + 16);
        for (var i = 0; i < original.Length; i++)
        {
            if (original[i] == '\t')
            {
                var n = stop - sb.Length % stop;
                for (var k = 0; k < n; k++) { sb.Append(' '); cols.Add(i + 1); }
            }
            else { sb.Append(original[i]); cols.Add(i + 1); }
        }
        return new PhysicalLine(file, number, original, sb.ToString(), cols.ToArray());
    }

    /// <summary>Original 1-based column of the character at <paramref name="expandedIndex"/>.</summary>
    public int OriginalColumn(int expandedIndex) => _columns is null ? expandedIndex + 1 : _columns[expandedIndex];

    internal int[]? SliceColumns(int start, int length) => _columns?.AsSpan(start, length).ToArray();
}
