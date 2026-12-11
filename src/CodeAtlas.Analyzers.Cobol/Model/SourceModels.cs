using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Model;

/// <summary>Output of <c>read</c>: the physical lines of one file (BOM removed, tabs expanded, original line numbers).</summary>
internal sealed record SourceFile(string Path, IReadOnlyList<PhysicalLine> Lines, bool HadBom)
{
    public static SourceFile Empty(string path) => new(path, [], false);
}

/// <summary>Output of <c>format</c>: logical lines (comments dropped, continuation lines joined, debug lines applied).</summary>
internal sealed record FormattedSource(string Path, IReadOnlyList<LogicalLine> Lines)
{
    public static FormattedSource Empty(string path) => new(path, []);
}

/// <summary>One pair of <c>REPLACING ==from== BY ==to==</c>.</summary>
internal sealed record ReplacingPair(string From, string To);

/// <summary>A <c>COPY</c> (or <c>EXEC SQL INCLUDE</c>) statement. <see cref="Span"/> is the statement in the including file.</summary>
/// <param name="Name">The member name as written, upper case.</param>
/// <param name="FromPath">Repo path of the file that holds the statement.</param>
/// <param name="ResolvedPath">Repo path of the copybook, or null when it was not found.</param>
/// <param name="IsSqlInclude">True for <c>EXEC SQL INCLUDE</c>: a dependency edge only, no expansion.</param>
internal sealed record CopyReference(string Name, string FromPath, SourceSpan Span, string? ResolvedPath, bool IsSqlInclude,
    IReadOnlyList<ReplacingPair> Replacing);

/// <summary>Output of <c>preprocess</c>: logical lines with COPY expanded (each line keeps its origin) and every COPY seen.</summary>
internal sealed record ExpandedSource(string Path, IReadOnlyList<LogicalLine> Lines, IReadOnlyList<CopyReference> Copies)
{
    public static ExpandedSource Empty(string path) => new(path, [], []);
}

internal enum TokenKind { Word, Literal, Number, Period, ExecBlock, Other }

/// <summary>A token with its ORIGINAL span. For <see cref="TokenKind.ExecBlock"/> the text is the raw <c>EXEC ... END-EXEC</c> block.</summary>
internal sealed record Token(TokenKind Kind, string Text, SourceSpan Span);

/// <summary>Output of <c>scan</c>.</summary>
internal sealed record TokenStream(string Path, IReadOnlyList<Token> Tokens, IReadOnlyList<CopyReference> Copies)
{
    public static TokenStream Empty(string path) => new(path, [], []);
}
