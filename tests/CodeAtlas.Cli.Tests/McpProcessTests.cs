using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;

namespace CodeAtlas.Cli.Tests;

public class McpProcessTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

    [Fact]
    public async Task Child_process_mcp_server_answers_like_the_cli_and_exits_when_stdin_closes()
    {
        var (_, snapshot) = await CliHarness.ScanFixture();
        var cli = await CliHarness.Run("callers", "Lib.Calculator.Add", "--snapshot", snapshot);
        var cliIds = cli.OutLines.Select(l => l.Split('\t')[1]).ToArray();

        var dll = Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll");
        Assert.True(File.Exists(dll), dll);
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(dll);
        psi.ArgumentList.Add("mcp");
        psi.ArgumentList.Add("--snapshot");
        psi.ArgumentList.Add(snapshot);

        using var cts = new CancellationTokenSource(Timeout);
        using var process = Process.Start(psi)!;
        try
        {
            var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
            async Task<JsonNode> Call(string json)
            {
                await process.StandardInput.WriteLineAsync(json.AsMemory(), cts.Token);
                await process.StandardInput.FlushAsync(cts.Token);
                var line = await process.StandardOutput.ReadLineAsync(cts.Token);
                Assert.NotNull(line);
                return JsonNode.Parse(line)!;
            }

            var init = await Call("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"t","version":"0"}}}""");
            Assert.NotNull(init["result"]);
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized"}""".AsMemory(), cts.Token);
            var tools = await Call("""{"jsonrpc":"2.0","id":2,"method":"tools/list"}""");
            Assert.Contains("get_callers", tools.ToJsonString());

            var search = await Call("""{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"search_symbols","arguments":{"text":"Add"}}}""");
            var cliSearch = await CliHarness.Run("search", "Add", "--snapshot", snapshot);
            Assert.Equal(0, cliSearch.Code);
            var searchText = search["result"]!["content"]![0]!["text"]!.GetValue<string>();
            var mcpSearchIds = IdsInOrder(JsonNode.Parse(searchText)!);
            Assert.Equal(cliSearch.OutLines, mcpSearchIds);

            var callers = await Call("""{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"get_callers","arguments":{"symbol":"Lib.Calculator.Add"}}}""");
            var text = callers["result"]!["content"]![0]!["text"]!.GetValue<string>();
            var mcpIds = Json.CollectStrings(JsonNode.Parse(text)!).Where(s => s.StartsWith("cs:", StringComparison.Ordinal) && s != "cs:Lib:Lib/Calculator/Add(int,int)").Distinct().Order(StringComparer.Ordinal).ToArray();
            Assert.Equal(cliIds.Order(StringComparer.Ordinal).ToArray(), mcpIds);
            Assert.Equal(cli.OutLines.Order(StringComparer.Ordinal).ToArray(), CallerRows(JsonNode.Parse(text)!).Order(StringComparer.Ordinal).ToArray());

            process.StandardInput.Close();
            await process.WaitForExitAsync(cts.Token);
            Assert.Equal(0, process.ExitCode);
            Assert.Null(await process.StandardOutput.ReadLineAsync(cts.Token));
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new TimeoutException("MCP child process test timed out after " + Timeout);
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
        }
    }

    private static string[] IdsInOrder(JsonNode payload) =>
        payload["items"]!.AsArray().Select(i => i!["id"]!.GetValue<string>()).ToArray();

    private static string[] CallerRows(JsonNode payload) =>
        payload["items"]!.AsArray()
            .Select(i => $"{i!["confidence"]!.GetValue<string>()}\t{i["symbol"]!["id"]!.GetValue<string>()}\t{i["span"]!["file"]!.GetValue<string>()}:{i["span"]!["startLine"]!.GetValue<int>()}")
            .Distinct(StringComparer.Ordinal).ToArray();

    [Fact]
    public async Task Child_process_mcp_with_a_missing_snapshot_keeps_stdout_clean_and_exits_0()
    {
        var missing = Path.Combine(CliHarness.TempDir(), "no-such-snapshot");
        using var cts = new CancellationTokenSource(Timeout);
        var psi = ChildProcess.Start("mcp", "--snapshot", missing);
        using var process = Process.Start(psi)!;
        try
        {
            var stderrTask = process.StandardError.ReadToEndAsync(cts.Token);
            await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"search_symbols","arguments":{"text":"Add"}}}""".AsMemory(), cts.Token);
            await process.StandardInput.FlushAsync(cts.Token);
            var line = await process.StandardOutput.ReadLineAsync(cts.Token);
            Assert.NotNull(line);
            var reply = JsonNode.Parse(line)!;
            Assert.Equal("2.0", reply["jsonrpc"]!.GetValue<string>());
            Assert.True(reply["result"]?["isError"]?.GetValue<bool>() == true || reply["error"] is not null, line);
            process.StandardInput.Close();
            var rest = await process.StandardOutput.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            Assert.Equal("", rest);
            Assert.Equal(0, process.ExitCode);
            await stderrTask;
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new TimeoutException("MCP child process test timed out after " + Timeout);
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
        }
    }

    [Fact]
    public async Task Child_process_scan_prints_the_same_id_twice_and_for_a_copy_in_another_directory()
    {
        var root = CliHarness.FixtureRoot;
        var copy = Path.Combine(CliHarness.TempDir(), "other-name", "fixture-copy");
        CliHarness.CopyDirectory(root, copy);
        var a = await ChildProcess.Run("scan", root, "--out", Path.Combine(CliHarness.TempDir(), "a"));
        var b = await ChildProcess.Run("scan", root, "--out", Path.Combine(CliHarness.TempDir(), "b"));
        var c = await ChildProcess.Run("scan", copy, "--out", Path.Combine(CliHarness.TempDir(), "c"));
        Assert.All(new[] { a, b, c }, r => Assert.Equal(0, r.Code));
        Assert.Matches("^[0-9a-f]{64}\n$", a.Out);
        Assert.Equal(a.Out, b.Out);
        Assert.Equal(a.Out, c.Out);
    }

    [Fact]
    public async Task Child_process_callers_prints_the_four_expected_lines()
    {
        var snap = Path.Combine(CliHarness.TempDir(), "snap");
        Assert.Equal(0, (await ChildProcess.Run("scan", CliHarness.FixtureRoot, "--out", snap)).Code);
        var r = await ChildProcess.Run("callers", "Lib.Calculator.Add", "--snapshot", snap);
        Assert.Equal(0, r.Code);
        Assert.Equal(EndToEndTests.ExpectedCallers, r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split('\t')[1]).ToArray());
        Assert.Equal(4, r.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }
}

internal static class ChildProcess
{
    public static ProcessStartInfo Start(params string[] args)
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "CodeAtlas.Cli.dll");
        Assert.True(File.Exists(dll), dll);
        var psi = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
        };
        psi.ArgumentList.Add(dll);
        foreach (var a in args) psi.ArgumentList.Add(a);
        return psi;
    }

    public static async Task<CliResult> Run(params string[] args)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        using var process = Process.Start(Start(args))!;
        try
        {
            process.StandardInput.Close();
            var o = process.StandardOutput.ReadToEndAsync(cts.Token);
            var e = process.StandardError.ReadToEndAsync(cts.Token);
            await process.WaitForExitAsync(cts.Token);
            return new CliResult(process.ExitCode, await o, await e);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw new TimeoutException("CLI child process timed out: " + string.Join(' ', args));
        }
        finally
        {
            if (!process.HasExited) process.Kill(true);
        }
    }
}

internal static class Json
{
    public static IEnumerable<string> CollectStrings(JsonNode node) => node switch
    {
        JsonValue v when v.TryGetValue<string>(out var s) => [s],
        JsonObject o => o.SelectMany(p => p.Value is null ? [] : CollectStrings(p.Value)),
        JsonArray a => a.SelectMany(x => x is null ? [] : CollectStrings(x)),
        _ => [],
    };
}
