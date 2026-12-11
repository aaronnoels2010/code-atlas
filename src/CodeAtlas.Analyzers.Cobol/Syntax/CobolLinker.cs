using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// Link: program table, CALL and PERFORM resolution. Iterative and linear: a PERFORM cycle is just two resolutions, nothing follows a target.
/// The result does not depend on the order of the input files (they are sorted by path first).
/// </summary>
internal static class CobolLinker
{
    public const int PerformRangeLimit = 1000;

    private sealed class ProgramInfo
    {
        public required string Path { get; init; }
        public required ProgramModel Program { get; init; }
        public List<(string? Section, string Name)> Flat { get; } = [];
        public Dictionary<(string, string), int> ParagraphBySection { get; } = [];
        public Dictionary<string, int> FirstParagraph { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, int> SectionIndex { get; } = new(StringComparer.Ordinal);
        public List<string> Sections { get; } = [];
    }

    public static LinkedModel Run(PhaseContext ctx, IReadOnlyList<ParsedFile> input)
    {
        var files = input.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        var table = new List<ProgramEntry>();
        foreach (var f in files) foreach (var p in f.Programs) table.Add(new ProgramEntry(p.Name, f.Path));
        table = table.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Path, StringComparer.Ordinal).ToList();
        var byName = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var e in table)
        {
            if (!byName.TryGetValue(e.Name, out var list)) byName[e.Name] = list = [];
            list.Add(e.Path);
        }

        var resolutions = new List<Resolution>();
        var steps = 0;
        foreach (var file in files)
        {
            foreach (var program in file.Programs)
            {
                var info = Index(file.Path, program);
                void Visit(IReadOnlyList<Statement> statements, string? section, string? paragraph)
                {
                    foreach (var s in statements)
                    {
                        if ((++steps & 0xFFF) == 0) { ctx.Cancellation.ThrowIfCancellationRequested(); ctx.Budgets.CheckResources(); }
                        var r = Resolve(ctx, info, byName, s, section, paragraph);
                        if (r is not null) resolutions.Add(r);
                    }
                }
                Visit(program.Statements, null, null);
                foreach (var para in program.Paragraphs) Visit(para.Statements, null, para.Name);
                foreach (var sec in program.Sections)
                {
                    Visit(sec.Statements, sec.Name, null);
                    foreach (var para in sec.Paragraphs) Visit(para.Statements, sec.Name, para.Name);
                }
            }
        }
        return new LinkedModel(files, table, resolutions);
    }

    private static ProgramInfo Index(string path, ProgramModel program)
    {
        var info = new ProgramInfo { Path = path, Program = program };
        void AddParagraph(string? section, string name)
        {
            var i = info.Flat.Count;
            info.Flat.Add((section, name));
            info.ParagraphBySection.TryAdd((section ?? "", name), i);
            info.FirstParagraph.TryAdd(name, i);
        }
        foreach (var p in program.Paragraphs) AddParagraph(null, p.Name);
        foreach (var s in program.Sections)
        {
            info.SectionIndex.TryAdd(s.Name, info.Sections.Count);
            info.Sections.Add(s.Name);
            foreach (var p in s.Paragraphs) AddParagraph(s.Name, p.Name);
        }
        return info;
    }

    private static Resolution? Resolve(PhaseContext ctx, ProgramInfo info, Dictionary<string, List<string>> byName, Statement s, string? section, string? paragraph)
    {
        Resolution Make(IReadOnlyList<string> ids, Confidence c) =>
            new(s, info.Path, info.Program.Name, section, paragraph, ids, c);

        switch (s)
        {
            case PerformStatement perform:
            {
                var ids = ResolvePerform(ctx, info, perform, section);
                return ids.Count == 0 ? null : Make(ids, Confidence.Exact);
            }
            case GoToStatement go:
            {
                var ids = new List<string>();
                foreach (var name in go.Targets)
                    if (ResolveName(info, section, name) is { } r) ids.Add(IdOf(info, r));
                return ids.Count == 0 ? null : Make(ids, Confidence.Exact);
            }
            case CallStatement call:
                return !Usable(call.Target) ? null : ResolveCall(ctx, info.Path, byName, s, call.Target, call.Dynamic, false, call.Span, Make);
            case SqlStatement sql:
                return !Usable(sql.Table) ? null : Make([CobolIds.ExternalTable(sql.Table)], Confidence.Exact);
            case CicsStatement cics:
                if (!Usable(cics.Name)) return null;
                return cics.Kind == "program"
                    ? ResolveCall(ctx, info.Path, byName, s, cics.Name, cics.Dynamic, true, cics.Span, Make)
                    // A variable operand names a data item, not the file/queue/transid value: Unresolved, as for a dynamic PROGRAM.
                    : Make([CobolIds.ExternalCics(cics.Kind, cics.Name)], cics.Dynamic ? Confidence.Unresolved : Confidence.Exact);
            default:
                return null;
        }
    }

    private static bool Usable(string name) => !string.IsNullOrWhiteSpace(CobolText.Clean(name));

    private static Resolution ResolveCall(PhaseContext ctx, string path, Dictionary<string, List<string>> byName, Statement s, string target, bool dynamic, bool cics,
        SourceSpan span, Func<IReadOnlyList<string>, Confidence, Resolution> make)
    {
        if (dynamic) return make([CobolIds.ExternalProgram(target)], Confidence.Unresolved);
        if (!byName.TryGetValue(target, out var paths))
            return cics ? make([CobolIds.ExternalCics("program", target)], Confidence.Exact) : make([CobolIds.ExternalProgram(target)], Confidence.Unresolved);
        if (paths.Count == 1) return make([CobolIds.Program(paths[0], target)], Confidence.Exact);
        ctx.Diagnostics.Add(CobolTexts.CodeCallAmbiguous, string.Format(SyntaxTexts.CallAmbiguous, target, paths.Count), span);
        return make(paths.Select(p => CobolIds.Program(p, target)).ToList(), Confidence.Heuristic);
    }

    /// <summary>(true, index in Sections) or (false, index in Flat).</summary>
    private static (bool IsSection, int Index)? ResolveName(ProgramInfo info, string? ownerSection, string name)
    {
        if (info.ParagraphBySection.TryGetValue((ownerSection ?? "", name), out var inOwn)) return (false, inOwn);
        if (info.SectionIndex.TryGetValue(name, out var sec)) return (true, sec);
        if (info.FirstParagraph.TryGetValue(name, out var any)) return (false, any);
        return null;
    }

    private static string IdOf(ProgramInfo info, (bool IsSection, int Index) r) =>
        r.IsSection
            ? CobolIds.Section(info.Path, info.Program.Name, info.Sections[r.Index])
            : CobolIds.Paragraph(info.Path, info.Program.Name, info.Flat[r.Index].Section, info.Flat[r.Index].Name);

    private static List<string> ResolvePerform(PhaseContext ctx, ProgramInfo info, PerformStatement p, string? ownerSection)
    {
        var ids = new List<string>();
        if (ResolveName(info, ownerSection, p.Target) is not { } start) return ids;
        if (p.ThruTarget is null || p.Form != PerformForm.Thru) { ids.Add(IdOf(info, start)); return ids; }

        var startSection = start.IsSection ? null : info.Flat[start.Index].Section;
        var end = ResolveName(info, startSection, p.ThruTarget);
        if (end is not { } e || e.IsSection != start.IsSection || e.Index < start.Index) { ids.Add(IdOf(info, start)); return ids; }

        var count = e.Index - start.Index + 1;
        var take = Math.Min(count, PerformRangeLimit);
        if (count > PerformRangeLimit)
            ctx.Diagnostics.Add(CobolTexts.CodePerformRangeTooLarge, string.Format(SyntaxTexts.PerformRangeTooLarge, p.Target, p.ThruTarget, PerformRangeLimit), p.Span);
        for (var i = 0; i < take; i++) ids.Add(IdOf(info, (start.IsSection, start.Index + i)));
        return ids;
    }
}
