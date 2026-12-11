namespace CodeAtlas.Analyzers.Cobol.Dialect;

/// <summary>Fixed-format column rules (1-based). Order: SequenceArea &lt; IndicatorColumn &lt;= AreaAEnd &lt; TextEnd.</summary>
internal sealed record FixedColumns(int SequenceArea, int IndicatorColumn, int AreaAEnd, int TextEnd);

/// <summary>Words added to or removed from the reserved-word table. Both lists are upper case, sorted and distinct.</summary>
internal sealed record ReservedWordChanges(IReadOnlyList<string> Add, IReadOnlyList<string> Remove);

/// <summary>
/// One dialect as DATA. The fields mirror the JSON of <c>analyzers.cobol</c> (contract section 3). The parser reads fields only and never
/// branches on <see cref="Name"/>. Extra data fields, which are not JSON keys: <see cref="TieFormat"/>, <see cref="HonorFormatDirective"/>,
/// <see cref="IgnoreSetDirectives"/>, <see cref="BaseReservedWords"/>, <see cref="SystemIncludes"/> and <see cref="SystemIncludePrefixes"/>
/// (upper case names and name prefixes of COPY / <c>EXEC SQL INCLUDE</c> members that the vendor supplies: a missing one gives no diagnostic).
/// </summary>
internal sealed record DialectProfile(
    string Name,
    string SourceFormat,
    FixedColumns Fixed,
    int TabStop,
    IReadOnlyList<string> Extensions,
    IReadOnlyList<string> CopybookExtensions,
    IReadOnlyList<string> CopybookPaths,
    ReservedWordChanges ReservedWords,
    IReadOnlyList<string> ExecBlocks,
    string DebugLines,
    bool CopyReplacing,
    string TieFormat,
    bool HonorFormatDirective,
    bool IgnoreSetDirectives,
    IReadOnlyList<string> BaseReservedWords,
    IReadOnlyList<string> SystemIncludes,
    IReadOnlyList<string> SystemIncludePrefixes)
{
    /// <summary>True when the upper-cased member name is a system include of this profile: an exact <see cref="SystemIncludes"/> name, or a name with a <see cref="SystemIncludePrefixes"/> prefix.</summary>
    public bool IsSystemInclude(string name)
    {
        var upper = name.ToUpperInvariant();
        return SystemIncludes.Contains(upper, StringComparer.Ordinal)
            // An empty prefix must never match: StartsWith("") is true for every name.
            || SystemIncludePrefixes.Any(p => p.Length > 0 && upper.StartsWith(p, StringComparison.Ordinal));
    }
}
