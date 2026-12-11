using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation.Tests;

public class WorkerHostTests
{
    private sealed class FakeAnalyzer(string id, Func<WorkOrder, GraphFragment> run) : IAnalyzer
    {
        public string Id => id;
        public string Version => "1";
        public bool CanAnalyze(WorkOrder order) => true;
        public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) => run(order);
    }

    private static Stream OrderStream(WorkOrder o) => new MemoryStream(new UTF8Encoding(false).GetBytes(WorkerProtocol.WriteOrder(o)));

    [Fact]
    public void Runs_the_analyzer_and_writes_the_fragment_without_bom()
    {
        var expected = Samples.Fragment();
        var stdout = new MemoryStream();
        var code = WorkerHost.Run("a", [new FakeAnalyzer("a", _ => expected)], OrderStream(Samples.Order()), stdout, new StringWriter(), default);
        Assert.Equal(0, code);
        var bytes = stdout.ToArray();
        Assert.NotEqual(0xEF, bytes[0]);
        var back = WorkerProtocol.ReadFragment(new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false)), 1 << 20);
        Assert.Equal(expected.Diagnostics, back.Diagnostics);
        Assert.Equal(expected.Nodes.Count, back.Nodes.Count);
    }

    [Fact]
    public void Passes_the_order_to_the_analyzer()
    {
        WorkOrder? seen = null;
        WorkerHost.Run("a", [new FakeAnalyzer("a", o => { seen = o; return new([], [], []); })], OrderStream(Samples.Order("/x")), new MemoryStream(), new StringWriter(), default);
        Assert.Equal("/x", seen?.RepoRoot);
    }

    [Fact]
    public void Unknown_analyzer_exits_3_and_writes_nothing_to_stdout()
    {
        var stdout = new MemoryStream(); var stderr = new StringWriter();
        var code = WorkerHost.Run("nope", [new FakeAnalyzer("a", _ => new([], [], []))], OrderStream(Samples.Order()), stdout, stderr, default);
        Assert.Equal(3, code);
        Assert.Equal(0, stdout.Length);
        Assert.Contains("nope", stderr.ToString());
    }

    [Fact]
    public void Bad_order_exits_4()
    {
        var stdout = new MemoryStream();
        var code = WorkerHost.Run("a", [new FakeAnalyzer("a", _ => new([], [], []))], new MemoryStream("{bad"u8.ToArray()), stdout, new StringWriter(), default);
        Assert.Equal(4, code);
        Assert.Equal(0, stdout.Length);
    }

    [Fact]
    public void Analyzer_exception_is_not_caught()
    {
        Assert.Throws<InvalidOperationException>(() =>
            WorkerHost.Run("a", [new FakeAnalyzer("a", _ => throw new InvalidOperationException("boom"))], OrderStream(Samples.Order()), new MemoryStream(), new StringWriter(), default));
    }
}
