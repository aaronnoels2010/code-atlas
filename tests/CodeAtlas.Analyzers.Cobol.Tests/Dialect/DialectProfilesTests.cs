using CodeAtlas.Analyzers.Cobol.Dialect;

namespace CodeAtlas.Analyzers.Cobol.Tests.Dialect;

public sealed class DialectProfilesTests
{
    private static readonly string[] BuiltIn = [".cbl", ".cob", ".cobol", ".cpy", ".copy", ".pco"];

    [Fact]
    public void ThreeBuiltInProfilesExistAndDefaultIsIbm()
    {
        Assert.Equal(["gnucobol", "ibm-enterprise", "microfocus"], DialectProfiles.Names);
        Assert.Equal("ibm-enterprise", DialectProfiles.Default.Name);
        Assert.False(DialectProfiles.TryGet("IBM-ENTERPRISE", out _));
        Assert.True(DialectProfiles.TryGet("gnucobol", out var gnu));
        Assert.Equal("gnucobol", gnu!.Name);
    }

    [Theory]
    [InlineData("ibm-enterprise")]
    [InlineData("gnucobol")]
    [InlineData("microfocus")]
    public void CommonDefaults(string name)
    {
        var p = DialectProfiles.Get(name);
        Assert.Equal("auto", p.SourceFormat);
        Assert.Equal(new FixedColumns(6, 7, 11, 72), p.Fixed);
        Assert.Equal(8, p.TabStop);
        Assert.Equal(BuiltIn, p.Extensions);
        Assert.Equal(["copy", "src/copybooks"], p.CopybookPaths);
        Assert.Equal("comment", p.DebugLines);
        Assert.True(p.CopyReplacing);
        Assert.True(p.HonorFormatDirective);
        Assert.Empty(p.ReservedWords.Add);
        Assert.Empty(p.ReservedWords.Remove);
        Assert.Contains("TIMEOUT", p.BaseReservedWords);
        Assert.Contains("PERFORM", p.BaseReservedWords);
    }

    [Theory]
    [InlineData("ibm-enterprise")]
    [InlineData("gnucobol")]
    [InlineData("microfocus")]
    public void EveryProfileNamesTheSystemSqlIncludes(string name) =>
        Assert.Equal(["SQLCA", "SQLDA"], DialectProfiles.Get(name).SystemIncludes);

    [Theory]
    [InlineData("ibm-enterprise", new string[] { "DFH", "CMQ" })]
    [InlineData("microfocus", new string[] { "DFH", "CMQ" })]
    [InlineData("gnucobol", new string[] { })]
    public void SystemIncludePrefixesMatchTheCicsParsingProfiles(string name, string[] expected)
    {
        // Only profiles that parse EXEC CICS supply DFH*/CMQ* copybooks; gnucobol (SQL only) has none.
        var p = DialectProfiles.Get(name);
        Assert.Equal(expected, p.SystemIncludePrefixes);
        Assert.Equal(name != "gnucobol", p.IsSystemInclude("DFHBMSCA"));
        Assert.Equal(name != "gnucobol", p.IsSystemInclude("cmqodv"));
        Assert.True(p.IsSystemInclude("SQLCA"));
        Assert.False(p.IsSystemInclude("NOCOPY1"));
    }

    [Fact]
    public void IbmEnterpriseFields()
    {
        var p = DialectProfiles.Get("ibm-enterprise");
        Assert.Equal("fixed", p.TieFormat);
        Assert.Equal([".cpy", ".copy", ".cbl", ""], p.CopybookExtensions);
        Assert.Equal(["SQL", "CICS", "DLI"], p.ExecBlocks);
        Assert.False(p.IgnoreSetDirectives);
    }

    [Fact]
    public void GnuCobolFields()
    {
        var p = DialectProfiles.Get("gnucobol");
        Assert.Equal("free", p.TieFormat);
        Assert.Equal([".cpy", ".copy", ""], p.CopybookExtensions);
        Assert.Equal(["SQL"], p.ExecBlocks);
        Assert.False(p.IgnoreSetDirectives);
    }

    [Fact]
    public void MicroFocusFields()
    {
        var p = DialectProfiles.Get("microfocus");
        Assert.Equal("fixed", p.TieFormat);
        Assert.Equal([".cbl", ".cob"], p.CopybookExtensions);
        Assert.Equal(["SQL", "CICS"], p.ExecBlocks);
        Assert.True(p.IgnoreSetDirectives);
    }

    [Fact]
    public void ReservedWordTableIsUpperCaseSortedAndDistinct()
    {
        var words = DialectProfiles.Default.BaseReservedWords;
        Assert.All(words, w => Assert.Equal(w.ToUpperInvariant(), w));
        Assert.Equal(words.OrderBy(w => w, StringComparer.Ordinal).Distinct(StringComparer.Ordinal), words);
    }
}
