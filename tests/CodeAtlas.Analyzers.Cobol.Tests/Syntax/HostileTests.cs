using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Analyzers.Cobol.Syntax;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Syntax;

public sealed class HostileTests
{
    private static readonly string[] Hostile =
    [
        "\u0001CTRL", "A\u0085B", "\ud800LONE", "TAIL\udc00", "A\u2028B\u2029C", "NUL\u0000", "\u007fDEL", "TAB\tNL\nCR\r",
        new string('X', 5000), new string('X', 4999) + "Y", "QUOTE'\"", "SLASH/..", "A#2", "FILLER", "ÄÖÜ-ß", "\ufeffBOM",
    ];

    private static SourceSpan S(string path) => new(path, 1, 1, 1, 2);

    private static IReadOnlyList<Statement> Statements(string h, SourceSpan span) =>
    [
        new PerformStatement(span, PerformForm.Thru, h, h),
        new CallStatement(span, h, false),
        new CallStatement(span, h, true),
        new GoToStatement(span, [h]),
        new SqlStatement(span, "select", h),
        new CicsStatement(span, "link", "program", h, false),
        new CicsStatement(span, "link", "program", h, true),
        new CicsStatement(span, "read", "file", h, false),
        new CicsStatement(span, "start", "transid", h, false),
        new CicsStatement(span, "writeq", "queue", h, false),
    ];

    private static ParsedFile HostileFile(string path, string h)
    {
        var span = S(path);
        var copy = S("copy/" + h + ".cpy");
        var item = new DataItemModel(5, h, copy, h, h, h, h, DataArea.WorkingStorage, copy.FilePath,
            [new DataItemModel(10, h, copy, h, h, h, h, DataArea.Linkage, null, []), new DataItemModel(88, h, span, null, null, null, null, DataArea.File, null, [])]);
        var program = new ProgramModel(h, span, [item, item with { Children = [] }],
            [new FileControl(h, h, h, h, span, span)],
            [new SectionModel(h, span, [new ParagraphModel(h, span, Statements(h, span)), new ParagraphModel(h + "!", span, [])], Statements(h, span))],
            [new ParagraphModel(h, span, Statements(h, span))], Statements(h, span));
        var copyRef = new CopyReference(h, path, span, "copy/" + h + ".cpy", false, []);
        return new ParsedFile(path, [program], [copyRef]);
    }

    private static GraphFragment Run(IReadOnlyList<ParsedFile> files, out DiagnosticBag diagnostics)
    {
        var ctx = SyntaxKit.Context(out diagnostics);
        return SyntaxPhases.Emit(ctx, SyntaxPhases.Link(ctx, files));
    }

    private static void AssertClean(string? s)
    {
        if (s is null) return;
        Assert.Equal(CobolText.Clean(s), s);
    }

    [Fact]
    public void AHostileStringInEveryFieldKindStillGivesAValidGraphWithUniqueIds()
    {
        var files = Hostile.Select((h, i) => HostileFile($"src/{h.Substring(0, Math.Min(h.Length, 12))}-{i}.cbl", h)).ToList();
        var f = Run(files, out var d);

        Assert.Empty(SchemaValidator.Validate(f));
        var ids = f.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        var set = ids.ToHashSet(StringComparer.Ordinal);
        Assert.All(f.Edges, e => { Assert.Contains(e.From, set); Assert.Contains(e.To, set); });
        Assert.True(f.Nodes.Count > 100);

        foreach (var n in f.Nodes)
        {
            AssertClean(n.Id);
            AssertClean(n.Name);
            Assert.True(n.Id.Length <= CobolText.MaxId, n.Id.Length.ToString());
            Assert.True(n.Name.Length <= CobolText.MaxName);
            Assert.False(string.IsNullOrWhiteSpace(n.Name));
            foreach (var kv in n.Facets) { AssertClean(kv.Value); Assert.True(kv.Value.Length <= CobolText.MaxName); }
            if (n.Span is not null) AssertClean(n.Span.FilePath);
        }
        foreach (var e in f.Edges)
        {
            AssertClean(e.From);
            AssertClean(e.To);
            foreach (var kv in e.Facets) { AssertClean(kv.Value); Assert.True(kv.Value.Length <= CobolText.MaxName); }
            if (e.Span is not null) AssertClean(e.Span.FilePath);
        }
        Assert.All(d.ToList(), x => { AssertClean(x.Message); Assert.True(x.Message.Length <= CobolText.MaxMessage); });
    }

    [Fact]
    public void TwoDifferentDirtyNamesThatCleanToTheSameTextKeepDifferentIds()
    {
        var a = HostileFile("src/a.cbl", "NAME\u0001");
        var one = new ParsedFile("src/one.cbl", [a.Programs[0] with { Name = "NAME\u0001" }, a.Programs[0] with { Name = "NAME\u0002" }], []);
        var f = Run([one], out _);
        var programs = f.Nodes.Where(n => n.Facets.TryGetValue("cobol.kind", out var k) && k == "program").ToList();
        Assert.Equal(2, programs.Count);
        Assert.NotEqual(programs[0].Id, programs[1].Id);
        Assert.Empty(SchemaValidator.Validate(f));
    }

    [Fact]
    public void ALongNameKeepsAHashSuffixSoTwoLongNamesDiffer()
    {
        var f = Run([HostileFile("src/a.cbl", new string('X', 5000)), HostileFile("src/b.cbl", new string('X', 4999) + "Y")], out _);
        var prog = f.Nodes.Where(n => n.Facets.GetValueOrDefault("cobol.kind") == "program").ToList();
        Assert.Equal(2, prog.Count);
        Assert.All(prog, n => Assert.Matches("~[0-9a-f]{8}$", n.Id));
        Assert.Empty(SchemaValidator.Validate(f));
    }

    [Fact]
    public void AFileWithAnUnrepresentablePathIsDroppedWithOneDiagnosticAndTheRestSurvives()
    {
        var good = HostileFile("src/good.cbl", "GOOD");
        var bad = HostileFile("../escape.cbl", "BAD");
        var f = Run([bad, good], out var d);
        Assert.Contains(f.Nodes, n => n.Id == "cobol::src/good.cbl#GOOD");
        Assert.DoesNotContain(f.Nodes, n => n.Id.Contains("escape", StringComparison.Ordinal));
        Assert.Empty(SchemaValidator.Validate(f));
        Assert.Contains(d.ToList(), x => x.Code == "cobol.element-dropped");
    }

    [Fact]
    public void BlankTargetsGiveNoEdge()
    {
        var span = S("a.cbl");
        var program = new ProgramModel("P", span, [], [], [], [new ParagraphModel("A", span, [new CallStatement(span, "  ", false), new SqlStatement(span, "select", "　"),
            new CicsStatement(span, "read", "file", " ", false)])], []);
        var f = Run([new ParsedFile("a.cbl", [program], [])], out _);
        Assert.DoesNotContain(f.Edges, e => e.Kind is "calls" or "references");
        Assert.Empty(SchemaValidator.Validate(f));
    }

    [Fact]
    public void SourceTextWithControlCharactersAndSurrogatesEndToEnd()
    {
        var lines = new[]
        {
            "IDENTIFICATION DIVISION.", "PROGRAM-ID. PR\u0001OG\ud800.", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 A\u0085B PIC X\u0001.", "   05 \udc00C PIC 9.",
            "PROCEDURE DIVISION.", "PA\u0007RA.", "  CALL 'EXT\u0002\ud800'.", "  PERFORM PA\u0007RA.", "  EXEC SQL SELECT 1 INTO :X FROM T\u0001B END-EXEC.",
            "  EXEC CICS READ FILE('F\u0003') END-EXEC.",
        };
        var (f, _) = SyntaxKit.Pipeline(null, ("src/a\u0001.cbl", lines));
        Assert.Empty(SchemaValidator.Validate(f));
        Assert.Equal(f.Nodes.Count, f.Nodes.Select(n => n.Id).Distinct().Count());
        Assert.True(f.Nodes.Count >= 7, string.Join(" | ", f.Nodes.Select(n => n.Id)));
    }

    [Fact]
    public void ExtremelyLongSourceNamesAndDeepGroupsEndToEnd()
    {
        var longName = new string('N', 6000);
        var lines = new List<string> { "IDENTIFICATION DIVISION.", "PROGRAM-ID. " + longName + ".", "DATA DIVISION.", "WORKING-STORAGE SECTION.", "01 " + longName + ".", "   05 " + longName + " PIC X." };
        lines.AddRange(["PROCEDURE DIVISION.", longName + ".", "  CALL '" + longName + "'."]);
        var (f, _) = SyntaxKit.Pipeline(null, ("a.cbl", lines.ToArray()));
        Assert.Empty(SchemaValidator.Validate(f));
        Assert.All(f.Nodes, n => Assert.True(n.Id.Length <= CobolText.MaxId));
    }
}
