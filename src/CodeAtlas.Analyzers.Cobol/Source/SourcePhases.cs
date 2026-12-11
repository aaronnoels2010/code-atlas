using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>
/// Phases 1 to 3 of the analysis: read, format and preprocess.
/// Reads only files of <c>ctx.Order</c> through <c>WorkOrder.ResolvePath</c>. A phase never throws for source text.
/// </summary>
internal static class SourcePhases
{
    /// <summary>read: bytes to physical lines (UTF-8, BOM removed, tabs expanded). Returns null when the file is skipped, after adding a diagnostic.</summary>
    public static SourceFile? Read(PhaseContext ctx, string path, DialectProfile profile) => SourceReader.Read(ctx, path, profile);

    /// <summary>format: fixed or free format per file, comment lines dropped, continuation lines joined, debug lines applied.</summary>
    public static FormattedSource Format(PhaseContext ctx, SourceFile file, DialectProfile profile) => SourceFormatter.Format(ctx, file, profile);

    /// <summary>preprocess: COPY expansion with a stack (cycle, depth, bounded size), REPLACING; lines keep their origin.</summary>
    public static ExpandedSource Preprocess(PhaseContext ctx, FormattedSource source, DialectProfile profile) => SourcePreprocessor.Preprocess(ctx, source, profile);
}
