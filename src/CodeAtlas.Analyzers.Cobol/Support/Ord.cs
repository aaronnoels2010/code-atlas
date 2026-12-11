namespace CodeAtlas.Analyzers.Cobol.Support;

/// <summary>Deterministic helpers: ordinal comparison and sorting, invariant upper case. No culture, no dictionary order.</summary>
internal static class Ord
{
    public static string Upper(string text) => text.ToUpperInvariant();

    public static int Compare(string? a, string? b) => string.CompareOrdinal(a, b);

    /// <summary>Stable ordinal sort by a string key.</summary>
    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, string> key) =>
        items.OrderBy(key, StringComparer.Ordinal).ToList();

    /// <summary>Stable ordinal sort by two string keys.</summary>
    public static List<T> Sort<T>(IEnumerable<T> items, Func<T, string> key, Func<T, string> thenKey) =>
        items.OrderBy(key, StringComparer.Ordinal).ThenBy(thenKey, StringComparer.Ordinal).ToList();

    public static List<string> SortedDistinct(IEnumerable<string> items) =>
        items.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();
}
