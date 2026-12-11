using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Support;

public sealed class BudgetTrackerTests
{
    private static BudgetTracker Make(DiagnosticBag bag, BudgetLimits? limits = null, Func<long>? clock = null, Func<long>? heap = null) =>
        new(bag, limits, clock, heap);

    [Fact]
    public void DefaultLimitsAreTheContractValues()
    {
        var l = BudgetLimits.Default;
        Assert.Equal(1024 * 1024, l.FileBytes);
        Assert.Equal(32L * 1024 * 1024, l.TotalBytes);
        Assert.Equal(200_000, l.LinesPerFile);
        Assert.Equal(2_000_000, l.LogicalLines);
        Assert.Equal(16, l.CopyDepth);
        Assert.Equal(10_000, l.CopiesPerFile);
        Assert.Equal(100_000, l.DataItemsPerProgram);
        Assert.Equal(20_000, l.ParagraphsPerProgram);
        Assert.Equal(500_000, l.Nodes);
        Assert.Equal(1_000_000, l.Edges);
        Assert.Equal(48L * 1024 * 1024, l.AnswerBytes);
        Assert.Equal(120, l.WallClockSeconds);
        Assert.Equal(1536L * 1024 * 1024, l.HeapBytes);
    }

    [Theory]
    [InlineData(BudgetKind.FileBytes, "cobol.file-too-large")]
    [InlineData(BudgetKind.TotalBytes, "cobol.file-too-large")]
    [InlineData(BudgetKind.LinesPerFile, "cobol.too-many-lines")]
    [InlineData(BudgetKind.LogicalLines, "cobol.expansion-too-large")]
    [InlineData(BudgetKind.CopyDepth, "cobol.copy-too-deep")]
    [InlineData(BudgetKind.CopiesPerFile, "cobol.expansion-too-large")]
    [InlineData(BudgetKind.DataItemsPerProgram, "cobol.too-many-items")]
    [InlineData(BudgetKind.ParagraphsPerProgram, "cobol.too-many-items")]
    [InlineData(BudgetKind.Nodes, "cobol.answer-too-large")]
    [InlineData(BudgetKind.Edges, "cobol.answer-too-large")]
    [InlineData(BudgetKind.AnswerBytes, "cobol.answer-too-large")]
    [InlineData(BudgetKind.WallClock, "cobol.deadline-exceeded")]
    [InlineData(BudgetKind.Heap, "cobol.answer-too-large")]
    public void EveryBudgetHasADiagnosticCode(BudgetKind kind, string code) => Assert.Equal(code, BudgetTracker.CodeOf(kind));

    [Theory]
    [InlineData(BudgetKind.FileBytes)]
    [InlineData(BudgetKind.LinesPerFile)]
    [InlineData(BudgetKind.CopyDepth)]
    public void WithinChecksOneValueAndReportsOncePerScope(BudgetKind kind)
    {
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with { FileBytes = 10, LinesPerFile = 10, CopyDepth = 10 });
        Assert.True(t.Within(kind, 10, "a.cbl"));
        Assert.False(t.Within(kind, 11, "a.cbl"));
        Assert.False(t.Within(kind, 50, "a.cbl"));
        Assert.Single(bag.ToList());
        Assert.False(t.Within(kind, 11, "b.cbl"));
        Assert.Equal(2, bag.ToList().Count);
        Assert.Contains("a.cbl", bag.ToList()[0].Message);
        Assert.True(t.IsExceeded(kind, "a.cbl"));
    }

    [Theory]
    [InlineData(BudgetKind.TotalBytes)]
    [InlineData(BudgetKind.LogicalLines)]
    [InlineData(BudgetKind.CopiesPerFile)]
    [InlineData(BudgetKind.DataItemsPerProgram)]
    [InlineData(BudgetKind.ParagraphsPerProgram)]
    public void TryAddAccumulatesStopsAtTheLimitAndReportsOnce(BudgetKind kind)
    {
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with
        {
            TotalBytes = 5, LogicalLines = 5, CopiesPerFile = 5, DataItemsPerProgram = 5, ParagraphsPerProgram = 5,
        });
        for (var i = 0; i < 5; i++) Assert.True(t.TryAdd(kind, 1, "s"));
        Assert.Empty(bag.ToList());
        Assert.False(t.TryAdd(kind, 1, "s"));
        Assert.False(t.TryAdd(kind, 1, "s"));
        Assert.Single(bag.ToList());
        Assert.True(t.IsExceeded(kind, "s"));
        Assert.Equal(5, t.Count(kind, "s"));
    }

    [Fact]
    public void TryAddIsDeterministicAndRefusesAnAmountThatDoesNotFit()
    {
        var t = Make(new DiagnosticBag(), BudgetLimits.Default with { TotalBytes = 10 });
        Assert.True(t.TryAdd(BudgetKind.TotalBytes, 6));
        Assert.False(t.TryAdd(BudgetKind.TotalBytes, 6));
        Assert.False(t.TryAdd(BudgetKind.TotalBytes, 1));   // sticky after the first refusal
        Assert.Equal(6, t.Count(BudgetKind.TotalBytes));
    }

    [Fact]
    public void ScopesCountSeparately()
    {
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with { CopiesPerFile = 2 });
        Assert.True(t.TryAdd(BudgetKind.CopiesPerFile, 2, "a"));
        Assert.True(t.TryAdd(BudgetKind.CopiesPerFile, 2, "b"));
        Assert.False(t.TryAdd(BudgetKind.CopiesPerFile, 1, "a"));
        Assert.Single(bag.ToList());
    }

    private static Node N(string id, string name = "n") =>
        new(id, NodeKinds.Callable, name, null, "cobol", "0.1.0", new Dictionary<string, string> { ["k"] = "v" });

    private static Edge E(string a, string b) => new(a, b, EdgeKinds.Calls, null, "cobol", Confidence.Exact, new Dictionary<string, string>());

    [Fact]
    public void NodeBudgetStopsAddingAndReportsOnce()
    {
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with { Nodes = 2 });
        Assert.True(t.TryAddNode(N("a")));
        Assert.True(t.TryAddNode(N("b")));
        Assert.False(t.TryAddNode(N("c")));
        Assert.False(t.TryAddNode(N("d")));
        var d = Assert.Single(bag.ToList());
        Assert.Equal("cobol.answer-too-large", d.Code);
    }

    [Fact]
    public void EdgeBudgetStopsAddingAndReportsOnce()
    {
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with { Edges = 1 });
        Assert.True(t.TryAddEdge(E("a", "b")));
        Assert.False(t.TryAddEdge(E("a", "c")));
        Assert.False(t.TryAddEdge(E("a", "d")));
        Assert.Single(bag.ToList());
    }

    [Fact]
    public void AnswerSizeEstimateStopsAddingAndIsTheSameForTheSameElement()
    {
        var one = AnswerSize.Of(N("abc", "name"));
        Assert.Equal(one, AnswerSize.Of(N("abc", "name")));
        Assert.True(one > "abc".Length + "name".Length + 1 + 1);        // fixed overhead per element
        var bag = new DiagnosticBag();
        var t = Make(bag, BudgetLimits.Default with { AnswerBytes = one * 2 + 1 });
        Assert.True(t.TryAddNode(N("abc", "name")));
        Assert.True(t.TryAddNode(N("abd", "name")));
        Assert.False(t.TryAddNode(N("abe", "name")));
        Assert.False(t.TryAddEdge(E("x", "y")));                        // answer budget is shared by nodes and edges
        Assert.Single(bag.ToList());
        Assert.True(t.IsExceeded(BudgetKind.AnswerBytes));
    }

    [Fact]
    public void WallClockIsCheckedWithAnInjectedClockAndReportsOnce()
    {
        var bag = new DiagnosticBag();
        long now = 1000;
        var t = Make(bag, BudgetLimits.Default with { WallClockSeconds = 120 }, clock: () => now);
        Assert.True(t.CheckResources());
        now += 120_000;
        Assert.True(t.CheckResources());                                // exactly at the limit: still fine
        now += 1;
        Assert.False(t.CheckResources());
        Assert.False(t.CheckResources());
        Assert.True(t.Stopped);
        var d = Assert.Single(bag.ToList());
        Assert.Equal("cobol.deadline-exceeded", d.Code);
    }

    [Fact]
    public void HeapIsCheckedWithAnInjectedFunctionAndReportsOnce()
    {
        var bag = new DiagnosticBag();
        long heap = 100;
        var t = Make(bag, BudgetLimits.Default with { HeapBytes = 1000 }, heap: () => heap);
        Assert.True(t.CheckResources());
        heap = 1001;
        Assert.False(t.CheckResources());
        heap = 0;
        Assert.False(t.CheckResources());                               // sticky
        Assert.Single(bag.ToList());
        Assert.True(t.IsExceeded(BudgetKind.Heap));
        Assert.True(t.Stopped);
    }

    [Fact]
    public void StoppedIsFalseWhileEverythingFits()
    {
        var t = Make(new DiagnosticBag(), clock: () => 0, heap: () => 0);
        Assert.True(t.CheckResources());
        Assert.False(t.Stopped);
    }

    [Fact]
    public void DropDanglingEdgesRemovesEdgesWithAMissingEnd()
    {
        var nodes = new[] { N("a"), N("b") };
        var edges = new[] { E("a", "b"), E("a", "z"), E("z", "b") };
        Assert.Equal([edges[0]], PartialAnswer.DropDanglingEdges(nodes, edges));
    }
}
