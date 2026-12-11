using System.Text;
using System.Text.Json;

namespace CodeAtlas.Mcp.Tests;

public class BoundedInputTests
{
    private const int Cap = 1024 * 1024;
    private const string Ping = """{"jsonrpc":"2.0","id":7,"method":"ping"}""";

    private static async Task<List<JsonElement>> Run(byte[] input)
    {
        var output = new MemoryStream();
        await McpQueryServer.RunAsync(new MemoryStream(input), output, TestGraphs.Write(TestGraphs.Small()), CancellationToken.None);
        return Encoding.UTF8.GetString(output.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone()).ToList();
    }

    [Fact]
    public async Task Oversize_line_gives_invalid_request_and_server_continues()
    {
        var big = new byte[2 * Cap];
        Array.Fill(big, (byte)'a');
        var input = big.Concat("\n"u8.ToArray()).Concat(Encoding.UTF8.GetBytes(Ping + "\n")).ToArray();
        var rs = await Run(input);
        Assert.Equal(2, rs.Count);
        Assert.Equal(-32600, rs[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(JsonValueKind.Null, rs[0].GetProperty("id").ValueKind);
        Assert.Equal(7, rs[1].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Line_of_exactly_the_cap_is_served()
    {
        var padded = Ping + new string(' ', Cap - Ping.Length);
        Assert.Equal(Cap, Encoding.UTF8.GetByteCount(padded));
        var rs = await Run(Encoding.UTF8.GetBytes(padded + "\n"));
        Assert.Single(rs);
        Assert.Equal(7, rs[0].GetProperty("id").GetInt32());
    }

    [Fact]
    public async Task Line_one_byte_over_the_cap_is_rejected()
    {
        var padded = Ping + new string(' ', Cap - Ping.Length + 1);
        var rs = await Run(Encoding.UTF8.GetBytes(padded + "\n" + Ping + "\n"));
        Assert.Equal(-32600, rs[0].GetProperty("error").GetProperty("code").GetInt32());
        Assert.Equal(7, rs[1].GetProperty("id").GetInt32());
    }

    private sealed class NeverEndingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            new(new TaskCompletionSource<int>().Task);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Cancelled_token_returns_promptly_although_the_read_ignores_it()
    {
        using var cts = new CancellationTokenSource();
        var run = McpQueryServer.RunAsync(new NeverEndingStream(), new MemoryStream(), TestGraphs.Write(TestGraphs.Small()), cts.Token);
        await Task.Delay(100);
        cts.Cancel();
        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(5)));
        Assert.Same(run, finished);
        await run;
    }
}
