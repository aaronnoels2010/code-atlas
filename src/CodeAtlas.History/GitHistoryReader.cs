using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CodeAtlas.History;

/// <summary>Reads bounded local Git history. It never fetches and treats all Git output as untrusted data.</summary>
public sealed class GitHistoryReader
{
    public const int MaxOutputBytes = 16 * 1024 * 1024;
    private const int MaxErrorBytes = 64 * 1024;
    private const byte ChunkSeparator = 0x1E;

    private sealed class FileAccumulator(string path)
    {
        public string Path { get; } = path;
        public int Commits { get; set; }
        public int AddedLines { get; set; }
        public int DeletedLines { get; set; }
        public long? FirstChange { get; set; }
        public long? LastChange { get; set; }
        public Dictionary<string, int> Authors { get; } = new(StringComparer.Ordinal);
    }

    public HistoryReadResult Read(string repo, HistoryConfig? config = null, string? revision = null, CancellationToken cancellationToken = default) =>
        ReadAsync(repo, config, revision, cancellationToken).GetAwaiter().GetResult();

    public async Task<HistoryReadResult> ReadAsync(string repo, HistoryConfig? config = null, string? revision = null, CancellationToken cancellationToken = default)
    {
        config ??= HistoryConfig.Empty;
        if (string.IsNullOrWhiteSpace(repo) || !Directory.Exists(repo)) return Failure(HistoryTexts.UnavailableCode, HistoryTexts.UnavailableMessage);

        var psi = new ProcessStartInfo
        {
            FileName = "git",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            CreateNoWindow = true,
        };
        psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
        psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        psi.Environment["LC_ALL"] = "C";
        psi.ArgumentList.Add("--no-pager");
        psi.ArgumentList.Add("-C");
        psi.ArgumentList.Add(repo);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.quotepath=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("log.showSignature=false");
        psi.ArgumentList.Add("log");
        psi.ArgumentList.Add("--no-color");
        psi.ArgumentList.Add("--no-renames");
        psi.ArgumentList.Add("--numstat");
        psi.ArgumentList.Add("-z");
        psi.ArgumentList.Add("--max-count=" + (config.MaxCommits + 1).ToString(CultureInfo.InvariantCulture));
        psi.ArgumentList.Add("--format=%x1e%H%x1f%an%x1f%ae%x1f%ct");
        psi.ArgumentList.Add(string.IsNullOrWhiteSpace(revision) ? "HEAD" : revision);

        using var process = new Process { StartInfo = psi };
        try
        {
            if (!process.Start()) return Failure(HistoryTexts.GitUnavailableCode, HistoryTexts.GitUnavailableMessage);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or IOException)
        {
            return Failure(HistoryTexts.GitUnavailableCode, HistoryTexts.GitUnavailableMessage);
        }

        try { process.StandardInput.Close(); } catch (IOException) { /* best effort */ }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(config.TimeoutSeconds));
        try
        {
            var outTask = ReadCappedAsync(process.StandardOutput.BaseStream, MaxOutputBytes, timeout.Token);
            var errTask = ReadErrorAsync(process.StandardError.BaseStream, MaxErrorBytes, timeout.Token);
            await Task.WhenAll(process.WaitForExitAsync(timeout.Token), outTask, errTask).ConfigureAwait(false);
            var (stdout, tooLarge) = await outTask.ConfigureAwait(false);
            _ = await errTask.ConfigureAwait(false);
            if (tooLarge) return Failure(HistoryTexts.TooLargeCode, HistoryTexts.TooLargeMessage);
            if (process.ExitCode != 0) return Failure(HistoryTexts.GitUnavailableCode, HistoryTexts.GitUnavailableMessage);
            return Parse(stdout, config);
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            return cancellationToken.IsCancellationRequested
                ? Failure(HistoryTexts.CancelledCode, HistoryTexts.CancelledMessage)
                : Failure(HistoryTexts.TimeoutCode, HistoryTexts.TimeoutMessage);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or ObjectDisposedException)
        {
            Kill(process);
            return Failure(HistoryTexts.GitUnavailableCode, HistoryTexts.GitUnavailableMessage);
        }
    }

    private HistoryReadResult Parse(byte[] stdout, HistoryConfig config)
    {
        var starts = new List<int>();
        for (var i = 0; i < stdout.Length; i++) if (stdout[i] == ChunkSeparator) starts.Add(i);
        if (starts.Count == 0) return Failure(HistoryTexts.InvalidOutputCode, HistoryTexts.InvalidOutputMessage);

        var limit = Math.Min(starts.Count, config.MaxCommits);
        var truncated = starts.Count > config.MaxCommits;
        var files = new Dictionary<string, FileAccumulator>(StringComparer.Ordinal);
        var processedCommits = 0;

        for (var index = 0; index < limit; index++)
        {
            var chunkStart = starts[index] + 1;
            var chunkEnd = index + 1 < starts.Count ? starts[index + 1] : stdout.Length;
            if (!TryReadHeader(stdout, chunkStart, chunkEnd, out var header, out var nul) || nul >= chunkEnd)
                return Failure(HistoryTexts.InvalidOutputCode, HistoryTexts.InvalidOutputMessage);

            if (config.ExcludeBots && IsBot(header.Name, header.Email, config.BotNames)) continue;
            processedCommits++;

            var body = nul + 1;
            if (body < chunkEnd && stdout[body] == (byte)'\n') body++;
            var author = ResolveAuthor(header.Name, header.Email, config.AuthorMode);
            var commitChangedFiles = false;

            var recordStart = body;
            for (var i = body; i <= chunkEnd; i++)
            {
                if (i != chunkEnd && stdout[i] != 0) continue;
                if (i > recordStart && TryReadNumstat(stdout, recordStart, i - recordStart, out var path, out var added, out var deleted))
                {
                    commitChangedFiles = true;
                    if (!files.TryGetValue(path, out var acc))
                    {
                        if (files.Count >= config.MaxFiles)
                        {
                            truncated = true;
                            recordStart = i + 1;
                            continue;
                        }
                        acc = new FileAccumulator(path);
                        files.Add(path, acc);
                    }
                    acc.Commits++;
                    acc.AddedLines = CheckedAdd(acc.AddedLines, added);
                    acc.DeletedLines = CheckedAdd(acc.DeletedLines, deleted);
                    acc.FirstChange = acc.FirstChange is null ? header.Timestamp : Math.Min(acc.FirstChange.Value, header.Timestamp);
                    acc.LastChange = acc.LastChange is null ? header.Timestamp : Math.Max(acc.LastChange.Value, header.Timestamp);
                    if (author is not null) acc.Authors[author] = acc.Authors.GetValueOrDefault(author) + 1;
                }
                recordStart = i + 1;
            }
            _ = commitChangedFiles;
        }

        var list = files.Values
            .OrderBy(f => f.Path, StringComparer.Ordinal)
            .Select(f => new HistoryFile(
                f.Path,
                f.Commits,
                f.AddedLines,
                f.DeletedLines,
                f.FirstChange,
                f.LastChange,
                f.Authors.OrderBy(a => a.Key, StringComparer.Ordinal).Select(a => new HistoryAuthor(a.Key, a.Value)).ToArray()))
            .ToArray();
        var draft = new HistorySnapshot(HistoryTexts.Schema, "", config.Hash(), processedCommits, truncated, list);
        var snapshot = draft with { Digest = HistoryJson.ComputeDigest(draft) };
        var diagnostics = truncated ? new[] { new HistoryDiagnostic(HistoryTexts.TruncatedCode, HistoryTexts.TruncatedMessage) } : Array.Empty<HistoryDiagnostic>();
        return new HistoryReadResult(snapshot, diagnostics);
    }

    private sealed record CommitHeader(string Name, string Email, long Timestamp);

    private static bool TryReadHeader(byte[] data, int start, int end, out CommitHeader header, out int nul)
    {
        header = null!;
        nul = -1;
        for (var i = start; i < end; i++) if (data[i] == 0) { nul = i; break; }
        if (nul < 0) return false;
        var text = Encoding.UTF8.GetString(data, start, nul - start);
        var fields = text.Split('\u001f');
        if (fields.Length < 4 || !long.TryParse(fields[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestamp)) return false;
        header = new CommitHeader(fields[1], fields[2], timestamp);
        return true;
    }

    private static bool TryReadNumstat(byte[] data, int start, int length, out string path, out int added, out int deleted)
    {
        path = "";
        added = deleted = 0;
        var first = -1;
        var second = -1;
        for (var i = start; i < start + length; i++)
        {
            if (data[i] != (byte)'\t') continue;
            if (first < 0) first = i;
            else { second = i; break; }
        }
        if (first < 0 || second < 0 || second + 1 > start + length) return false;
        var addedText = Encoding.ASCII.GetString(data, start, first - start);
        var deletedText = Encoding.ASCII.GetString(data, first + 1, second - first - 1);
        if ((!int.TryParse(addedText, NumberStyles.None, CultureInfo.InvariantCulture, out added) && addedText != "-")
            || (!int.TryParse(deletedText, NumberStyles.None, CultureInfo.InvariantCulture, out deleted) && deletedText != "-"))
            return false;
        if (addedText == "-") added = 0;
        if (deletedText == "-") deleted = 0;
        path = Encoding.UTF8.GetString(data, second + 1, start + length - second - 1);
        return path.Length > 0 && !path.Contains('\0');
    }

    private static bool IsBot(string name, string email, IReadOnlyList<string> botNames)
    {
        if (name.Contains("[bot]", StringComparison.OrdinalIgnoreCase) || email.Contains("[bot]", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var bot in botNames)
        {
            var trimmedName = name.Trim();
            var trimmedEmail = email.Trim();
            if (string.Equals(trimmedName, bot, StringComparison.OrdinalIgnoreCase)
                || string.Equals(trimmedEmail, bot, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static string? ResolveAuthor(string name, string email, string mode)
    {
        var trimmedName = name.Trim();
        if (mode == "omit") return null;
        if (mode == "name") return trimmedName.Length == 0 ? "unknown" : trimmedName;
        var identity = email.Trim().ToLowerInvariant() + "\n" + trimmedName;
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return "author:" + hash[..12];
    }

    private static int CheckedAdd(int current, int add) =>
        add > int.MaxValue - current ? int.MaxValue : current + add;

    private static async Task<(byte[] Data, bool TooLarge)> ReadCappedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var tooLarge = false;
        var chunk = new byte[8192];
        while (true)
        {
            var read = await stream.ReadAsync(chunk.AsMemory(0, chunk.Length), ct).ConfigureAwait(false);
            if (read == 0) break;
            if (tooLarge) continue;
            if (buffer.Length + read > maxBytes)
            {
                tooLarge = true;
                buffer.SetLength(0);
                continue;
            }
            buffer.Write(chunk, 0, read);
        }
        return (buffer.ToArray(), tooLarge);
    }

    private static async Task<string> ReadErrorAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        var buffer = new byte[4096];
        var collected = new MemoryStream();
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0) break;
            if (collected.Length < maxBytes)
                collected.Write(buffer, 0, (int)Math.Min(read, maxBytes - collected.Length));
        }
        return Encoding.UTF8.GetString(collected.ToArray());
    }

    private static void Kill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch (Exception e) when (e is InvalidOperationException or Win32Exception or NotSupportedException) { /* best effort */ }
    }

    private static HistoryReadResult Failure(string code, string message) =>
        new(null, new[] { new HistoryDiagnostic(code, message) });
}
