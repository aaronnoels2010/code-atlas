using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Support;

public enum BudgetKind
{
    FileBytes, TotalBytes, LinesPerFile, LogicalLines, CopyDepth, CopiesPerFile, DataItemsPerProgram, ParagraphsPerProgram,
    Nodes, Edges, AnswerBytes, WallClock, Heap,
}

/// <summary>All budgets of contract section 6 in one place.</summary>
internal static class Budgets
{
    public const long FileBytes = 1024 * 1024;
    public const long TotalBytes = 32L * 1024 * 1024;
    public const long LinesPerFile = 200_000;
    public const long LogicalLines = 2_000_000;
    public const long CopyDepth = 16;
    public const long CopiesPerFile = 10_000;
    public const long DataItemsPerProgram = 100_000;
    public const long ParagraphsPerProgram = 20_000;
    public const long Nodes = 500_000;
    public const long Edges = 1_000_000;
    public const long AnswerBytes = 48L * 1024 * 1024;
    public const long WallClockSeconds = 120;
    public const long HeapBytes = 1536L * 1024 * 1024;
    /// <summary>Fixed size estimate added to every element of the answer.</summary>
    public const long ElementOverhead = 64;
}

/// <summary>The limits in force. Tests lower them; the analyzer uses <see cref="Default"/>.</summary>
internal sealed record BudgetLimits(long FileBytes, long TotalBytes, long LinesPerFile, long LogicalLines, long CopyDepth, long CopiesPerFile,
    long DataItemsPerProgram, long ParagraphsPerProgram, long Nodes, long Edges, long AnswerBytes, long WallClockSeconds, long HeapBytes)
{
    public static BudgetLimits Default { get; } = new(Budgets.FileBytes, Budgets.TotalBytes, Budgets.LinesPerFile, Budgets.LogicalLines,
        Budgets.CopyDepth, Budgets.CopiesPerFile, Budgets.DataItemsPerProgram, Budgets.ParagraphsPerProgram, Budgets.Nodes, Budgets.Edges,
        Budgets.AnswerBytes, Budgets.WallClockSeconds, Budgets.HeapBytes);

    public long Of(BudgetKind kind) => kind switch
    {
        BudgetKind.FileBytes => FileBytes,
        BudgetKind.TotalBytes => TotalBytes,
        BudgetKind.LinesPerFile => LinesPerFile,
        BudgetKind.LogicalLines => LogicalLines,
        BudgetKind.CopyDepth => CopyDepth,
        BudgetKind.CopiesPerFile => CopiesPerFile,
        BudgetKind.DataItemsPerProgram => DataItemsPerProgram,
        BudgetKind.ParagraphsPerProgram => ParagraphsPerProgram,
        BudgetKind.Nodes => Nodes,
        BudgetKind.Edges => Edges,
        BudgetKind.AnswerBytes => AnswerBytes,
        BudgetKind.WallClock => WallClockSeconds,
        BudgetKind.Heap => HeapBytes,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };
}

/// <summary>Size estimate of the answer: lengths of ids, names and facets plus a fixed overhead per element.</summary>
internal static class AnswerSize
{
    public static long Of(Node node) =>
        Budgets.ElementOverhead + node.Id.Length + node.Name.Length + Facets(node.Facets) + (node.Span?.FilePath.Length ?? 0);

    public static long Of(Edge edge) =>
        Budgets.ElementOverhead + edge.From.Length + edge.To.Length + Facets(edge.Facets) + (edge.Span?.FilePath.Length ?? 0);

    private static long Facets(IReadOnlyDictionary<string, string> facets)
    {
        long sum = 0;
        foreach (var (k, v) in facets) sum += k.Length + v.Length;
        return sum;
    }
}

/// <summary>Removes edges whose end is not a node (the last step of a partial answer).</summary>
internal static class PartialAnswer
{
    public static List<Edge> DropDanglingEdges(IEnumerable<Node> nodes, IEnumerable<Edge> edges)
    {
        var ids = new HashSet<string>(nodes.Select(n => n.Id), StringComparer.Ordinal);
        return edges.Where(e => ids.Contains(e.From) && ids.Contains(e.To)).ToList();
    }
}

/// <summary>
/// Counts what the analysis adds and says when a budget is used up. Every budget reports exceeded ONCE per scope with one diagnostic
/// and then refuses (sticky). Count budgets are deterministic; the wall clock and the heap come from injectable functions.
/// </summary>
internal sealed class BudgetTracker
{
    private readonly DiagnosticBag _diagnostics;
    private readonly BudgetLimits _limits;
    private readonly Func<long> _clockMs;
    private readonly Func<long> _heapBytes;
    private readonly long _startMs;
    private readonly Dictionary<(BudgetKind, string), long> _counts = [];
    private readonly HashSet<(BudgetKind, string)> _exceeded = [];

    public BudgetTracker(DiagnosticBag diagnostics, BudgetLimits? limits = null, Func<long>? clockMs = null, Func<long>? heapBytes = null)
    {
        _diagnostics = diagnostics;
        _limits = limits ?? BudgetLimits.Default;
        _clockMs = clockMs ?? (() => Environment.TickCount64);
        _heapBytes = heapBytes ?? (() => GC.GetTotalMemory(false));
        _startMs = _clockMs();
    }

    /// <summary>True after the wall clock or the heap budget is exceeded. Loops stop adding then.</summary>
    public bool Stopped => IsExceeded(BudgetKind.WallClock) || IsExceeded(BudgetKind.Heap);

    public static string CodeOf(BudgetKind kind) => kind switch
    {
        BudgetKind.FileBytes or BudgetKind.TotalBytes => CobolTexts.CodeFileTooLarge,
        BudgetKind.LinesPerFile => CobolTexts.CodeTooManyLines,
        BudgetKind.LogicalLines or BudgetKind.CopiesPerFile => CobolTexts.CodeExpansionTooLarge,
        BudgetKind.CopyDepth => CobolTexts.CodeCopyTooDeep,
        BudgetKind.DataItemsPerProgram or BudgetKind.ParagraphsPerProgram => CobolTexts.CodeTooManyItems,
        BudgetKind.WallClock => CobolTexts.CodeDeadlineExceeded,
        _ => CobolTexts.CodeAnswerTooLarge,
    };

    private static string TemplateOf(BudgetKind kind) => kind switch
    {
        BudgetKind.FileBytes => CobolTexts.BudgetFileBytes,
        BudgetKind.TotalBytes => CobolTexts.BudgetTotalBytes,
        BudgetKind.LinesPerFile => CobolTexts.BudgetLinesPerFile,
        BudgetKind.LogicalLines => CobolTexts.BudgetLogicalLines,
        BudgetKind.CopyDepth => CobolTexts.BudgetCopyDepth,
        BudgetKind.CopiesPerFile => CobolTexts.BudgetCopiesPerFile,
        BudgetKind.DataItemsPerProgram => CobolTexts.BudgetDataItems,
        BudgetKind.ParagraphsPerProgram => CobolTexts.BudgetParagraphs,
        BudgetKind.Nodes => CobolTexts.BudgetNodes,
        BudgetKind.Edges => CobolTexts.BudgetEdges,
        BudgetKind.AnswerBytes => CobolTexts.BudgetAnswerSize,
        BudgetKind.WallClock => CobolTexts.BudgetWallClock,
        _ => CobolTexts.BudgetHeap,
    };

    public bool IsExceeded(BudgetKind kind, string scope = "") => _exceeded.Contains((kind, scope));

    public long Count(BudgetKind kind, string scope = "") => _counts.GetValueOrDefault((kind, scope));

    /// <summary>Checks one value against the limit (not accumulated). Reports once per scope when it is over.</summary>
    public bool Within(BudgetKind kind, long value, string scope = "")
    {
        if (IsExceeded(kind, scope)) return false;
        if (value <= _limits.Of(kind)) return true;
        Exceed(kind, scope);
        return false;
    }

    /// <summary>Adds to a counter. Returns false, without adding, when the sum would pass the limit or the budget is already exceeded.</summary>
    public bool TryAdd(BudgetKind kind, long amount = 1, string scope = "")
    {
        if (!CanAdd(kind, amount, scope)) return false;
        Commit(kind, amount, scope);
        return true;
    }

    public bool TryAddNode(Node node) => TryAddElement(BudgetKind.Nodes, AnswerSize.Of(node));

    public bool TryAddEdge(Edge edge) => TryAddElement(BudgetKind.Edges, AnswerSize.Of(edge));

    /// <summary>Checks the wall clock and the heap. False once either is exceeded (sticky, reported once).</summary>
    public bool CheckResources()
    {
        if (!IsExceeded(BudgetKind.WallClock) && _clockMs() - _startMs > _limits.WallClockSeconds * 1000) Exceed(BudgetKind.WallClock, "");
        if (!IsExceeded(BudgetKind.Heap) && _heapBytes() > _limits.HeapBytes) Exceed(BudgetKind.Heap, "");
        return !Stopped;
    }

    private bool TryAddElement(BudgetKind countKind, long size)
    {
        var a = CanAdd(countKind, 1, "");
        var b = CanAdd(BudgetKind.AnswerBytes, size, "");
        if (!a || !b) return false;
        Commit(countKind, 1, "");
        Commit(BudgetKind.AnswerBytes, size, "");
        return true;
    }

    private bool CanAdd(BudgetKind kind, long amount, string scope)
    {
        if (IsExceeded(kind, scope)) return false;
        if (Count(kind, scope) + amount <= _limits.Of(kind)) return true;
        Exceed(kind, scope);
        return false;
    }

    private void Commit(BudgetKind kind, long amount, string scope) => _counts[(kind, scope)] = Count(kind, scope) + amount;

    private void Exceed(BudgetKind kind, string scope)
    {
        if (!_exceeded.Add((kind, scope))) return;
        _diagnostics.Add(CodeOf(kind), string.Format(TemplateOf(kind), scope, _limits.Of(kind)));
    }
}
