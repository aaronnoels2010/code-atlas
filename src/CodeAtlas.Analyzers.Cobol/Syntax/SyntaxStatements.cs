using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>One table reference of an EXEC SQL block. <see cref="Verb"/> is select, insert, update, delete, merge or declare; names are upper case.</summary>
internal sealed record SqlStatement(SourceSpan Span, string Verb, string Table) : Statement(Span);

/// <summary>
/// One fact of an EXEC CICS block. <see cref="Verb"/> is link, xctl, load, start, read, write, rewrite, delete, readq or writeq (lower case);
/// <see cref="Kind"/> is program, file, transid or queue. <see cref="Dynamic"/> is true when the operand is given by a variable.
/// </summary>
internal sealed record CicsStatement(SourceSpan Span, string Verb, string Kind, string Name, bool Dynamic) : Statement(Span);
