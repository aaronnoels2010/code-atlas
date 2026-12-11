using System.Text;

namespace CodeAtlas.Cli.Tests;

public class CliRobustnessTests
{
    private static readonly IReadOnlyDictionary<string, string?> NoEnv = new Dictionary<string, string?>();

    private static async Task<(int Code, string Out, string Err)> RunStreams(string[] args, Stream stdin, IReadOnlyDictionary<string, string?> env, CancellationToken ct = default)
    {
        var o = new MemoryStream();
        var e = new StringWriter { NewLine = "\n" };
        var code = await CliApp.RunAsync(args, stdin, o, e, ct, env);
        return (code, Encoding.UTF8.GetString(o.ToArray()), e.ToString());
    }

    [Theory]
    [InlineData("scan")]
    [InlineData("search")]
    [InlineData("callers")]
    [InlineData("callees")]
    [InlineData("mcp")]
    public async Task A_pre_cancelled_token_returns_130_before_any_work(string command)
    {
        var outDir = Path.Combine(CliHarness.TempDir(), "never");
        string[] args = command switch
        {
            "scan" => ["scan", CliHarness.FixtureRoot, "--out", outDir],
            "mcp" => ["mcp", "--snapshot", outDir],
            _ => [command, "Add", "--snapshot", outDir],
        };
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var o = new StringWriter();
        var e = new StringWriter();
        var code = await CliApp.RunAsync(args, new StringReader(""), o, e, cts.Token);
        Assert.Equal(130, code);
        Assert.Equal("", o.ToString());
        Assert.False(Directory.Exists(outDir));
    }

    private sealed class BlockedStdin : Stream
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await new TaskCompletionSource().Task; // ignores the token, like a console handle
            return 0;
        }
        public override int Read(byte[] buffer, int offset, int count) { Thread.Sleep(System.Threading.Timeout.Infinite); return 0; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Mcp_returns_130_promptly_when_cancelled_while_stdin_is_blocked()
    {
        var (_, snapshot) = await CliHarness.ScanFixture();
        using var cts = new CancellationTokenSource();
        var run = RunStreams(["mcp", "--snapshot", snapshot], new BlockedStdin(), NoEnv, cts.Token);
        await Task.Delay(300);
        cts.Cancel();
        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10)));
        Assert.Same(run, finished);
        Assert.Equal(130, (await run).Code);
    }

    private const string Session =
        """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_symbols","arguments":{"text":"Add"}}}""" + "\n";

    [Fact]
    public async Task Mcp_uses_the_CODEATLAS_SNAPSHOT_environment_variable_when_the_option_is_absent()
    {
        var (_, snapshot) = await CliHarness.ScanFixture();
        var env = new Dictionary<string, string?> { ["CODEATLAS_SNAPSHOT"] = snapshot };
        var r = await RunStreams(["mcp"], new MemoryStream(Encoding.UTF8.GetBytes(Session)), env);
        Assert.Equal(0, r.Code);
        Assert.Contains("cs:Lib:Lib/Calculator/Add(int,int)", r.Out);
    }

    [Fact]
    public async Task Mcp_option_wins_over_the_environment_variable()
    {
        var (_, snapshot) = await CliHarness.ScanFixture();
        var env = new Dictionary<string, string?> { ["CODEATLAS_SNAPSHOT"] = Path.Combine(CliHarness.TempDir(), "missing") };
        var r = await RunStreams(["mcp", "--snapshot", snapshot], new MemoryStream(Encoding.UTF8.GetBytes(Session)), env);
        Assert.Equal(0, r.Code);
        Assert.Contains("cs:Lib:Lib/Calculator/Add(int,int)", r.Out);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Mcp_without_option_and_environment_variable_is_a_usage_error(bool emptyValue)
    {
        var env = emptyValue ? new Dictionary<string, string?> { ["CODEATLAS_SNAPSHOT"] = "" } : (IReadOnlyDictionary<string, string?>)NoEnv;
        var r = await RunStreams(["mcp"], new MemoryStream(), env);
        Assert.Equal(2, r.Code);
        Assert.Equal("", r.Out);
    }

    [Fact]
    public async Task Stream_overload_serves_scan_output_as_plain_utf8_lines()
    {
        var dir = Path.Combine(CliHarness.TempDir(), "s");
        var r = await RunStreams(["scan", CliHarness.FixtureRoot, "--out", dir], new MemoryStream(), NoEnv);
        Assert.Equal(0, r.Code);
        Assert.Matches("^[0-9a-f]{64}\n$", r.Out);
    }
}
