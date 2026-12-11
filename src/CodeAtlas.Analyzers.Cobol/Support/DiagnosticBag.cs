using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Support;

/// <summary>Collects diagnostics. Every message and span path goes through <see cref="CobolText"/>. At most 200 per code; the rest are counted in <see cref="Dropped"/>.</summary>
internal sealed class DiagnosticBag
{
    public const int MaxPerCode = 200;

    private readonly List<Diagnostic> _items = [];
    private readonly Dictionary<string, int> _perCode = new(StringComparer.Ordinal);

    public int Dropped { get; private set; }

    public void Add(string code, string message, SourceSpan? span = null)
    {
        _perCode.TryGetValue(code, out var n);
        if (n >= MaxPerCode) { Dropped++; return; }
        _perCode[code] = n + 1;
        var clean = span is null ? null : span with { FilePath = CobolText.Id(span.FilePath) };
        _items.Add(new Diagnostic(code, CobolText.Message(message), clean, CobolTexts.Extractor));
    }

    /// <summary>Diagnostics in insertion order.</summary>
    public IReadOnlyList<Diagnostic> ToList() => _items;
}
