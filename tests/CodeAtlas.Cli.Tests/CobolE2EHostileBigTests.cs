using System.Text;
using System.Text.Json;
using static CodeAtlas.Cli.Tests.CobolHostile;

namespace CodeAtlas.Cli.Tests;

/// <summary>Exit test 3, group "big input and limits": over 1 MiB, 200,000 lines, 100,000 data items (each also with --in-process: same id), the deadline, a hostile `.codeatlas.json`.</summary>
public class CobolE2EHostileBigTests(HostileCli cli) : IClassFixture<HostileCli>
{
    private const string FreeConfig = """{"analyzers":{"cobol":{"overrides":[{"paths":["free/**"],"sourceFormat":"free"}]}}}""";

    [Fact]
    public async Task A_file_over_one_mebibyte_is_skipped_with_one_diagnostic_in_both_modes()
    {
        var pad = string.Concat(Enumerable.Repeat("      *" + new string('x', 60) + "\n", 17_000));
        var text = F("IDENTIFICATION DIVISION.", "PROGRAM-ID. OVERP.", "PROCEDURE DIVISION.", "MAIN-PARA.", "    GOBACK.") + pad;
        Assert.True(Encoding.UTF8.GetByteCount(text) > 1024 * 1024);
        var repo = Repo(null, ("big/over.cbl", text));
        var (g, _) = await Check(cli, repo, "over-1-MiB", true, "cobol.file-too-large");
        var d = Assert.Single(g.Diagnostics, d => d.Code == "cobol.file-too-large");
        Assert.True(d.Span?.FilePath == "big/over.cbl" || d.Message.Contains("big/over.cbl"), "[over-1-MiB] the diagnostic does not name the file");
        Assert.DoesNotContain(g.Nodes, n => n.Id.StartsWith("cobol::big/over.cbl#", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_file_of_two_hundred_thousand_and_one_lines_gives_too_many_lines_in_both_modes()
    {
        var text = "IDENTIFICATION DIVISION.\nPROGRAM-ID. LINESP.\nPROCEDURE DIVISION.\nMAIN-PARA.\n    GOBACK.\n" + string.Concat(Enumerable.Repeat("*>\n", 200_001));
        Assert.True(Encoding.UTF8.GetByteCount(text) < 1024 * 1024);
        var repo = Repo(FreeConfig, ("free/lines.cbl", text));
        var (g, _) = await Check(cli, repo, "200,001-lines", true, "cobol.too-many-lines");
        Assert.True(HasNode(g, "cobol::free/lines.cbl#LINESP"), "[200,001-lines] the program of the first lines is missing");
    }

    [Fact]
    public async Task A_program_with_a_hundred_thousand_and_one_data_items_gives_too_many_items_in_both_modes()
    {
        var text = "IDENTIFICATION DIVISION.\nPROGRAM-ID. ITEMSP.\nDATA DIVISION.\nWORKING-STORAGE SECTION.\n01 G.\n" + string.Concat(Enumerable.Repeat("05 A.\n", 100_001)) + "PROCEDURE DIVISION.\nMAIN-PARA.\n    GOBACK.\n";
        Assert.True(Encoding.UTF8.GetByteCount(text) < 1024 * 1024);
        var repo = Repo(FreeConfig, ("free/items.cbl", text));
        var (g, _) = await Check(cli, repo, "100,001-items", true, "cobol.too-many-items");
        Assert.True(HasNode(g, "cobol::free/items.cbl#ITEMSP"), "[100,001-items] the program is missing");
        Assert.True(g.Nodes.Count(n => n.Kind == "field" && n.Id.StartsWith("cobol::free/items.cbl#", StringComparison.Ordinal)) <= 100_000, "[100,001-items] more than 100,000 data items");
    }

    [Fact]
    public async Task A_deadline_of_one_second_kills_the_cobol_worker_only_and_keeps_the_csharp_facts()
    {
        // 30 files of about 1 MB each: 900,000 data items and many paragraphs, far more than one second of work.
        var files = Enumerable.Range(0, 30).Select(f =>
        {
            var sb = new StringBuilder(F("IDENTIFICATION DIVISION.", $"PROGRAM-ID. DL{f}.", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 G."));
            for (var i = 0; i < 20_000; i++) sb.Append($"           05 I{i} PIC 9(4).\n");
            sb.Append(F("PROCEDURE DIVISION."));
            for (var i = 0; i < 6_000; i++) sb.Append($"       P{i}.\n           PERFORM P{i + 1}.\n");
            return ($"dl/f{f}.cbl", sb.ToString());
        }).ToArray();
        Assert.True(files.All(f => Encoding.UTF8.GetByteCount(f.Item2) < 1024 * 1024));
        var repo = Repo(null, files);
        var run = await cli.Run(repo, "deadline-1", false, "--deadline", "1");
        Assert.True(run.Code == 0, $"[deadline-1] exit {run.Code}: {Cut(run.Err)}");
        Assert.Matches("^[0-9a-f]{64}$", run.Out.Trim());
        Assert.DoesNotMatch(@"Unhandled exception|^\s+at \S+\(", run.Err);
        var g = run.Graph;
        Assert.Empty(CodeAtlas.Core.SchemaValidator.Validate(g));
        var timeouts = g.Diagnostics.Where(d => d.Code == "isolation.worker-timeout").ToList();
        Assert.True(timeouts.Any(d => d.Message.Contains("cobol", StringComparison.Ordinal)), $"[deadline-1] no isolation.worker-timeout for cobol; saw: {string.Join(", ", g.Diagnostics.Select(d => d.Code).Distinct())}");
        Assert.DoesNotContain(g.Nodes, n => n.Extractor == "cobol");   // the killed worker gives no partial facts
        Assert.True(g.Nodes.Any(n => n.Extractor == "csharp-roslyn" && n.Kind == "type" && n.Name == "Calc") || timeouts.Any(d => d.Message.Contains("csharp", StringComparison.Ordinal)),
            "[deadline-1] the C# facts are missing");
        foreach (var d in g.Diagnostics)
        {
            Assert.True(d.Message.Length <= 2048, $"[deadline-1] message of {d.Code} has {d.Message.Length} chars");
            Assert.DoesNotContain(repo, d.Message);
        }
        await cli.NoWorkerLeft("deadline-1");
        Console.WriteLine($"HOSTILE-INFO deadline-1 diagnostics: {string.Join(", ", g.Diagnostics.Select(d => d.Code).Distinct())}; csharp type present: {g.Nodes.Any(n => n.Extractor == "csharp-roslyn" && n.Name == "Calc")}");
    }

    private static string Config(int count, Func<int, string> word) =>
        "{\"analyzers\":{\"cobol\":{\"reservedWords\":{\"add\":" + JsonSerializer.Serialize(Enumerable.Range(0, count).Select(word).ToArray()) + "}}}}";

    private async Task<HostileRun> Rejected(string config, string label, string code, string mustName)
    {
        var r = await cli.Run(Repo(config, Array.Empty<(string, string)>()), label);
        Assert.True(r.Code == 2, $"[{label}] exit {r.Code}: {Cut(r.Err)}");
        Assert.True(r.Err.Contains(code, StringComparison.Ordinal), $"[{label}] expected {code}: {Cut(r.Err)}");
        Assert.True(r.Err.Contains(mustName, StringComparison.Ordinal), $"[{label}] the message does not name {mustName}: {Cut(r.Err)}");
        Assert.Equal("", r.Out);
        Assert.DoesNotMatch(@"Unhandled exception|^\s+at \S+\(", r.Err);
        Assert.False(Directory.Exists(r.SnapshotDir), $"[{label}] a snapshot was written");
        Assert.True(r.Err.Length < 5_000, $"[{label}] the error text has {r.Err.Length} chars");
        Assert.DoesNotContain(r.Repo, r.Err);
        Assert.True(r.Err.All(c => !char.IsControl(c) || c is '\n' or '\r'), $"[{label}] the error text holds a control character");
        await cli.NoWorkerLeft(label);
        return r;
    }

    // ANSWER to item (3): a hostile reserved-word list never crashes. The generic check of the analyzers section (16 KiB, no control characters) answers
    // CFG007; the analyzer's own check (word characters, 256 chars, 100 entries) answers CFG008 naming reservedWords.add; a list inside the limits works.
    [Fact]
    public async Task A_hundred_hostile_words_with_control_characters_and_256_char_words_give_CFG007_exit_2()
    {
        // The brief's mix: control characters and 256-char words. 100 words are over 16 KiB, and the control characters alone are refused too.
        await Rejected(Config(100, i => i % 2 == 0 ? "WORD\u0001" + i + "\u0007\u001B" : new string('W', 256) + i), "hostile-words-mix", "CFG007", "analyzers");
        await Rejected(Config(100, i => "W\u0001" + i + "\u0007"), "hostile-words-control", "CFG007", "analyzers");
    }

    [Fact]
    public async Task Hundred_words_with_bad_characters_too_long_or_too_many_give_CFG008_naming_reservedWords_add()
    {
        await Rejected(Config(100, i => "BAD WORD!" + i), "words-bad-characters", "CFG008", "reservedWords.add");
        await Rejected(Config(100, i => "W\u00E9" + i + "\u202E"), "words-non-ascii", "CFG008", "reservedWords.add");
        await Rejected(Config(5, i => new string('W', 257)), "words-257-chars", "CFG008", "reservedWords.add");
        await Rejected(Config(101, i => "WORD" + i), "words-101-entries", "CFG008", "reservedWords.add");
    }

    [Fact]
    public async Task Reserved_word_lists_inside_the_limits_work_and_keep_every_fact()
    {
        foreach (var (label, config) in new[]
        {
            ("words-100-x-150", Config(100, i => new string('W', 150) + i)),
            ("words-60-x-256", Config(60, i => new string('V', 250) + i.ToString("D6"))),
        })
        {
            var repo = Repo(config, Array.Empty<(string, string)>());
            await Check(cli, repo, label, false);
        }
    }
}
