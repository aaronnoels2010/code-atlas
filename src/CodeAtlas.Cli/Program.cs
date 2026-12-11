using System.Runtime.InteropServices;
using System.Text;
using CodeAtlas.Cli;

var utf8 = new UTF8Encoding(false);
using var stderr = new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true, NewLine = "\n" };
using var cts = new CancellationTokenSource();
var signalExit = 0;
// `mcp` handles Ctrl+C itself (it must stop while stdin is blocked). `scan` handles SIGINT and SIGTERM, also when sent to
// the host pid only, so the cancel token fires and the worker process tree is killed. Other commands keep the runtime
// default (conventional code 130 for Ctrl+C).
PosixSignalRegistration? sigint = null, sigterm = null;
if (args.Length > 0 && args[0] == "mcp")
    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
else if (args.Length > 0 && args[0] == "scan")
{
    sigint = PosixSignalRegistration.Create(PosixSignal.SIGINT, c => { c.Cancel = true; Interlocked.CompareExchange(ref signalExit, 130, 0); cts.Cancel(); });
    sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, c => { c.Cancel = true; Interlocked.CompareExchange(ref signalExit, 143, 0); cts.Cancel(); });
}
var code = await CliApp.RunAsync(args, Console.OpenStandardInput(), Console.OpenStandardOutput(), stderr, cts.Token);
sigint?.Dispose();
sigterm?.Dispose();
// A cancelled scan returns 130; SIGTERM maps it to the conventional 143.
return code == 130 && signalExit != 0 ? signalExit : code;
