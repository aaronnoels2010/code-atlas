namespace CodeAtlas.Analyzers.Cobol.Model;

/// <summary>An exact place in an ORIGINAL file: repo-relative path, 1-based line, 1-based UTF-16 column.</summary>
internal readonly record struct SourcePosition(string File, int Line, int Column);
