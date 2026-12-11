using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public sealed class AnalyzerContractTests
{
    private sealed class Recording : IAnalyzer
    {
        public CancellationToken Seen;
        public string Id => "rec";
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;

        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
        {
            Seen = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            return new GraphFragment([], [], []);
        }
    }

    private static readonly WorkOrder Empty = new("/r", [], []);

    [Fact]
    public void AnalyzeTokenIsOptionalAndPassedThrough()
    {
        var analyzer = new Recording();
        IAnalyzer asInterface = analyzer;
        asInterface.Analyze(Empty);
        Assert.False(analyzer.Seen.CanBeCanceled);

        using var cts = new CancellationTokenSource();
        asInterface.Analyze(Empty, cts.Token);
        Assert.Equal(cts.Token, analyzer.Seen);

        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => asInterface.Analyze(Empty, cts.Token));
    }
}
