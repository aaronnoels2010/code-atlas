namespace CodeAtlas.Analyzers.Cobol.Dialect;

/// <summary>The built-in profiles as data tables. The only lookup by name in the project is <see cref="TryGet"/>.</summary>
internal static class DialectProfiles
{
    public const string IbmEnterprise = "ibm-enterprise";

    public static readonly IReadOnlyList<string> BuiltInExtensions = [".cbl", ".cob", ".cobol", ".cpy", ".copy", ".pco"];

    private static readonly string[] ReservedWordData =
    [
        "ACCEPT", "ADD", "ALTER", "AND", "AT", "CALL", "CANCEL", "CLOSE", "COMPUTE", "CONTINUE", "COPY", "DELETE", "DISPLAY",
        "DIVIDE", "ELSE", "END-ADD", "END-CALL", "END-COMPUTE", "END-DELETE", "END-DISPLAY", "END-DIVIDE", "END-EVALUATE",
        "END-EXEC", "END-IF", "END-MULTIPLY", "END-PERFORM", "END-READ", "END-RETURN", "END-REWRITE", "END-SEARCH", "END-START",
        "END-STRING", "END-SUBTRACT", "END-UNSTRING", "END-WRITE", "ENTRY", "EVALUATE", "EXEC", "EXIT", "GOBACK", "GO", "IF",
        "INITIALIZE", "INSPECT", "INVOKE", "MERGE", "MOVE", "MULTIPLY", "NEXT", "NOT", "OPEN", "OR", "PERFORM", "READ", "RELEASE",
        "REPLACE", "RETURN", "REWRITE", "SEARCH", "SET", "SORT", "START", "STOP", "STRING", "SUBTRACT", "THEN", "THRU", "THROUGH",
        "TIMEOUT", "UNSTRING", "UNTIL", "VARYING", "WHEN", "WRITE",
    ];

    private static readonly string[] Sorted = ReservedWordData.OrderBy(w => w, StringComparer.Ordinal).Distinct(StringComparer.Ordinal).ToArray();

    private static readonly string[] SystemIncludes = ["SQLCA", "SQLDA"];

    private static readonly ReservedWordChanges NoChanges = new([], []);
    private static readonly FixedColumns StandardColumns = new(6, 7, 11, 72);

    // DFH*/CMQ* prefixes only in profiles that parse EXEC CICS: those toolchains supply the CICS/MQ
    // copybooks (DFHBMSCA, CMQODV, ...), so a missing member is not a repo defect. gnucobol parses
    // SQL only and supplies no CICS/MQ copybooks, so it has no prefixes (SQLCA/SQLDA stay in all
    // profiles because all three parse EXEC SQL). A vendored member still resolves in every profile.
    private static DialectProfile Make(string name, string tie, string[] copybookExtensions, string[] execBlocks, bool ignoreSet, string[] systemIncludePrefixes) => new(
        name, "auto", StandardColumns, 8, BuiltInExtensions, copybookExtensions, ["copy", "src/copybooks"], NoChanges, execBlocks, "comment", true,
        tie, true, ignoreSet, Sorted, SystemIncludes, systemIncludePrefixes);

    private static readonly DialectProfile[] Table =
    [
        Make("gnucobol", "free", [".cpy", ".copy", ""], ["SQL"], false, []),
        Make(IbmEnterprise, "fixed", [".cpy", ".copy", ".cbl", ""], ["SQL", "CICS", "DLI"], false, ["DFH", "CMQ"]),
        Make("microfocus", "fixed", [".cbl", ".cob"], ["SQL", "CICS"], true, ["DFH", "CMQ"]),
    ];

    /// <summary>Profile names, ordinal sorted.</summary>
    public static IReadOnlyList<string> Names { get; } = Table.Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

    public static DialectProfile Default => Get(IbmEnterprise);

    /// <summary>Case-sensitive lookup.</summary>
    public static bool TryGet(string name, out DialectProfile? profile)
    {
        profile = Table.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.Ordinal));
        return profile is not null;
    }

    public static DialectProfile Get(string name) =>
        TryGet(name, out var p) ? p! : throw new ArgumentException("Unknown dialect.", nameof(name));
}
