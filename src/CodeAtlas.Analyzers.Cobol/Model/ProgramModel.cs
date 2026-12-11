using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Model;

internal enum DataArea { WorkingStorage, Linkage, File, LocalStorage }

internal enum PerformForm { Simple, Thru, Times, Until, Varying }

/// <summary>A statement of interest. Every other statement is skipped by the parser.</summary>
internal abstract record Statement(SourceSpan Span);

/// <summary><c>PERFORM target [THRU thruTarget]</c>; an inline PERFORM has an empty target and gives no edge.</summary>
internal sealed record PerformStatement(SourceSpan Span, PerformForm Form, string Target, string? ThruTarget) : Statement(Span);

/// <summary><c>CALL literal</c> (static) or <c>CALL identifier</c> (dynamic). Names are upper case.</summary>
internal sealed record CallStatement(SourceSpan Span, string Target, bool Dynamic) : Statement(Span);

internal sealed record GoToStatement(SourceSpan Span, IReadOnlyList<string> Targets) : Statement(Span);

/// <summary>An <c>EXEC &lt;language&gt; ... END-EXEC</c> block (raw text, language upper case such as SQL or CICS).</summary>
internal sealed record ExecStatement(SourceSpan Span, string Language, string RawText) : Statement(Span);

/// <summary>A data item. Children hold the nested items by the group stack (levels 02 to 49, 88 under their item); 66 and 77 are top-level.</summary>
internal sealed record DataItemModel(int Level, string Name, SourceSpan Span, string? Pic, string? Usage, string? Occurs, string? Redefines,
    DataArea Area, string? Copybook, IReadOnlyList<DataItemModel> Children);

internal sealed record ParagraphModel(string Name, SourceSpan Span, IReadOnlyList<Statement> Statements);

/// <summary>A section with the paragraphs inside it. <see cref="Statements"/> are those before the first paragraph.</summary>
internal sealed record SectionModel(string Name, SourceSpan Span, IReadOnlyList<ParagraphModel> Paragraphs, IReadOnlyList<Statement> Statements);

/// <summary><c>SELECT logical ASSIGN TO assign</c>, with the span of the FD when one was found.</summary>
internal sealed record FileControl(string LogicalName, string? AssignName, string? Organization, string? Access, SourceSpan Span, SourceSpan? FdSpan);

/// <summary>One program. <see cref="Paragraphs"/> and <see cref="Statements"/> are those outside any section.</summary>
internal sealed record ProgramModel(string Name, SourceSpan Span, IReadOnlyList<DataItemModel> DataItems, IReadOnlyList<FileControl> Files,
    IReadOnlyList<SectionModel> Sections, IReadOnlyList<ParagraphModel> Paragraphs, IReadOnlyList<Statement> Statements);

/// <summary>Output of <c>parse</c>.</summary>
internal sealed record ParsedFile(string Path, IReadOnlyList<ProgramModel> Programs, IReadOnlyList<CopyReference> Copies)
{
    public static ParsedFile Empty(string path) => new(path, [], []);
}

/// <summary>A program id and the repo path of the file that declares it (sorted by name, then path).</summary>
internal sealed record ProgramEntry(string Name, string Path);

/// <summary>
/// A statement with its owner and its resolved targets. <see cref="TargetIds"/> are node ids of the program, paragraph, section or external
/// node; more than one id means an ambiguous target (Heuristic).
/// </summary>
internal sealed record Resolution(Statement Statement, string OwnerPath, string OwnerProgram, string? OwnerSection, string? OwnerParagraph,
    IReadOnlyList<string> TargetIds, Confidence Confidence);

/// <summary>Output of <c>link</c>: the parsed files, the program table and the resolutions.</summary>
internal sealed record LinkedModel(IReadOnlyList<ParsedFile> Files, IReadOnlyList<ProgramEntry> ProgramTable, IReadOnlyList<Resolution> Resolutions)
{
    /// <summary>The model when <c>link</c> failed: no resolution, the program table only.</summary>
    public static LinkedModel Unlinked(IReadOnlyList<ParsedFile> files) => new(files,
        files.SelectMany(f => f.Programs.Select(p => new ProgramEntry(p.Name, f.Path)))
            .OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Path, StringComparer.Ordinal).ToList(), []);
}
