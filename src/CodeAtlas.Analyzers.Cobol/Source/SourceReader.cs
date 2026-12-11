using System.Text;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>Phase read: bytes to physical lines. Never throws for file content; a problem is a diagnostic and a null result.</summary>
internal static class SourceReader
{
    private const int SampleBytes = 8192;
    private static readonly UTF8Encoding Utf8 = new(false, false);

    public static SourceFile? Read(PhaseContext ctx, string path, DialectProfile profile)
    {
        var state = SourceState.Of(ctx);
        var key = (path, profile.TabStop);
        if (state.Reads.TryGetValue(key, out var cached)) return cached;
        var result = ReadCore(ctx, state, path, profile);
        state.Reads[key] = result;
        return result;
    }

    private static SourceFile? ReadCore(PhaseContext ctx, SourceState state, string path, DialectProfile profile)
    {
        if (!state.InWorkOrder(path))
        {
            ctx.Diagnostics.Add(CobolTexts.CodeElementDropped, string.Format(SourceTexts.FileNotInOrder, path));
            return null;
        }
        byte[]? bytes = null;
        try
        {
            var full = ctx.Order.ResolvePath(path);
            var size = new FileInfo(full).Length;
            if (!ctx.Budgets.Within(BudgetKind.FileBytes, size, path)) return null;
            if (!ctx.Budgets.TryAdd(BudgetKind.TotalBytes, size)) return null;
            bytes = ReadBounded(full, size);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ctx.Diagnostics.Add(CobolTexts.CodeElementDropped, string.Format(SourceTexts.FileUnreadable, path));
            return null;
        }
        if (LooksBinary(bytes))
        {
            ctx.Diagnostics.Add(CobolTexts.CodeFileBinary, string.Format(SourceTexts.FileBinary, path));
            return null;
        }
        return Split(ctx, path, Utf8.GetString(bytes), profile.TabStop);
    }

    private static byte[] ReadBounded(string full, long size)
    {
        using var stream = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.Read);
        var buffer = new byte[size];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = stream.Read(buffer, read, buffer.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read == buffer.Length ? buffer : buffer[..read];
    }

    /// <summary>A NUL byte, or at least 32 control characters that are more than 30% of the first bytes.</summary>
    private static bool LooksBinary(byte[] bytes)
    {
        var n = Math.Min(bytes.Length, SampleBytes);
        var control = 0;
        for (var i = 0; i < n; i++)
        {
            var b = bytes[i];
            if (b == 0) return true;
            if (b < 0x20 && b != (byte)'\t' && b != (byte)'\r' && b != (byte)'\n' && b != 0x0C && b != 0x1A) control++;
        }
        return control >= 32 && control * 10 > n * 3;
    }

    /// <summary>Splits on CR, LF and CRLF (one break each). NEL, U+2028 and U+2029 are not breaks.</summary>
    private static SourceFile Split(PhaseContext ctx, string path, string text, int tabStop)
    {
        var hadBom = text.Length > 0 && text[0] == '﻿';
        var lines = new List<PhysicalLine>();
        var start = 0;
        var number = 0;
        var i = 0;
        while (start < text.Length)
        {
            while (i < text.Length && text[i] != '\r' && text[i] != '\n') i++;
            number++;
            if (!ctx.Budgets.Within(BudgetKind.LinesPerFile, number, path)) break;
            lines.Add(PhysicalLine.Create(path, number, text.Substring(start, i - start), tabStop, number == 1));
            if ((number & 0x3FFF) == 0) ctx.Cancellation.ThrowIfCancellationRequested();
            if (i < text.Length && text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
            i++;
            start = i;
        }
        return new SourceFile(path, lines, hadBom);
    }
}
