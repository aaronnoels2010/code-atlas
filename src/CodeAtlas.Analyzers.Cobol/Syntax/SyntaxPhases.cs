using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// Phases 4 to 7: scan, parse, link and emit. Every string from source text goes through <see cref="CobolText"/>; every node and edge goes through <c>ctx.Budgets</c>.
/// </summary>
internal static class SyntaxPhases
{
    /// <summary>scan: tokens with original spans; names, literals, numbers, periods and raw EXEC blocks.</summary>
    public static TokenStream Scan(PhaseContext ctx, ExpandedSource source, DialectProfile profile) => new CobolScanner(ctx, source).Run();

    /// <summary>parse: divisions, programs, SELECT/FD, data items, sections, paragraphs and statements of interest.</summary>
    public static ParsedFile Parse(PhaseContext ctx, TokenStream tokens, DialectProfile profile) => new CobolParser(ctx, tokens, profile).Run();

    /// <summary>link, once per work order: program table, CALL and PERFORM resolution, ambiguity.</summary>
    public static LinkedModel Link(PhaseContext ctx, IReadOnlyList<ParsedFile> files) => CobolLinker.Run(ctx, files);

    /// <summary>emit, once per work order: sorted ordinal, deterministic. Returns nodes and edges (and any diagnostics of its own, merged with <c>ctx.Diagnostics</c>).</summary>
    public static GraphFragment Emit(PhaseContext ctx, LinkedModel model) => new CobolEmitter(ctx, model).Run();
}
