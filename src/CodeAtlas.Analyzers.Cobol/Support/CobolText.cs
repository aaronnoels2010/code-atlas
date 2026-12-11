using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace CodeAtlas.Analyzers.Cobol.Support;

/// <summary>
/// The ONE sanitizer for text that comes from COBOL source (contract section 6). Every id, name, facet and message goes through it.
/// C0, C1, DEL, U+2028, U+2029, the bidirectional controls and lone surrogates become U+FFFD. An id longer than 2,048 characters, or changed by cleaning,
/// ends with <c>~</c> and 8 hex digits of the SHA-256 of the original text, so two different dirty ids stay different.
/// </summary>
internal static class CobolText
{
    public const int MaxId = 2048, IdCut = 2039, MaxName = 512, MaxMessage = 2048;
    private const char Replacement = '�';
    private const char LineSeparator = (char)0x2028, ParagraphSeparator = (char)0x2029;

    /// <summary>Replaces bad characters only. No cut.</summary>
    public static string Clean(string? text) => CleanCore(text ?? "", out _);

    public static string Id(string? text) => Id(text, out _);

    /// <summary>
    /// The id. <paramref name="cut"/> is true when characters were lost to the cap (the body was shortened to make room for the hash), false when the id
    /// is whole, cleaned or not. A cut at an inner part always cuts the id that holds it, so the flag of the outermost call is enough.
    /// </summary>
    public static string Id(string? text, out bool cut)
    {
        var original = text ?? "";
        var cleaned = CleanCore(original, out var changed);
        cut = false;
        if (!changed && cleaned.Length <= MaxId) return cleaned;
        var body = cleaned.Length + 9 <= MaxId ? cleaned : Cut(cleaned, IdCut);
        cut = body.Length < cleaned.Length;
        return body + "~" + Hash(original);
    }

    public static string Name(string? text) => Cut(Clean(text), MaxName);

    public static string Facet(string? text) => Cut(Clean(text), MaxName);

    public static string Message(string? text) => Cut(Clean(text), MaxMessage);

    /// <summary>U+202A to U+202E, U+2066 to U+2069, U+200E, U+200F and U+061C: they reorder text on screen.</summary>
    private static bool IsBidi(char c) => c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200E' or '\u200F' or '\u061C';

    /// <summary>True when the character at <paramref name="i"/> is one that cleaning replaces: a control, U+2028, U+2029, a bidirectional control or a lone surrogate.</summary>
    public static bool IsBadAt(string text, int i)
    {
        var c = text[i];
        if (char.IsHighSurrogate(c)) return !(i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]));
        if (char.IsLowSurrogate(c)) return !(i > 0 && char.IsHighSurrogate(text[i - 1]));
        return IsBadChar(c);
    }

    private static bool IsBadChar(char c) => c < 0x20 || (c >= 0x7F && c <= 0x9F) || c == LineSeparator || c == ParagraphSeparator || IsBidi(c);

    private static string CleanCore(string text, out bool changed)
    {
        changed = false;
        StringBuilder? sb = null;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var bad = IsBadChar(c);
            var pair = false;
            if (!bad && char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) pair = true;
                else bad = true;
            }
            if (bad && sb is null) { sb = new StringBuilder(text.Length); sb.Append(text, 0, i); }
            if (bad) { changed = true; sb!.Append(Replacement); }
            else
            {
                sb?.Append(c);
                if (pair) { i++; sb?.Append(text[i]); }
            }
        }
        return sb?.ToString() ?? text;
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max) return text;
        var end = max;
        if (char.IsHighSurrogate(text[end - 1])) end--;     // never split a surrogate pair
        return text[..end];
    }

    private static string Hash(string original) =>
        Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(original.AsSpan())))[..8].ToLowerInvariant();
}
