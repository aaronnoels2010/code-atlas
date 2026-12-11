using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Isolation;

/// <summary>Runs inside the worker child process.</summary>
public static class WorkerHost
{
    public const int ExitUnknownAnalyzer = 3, ExitBadOrder = 4;
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <returns>0 with a complete answer on stdout; 3 for an unknown analyzer id; 4 for a bad order. An analyzer exception is not caught.</returns>
    public static int Run(string analyzerId, IReadOnlyList<IAnalyzer> known, Stream stdin, Stream stdout, TextWriter stderr, CancellationToken ct)
    {
        HostWatcher.StartFromEnvironment();
        var analyzer = known.FirstOrDefault(a => string.Equals(a.Id, analyzerId, StringComparison.Ordinal));
        if (analyzer is null)
        {
            stderr.WriteLine(IsolationTexts.UnknownAnalyzerLine(analyzerId));
            return ExitUnknownAnalyzer;
        }
        WorkOrder order;
        try { order = WorkerProtocol.ReadOrder(stdin); }
        catch (WorkerProtocolException e)
        {
            stderr.WriteLine(IsolationTexts.BadOrderLine(e.Message));
            return ExitBadOrder;
        }
        var fragment = analyzer.Analyze(order, ct);
        using var writer = new StreamWriter(stdout, Utf8, 64 * 1024, leaveOpen: true) { NewLine = "\n" };
        WorkerProtocol.WriteFragment(fragment, writer);
        return 0;
    }
}
