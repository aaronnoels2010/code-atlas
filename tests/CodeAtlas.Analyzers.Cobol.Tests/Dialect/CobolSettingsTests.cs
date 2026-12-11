using System.Text;
using CodeAtlas.Analyzers.Cobol.Dialect;

namespace CodeAtlas.Analyzers.Cobol.Tests.Dialect;

public sealed class CobolSettingsTests
{
    public const string ContractExample = """
    { "dialect": "ibm-enterprise", "sourceFormat": "auto",
      "fixed": { "indicatorColumn": 7, "areaAEnd": 11, "textEnd": 72, "sequenceArea": 6 },
      "tabStop": 8, "extensions": [".cbl", ".cob"], "copybookExtensions": [".cpy", ".copy", ""],
      "copybookPaths": ["copy", "src/copybooks"],
      "reservedWords": { "add": ["XYZ-VERB"], "remove": ["TIMEOUT"] },
      "execBlocks": ["SQL", "CICS", "DLI"], "debugLines": "comment", "copyReplacing": true,
      "overrides": [ { "paths": ["legacy/**"], "sourceFormat": "fixed", "dialect": "ibm-enterprise" } ] }
    """;

    private static CobolSettings Ok(string json)
    {
        Assert.True(CobolSettings.TryParse(json, out var s, out var problems), string.Join("; ", problems));
        return s!;
    }

    private static IReadOnlyList<string> Problems(string json)
    {
        Assert.False(CobolSettings.TryParse(json, out var s, out var problems));
        Assert.Null(s);
        Assert.NotEmpty(problems);
        return problems;
    }

    // canonical form

    [Fact]
    public void EmptyObjectIsOkAndCanonicalIsEmptyObject()
    {
        Assert.Equal("{}", Ok("{}").CanonicalJson);
        Assert.Equal("{}", Ok("  { }  ").CanonicalJson);
    }

    [Fact]
    public void ContractExampleParsesAndCanonicalIsKeySortedAndStable()
    {
        var canonical = Ok(ContractExample).CanonicalJson;
        Assert.Equal(
            """{"copyReplacing":true,"copybookExtensions":[".cpy",".copy",""],"copybookPaths":["copy","src/copybooks"],"debugLines":"comment","dialect":"ibm-enterprise","execBlocks":["CICS","DLI","SQL"],"extensions":[".cbl",".cob"],"fixed":{"areaAEnd":11,"indicatorColumn":7,"sequenceArea":6,"textEnd":72},"overrides":[{"dialect":"ibm-enterprise","paths":["legacy/**"],"sourceFormat":"fixed"}],"reservedWords":{"add":["XYZ-VERB"],"remove":["TIMEOUT"]},"sourceFormat":"auto","tabStop":8}""",
            canonical);
        Assert.Equal(canonical, Ok(canonical).CanonicalJson);
    }

    [Fact]
    public void KeyOrderOfInputDoesNotChangeCanonical()
    {
        Assert.Equal(Ok("""{"tabStop":4,"sourceFormat":"free"}""").CanonicalJson, Ok("""{"sourceFormat":"free","tabStop":4}""").CanonicalJson);
    }

    [Fact]
    public void SetLikeArraysAreSortedUpperCasedAndDistinct()
    {
        var c = Ok("""{"execBlocks":["sql","CICS","Sql"],"extensions":[".cob",".CBL",".cob"],"reservedWords":{"add":["b-x","A-x"],"remove":["zz","aa"]}}""").CanonicalJson;
        Assert.Equal("""{"execBlocks":["CICS","SQL"],"extensions":[".CBL",".cob"],"reservedWords":{"add":["A-X","B-X"],"remove":["AA","ZZ"]}}""", c);
    }

    [Fact]
    public void OrderedArraysKeepTheirOrder()
    {
        var c = Ok("""{"copybookExtensions":[".z",".a",""],"copybookPaths":["z","a"],"overrides":[{"paths":["b/**","a/**"],"tabStop":2},{"paths":["c/**"],"tabStop":3}]}""").CanonicalJson;
        Assert.Equal("""{"copybookExtensions":[".z",".a",""],"copybookPaths":["z","a"],"overrides":[{"paths":["a/**","b/**"],"tabStop":2},{"paths":["c/**"],"tabStop":3}]}""", c);
    }

    // strictness

    [Theory]
    [InlineData("[]", "section")]
    [InlineData("\"x\"", "section")]
    [InlineData("{", "section")]
    public void NotAnObjectOrNotJson(string json, string key) => Assert.Contains(key, Problems(json)[0]);

    [Fact]
    public void UnknownKeyAtEveryLevel()
    {
        Assert.Contains("bogus", Problems("""{"bogus":1}""")[0]);
        Assert.Contains("fixed.bogus", Problems("""{"fixed":{"bogus":1}}""")[0]);
        Assert.Contains("reservedWords.bogus", Problems("""{"reservedWords":{"bogus":[]}}""")[0]);
        Assert.Contains("overrides[0].bogus", Problems("""{"overrides":[{"paths":["a/**"],"bogus":1}]}""")[0]);
    }

    [Fact]
    public void DuplicateKeyIsAProblem() => Assert.Contains("tabStop", Problems("""{"tabStop":1,"tabStop":2}""")[0]);

    [Theory]
    [InlineData("""{"tabStop":"8"}""", "tabStop")]
    [InlineData("""{"tabStop":8.5}""", "tabStop")]
    [InlineData("""{"sourceFormat":1}""", "sourceFormat")]
    [InlineData("""{"dialect":null}""", "dialect")]
    [InlineData("""{"copyReplacing":"yes"}""", "copyReplacing")]
    [InlineData("""{"debugLines":true}""", "debugLines")]
    [InlineData("""{"fixed":[]}""", "fixed")]
    [InlineData("""{"fixed":{"textEnd":"72"}}""", "fixed.textEnd")]
    [InlineData("""{"extensions":"cbl"}""", "extensions")]
    [InlineData("""{"extensions":[1]}""", "extensions")]
    [InlineData("""{"reservedWords":[]}""", "reservedWords")]
    [InlineData("""{"reservedWords":{"add":"x"}}""", "reservedWords.add")]
    [InlineData("""{"execBlocks":{}}""", "execBlocks")]
    [InlineData("""{"overrides":{}}""", "overrides")]
    [InlineData("""{"overrides":[1]}""", "overrides[0]")]
    [InlineData("""{"overrides":[{"paths":"a"}]}""", "overrides[0].paths")]
    public void WrongType(string json, string key) => Assert.Contains(key, Problems(json)[0]);

    [Theory]
    [InlineData("""{"tabStop":0}""", "tabStop")]
    [InlineData("""{"tabStop":17}""", "tabStop")]
    [InlineData("""{"fixed":{"sequenceArea":13}}""", "fixed.sequenceArea")]
    [InlineData("""{"fixed":{"sequenceArea":-1}}""", "fixed.sequenceArea")]
    [InlineData("""{"fixed":{"indicatorColumn":0}}""", "fixed.indicatorColumn")]
    [InlineData("""{"fixed":{"indicatorColumn":81}}""", "fixed.indicatorColumn")]
    [InlineData("""{"fixed":{"textEnd":256}}""", "fixed.textEnd")]
    [InlineData("""{"fixed":{"areaAEnd":0}}""", "fixed.areaAEnd")]
    [InlineData("""{"tabStop":99999999999999999999}""", "tabStop")]
    [InlineData("""{"overrides":[{"paths":["a/**"],"tabStop":0}]}""", "overrides[0].tabStop")]
    public void OutOfRange(string json, string key) => Assert.Contains(key, Problems(json)[0]);

    [Theory]
    [InlineData("""{"dialect":"cobol85"}""", "dialect")]
    [InlineData("""{"dialect":"IBM-ENTERPRISE"}""", "dialect")]
    [InlineData("""{"sourceFormat":"mixed"}""", "sourceFormat")]
    [InlineData("""{"debugLines":"skip"}""", "debugLines")]
    [InlineData("""{"overrides":[{"paths":["a/**"],"dialect":"nope"}]}""", "overrides[0].dialect")]
    [InlineData("""{"overrides":[{"paths":["a/**"],"sourceFormat":"x"}]}""", "overrides[0].sourceFormat")]
    public void UnknownNames(string json, string key) => Assert.Contains(key, Problems(json)[0]);

    [Theory]
    [InlineData("""{"overrides":[{"paths":[""]}]}""")]
    [InlineData("""{"overrides":[{"paths":["/"]}]}""")]
    public void BadGlob(string json) => Assert.Contains("overrides[0].paths[0]", Problems(json)[0]);

    [Theory]
    [InlineData("""{"fixed":{"sequenceArea":7}}""")]                       // sequenceArea == indicatorColumn
    [InlineData("""{"fixed":{"indicatorColumn":12}}""")]                   // indicator > areaAEnd
    [InlineData("""{"fixed":{"textEnd":11}}""")]                           // areaAEnd == textEnd
    [InlineData("""{"fixed":{"sequenceArea":8,"indicatorColumn":8,"areaAEnd":8,"textEnd":9}}""")]
    public void ViolatedColumnOrder(string json) => Assert.Contains("fixed", Problems(json)[0]);

    [Fact]
    public void ColumnOrderIsCheckedOnEffectiveValuesOfAnOverride()
    {
        var p = Problems("""{"overrides":[{"paths":["a/**"],"fixed":{"textEnd":10}}]}""");
        Assert.Contains("overrides[0].fixed", p[0]);
    }

    [Fact]
    public void ValidColumnsAreAccepted() =>
        Ok("""{"fixed":{"sequenceArea":0,"indicatorColumn":1,"areaAEnd":1,"textEnd":2}}""");

    [Fact]
    public void ArrayCapsAreEnforced()
    {
        var many = string.Join(",", Enumerable.Range(0, 101).Select(i => $"\"A{i}\""));
        Assert.Contains("execBlocks", Problems($$"""{"execBlocks":[{{many}}]}""")[0]);
        var ok = string.Join(",", Enumerable.Range(0, 100).Select(i => $"\"A{i}\""));
        Ok($$"""{"execBlocks":[{{ok}}]}""");
        var paths = string.Join(",", Enumerable.Range(0, 21).Select(i => $"\"d{i}/**\""));
        Assert.Contains("overrides[0].paths", Problems($$"""{"overrides":[{"paths":[{{paths}}]}]}""")[0]);
        Assert.Contains("overrides[0].paths", Problems("""{"overrides":[{"paths":[]}]}""")[0]);
        var entries = string.Join(",", Enumerable.Range(0, 51).Select(i => $$"""{"paths":["d{{i}}/**"]}"""));
        Assert.Contains("overrides", Problems($$"""{"overrides":[{{entries}}]}""")[0]);
    }

    [Fact]
    public void StringCapIs256Characters()
    {
        Assert.Contains("copybookPaths", Problems($$"""{"copybookPaths":["{{new string('a', 257)}}"]}""")[0]);
        Ok($$"""{"copybookPaths":["{{new string('a', 256)}}"]}""");
    }

    [Fact]
    public void WholeSectionCapIs16KiB()
    {
        var pad = new string('a', 16 * 1024);
        var p = Problems($$"""{"copybookPaths":["x"],"overrides":[{"paths":["{{pad[..200]}}"]}],"extensions":[".c"]}   {{pad}}""");
        Assert.Contains("section", p[0]);
    }

    [Fact]
    public void DepthIsLimited()
    {
        var deep = new StringBuilder().Insert(0, "[", 40).Append(']', 40).ToString();
        Assert.Contains("section", Problems("{\"extensions\":" + deep + "}")[0]);
    }

    [Theory]
    [InlineData("""{"copybookPaths":["/etc/passwd"]}""")]
    [InlineData("""{"copybookPaths":["../x"]}""")]
    [InlineData("""{"copybookPaths":["a/../x"]}""")]
    [InlineData("""{"copybookPaths":["C:\\x"]}""")]
    [InlineData("""{"copybookPaths":[""]}""")]
    [InlineData("""{"extensions":["cbl"]}""")]
    [InlineData("""{"extensions":["."]}""")]
    [InlineData("""{"extensions":[".a/b"]}""")]
    [InlineData("""{"copybookExtensions":["cpy"]}""")]
    [InlineData("""{"execBlocks":["SQL;DROP"]}""")]
    [InlineData("""{"reservedWords":{"add":["a b"]}}""")]
    public void BadValuesOfStringLists(string json) => Assert.NotEmpty(Problems(json));

    [Fact]
    public void ProblemMessagesNeverEchoAnAbsolutePath()
    {
        foreach (var m in Problems("""{"copybookPaths":["/Users/someone/secret"]}""")) Assert.DoesNotContain("/Users/someone", m);
    }

    [Fact]
    public void AllProblemsAreReportedNotOnlyTheFirst()
    {
        var p = Problems("""{"tabStop":0,"dialect":"x","bogus":1}""");
        Assert.Equal(3, p.Count);
    }

    // resolution

    [Fact]
    public void NoOverridesResolvesToTheProfileDefaults()
    {
        Assert.Equal(DialectProfiles.Default, Ok("{}").Resolve("a/b.cbl"));
    }

    [Fact]
    public void GlobalValuesOverrideProfileFieldByField()
    {
        var p = Ok("""{"dialect":"gnucobol","tabStop":4,"fixed":{"textEnd":80},"execBlocks":["sql"],"reservedWords":{"remove":["TIMEOUT"]}}""").Resolve("x.cbl");
        Assert.Equal("gnucobol", p.Name);
        Assert.Equal(4, p.TabStop);
        Assert.Equal(new FixedColumns(6, 7, 11, 80), p.Fixed);
        Assert.Equal(["SQL"], p.ExecBlocks);
        Assert.Equal(["TIMEOUT"], p.ReservedWords.Remove);
        Assert.Equal("free", p.TieFormat);
    }

    [Fact]
    public void FirstMatchingOverrideWinsThenGlobal()
    {
        var s = Ok("""{"sourceFormat":"free","tabStop":4,"overrides":[{"paths":["legacy/**"],"sourceFormat":"fixed"},{"paths":["legacy/**","old/**"],"sourceFormat":"free","tabStop":2}]}""");
        Assert.Equal("fixed", s.Resolve("legacy/a.cbl").SourceFormat);
        Assert.Equal(4, s.Resolve("legacy/a.cbl").TabStop);              // entry 1 wins as a whole; tabStop comes from global
        Assert.Equal(2, s.Resolve("old/a.cbl").TabStop);                 // only entry 2 matches
        Assert.Equal("free", s.Resolve("new/a.cbl").SourceFormat);       // none matches: global
        Assert.Equal(4, s.Resolve("new/a.cbl").TabStop);
    }

    [Fact]
    public void OverrideCanSwitchDialectAndKeepsGlobalFieldsOverIt()
    {
        var s = Ok("""{"tabStop":3,"overrides":[{"paths":["mf/**"],"dialect":"microfocus"}]}""");
        var p = s.Resolve("mf/x.cbl");
        Assert.Equal("microfocus", p.Name);
        Assert.Equal(3, p.TabStop);
        Assert.True(p.IgnoreSetDirectives);
        Assert.Equal("ibm-enterprise", s.Resolve("x.cbl").Name);
    }

    [Fact]
    public void OverrideFixedMergesFieldByFieldOverGlobalFixed()
    {
        var s = Ok("""{"fixed":{"textEnd":80},"overrides":[{"paths":["a/**"],"fixed":{"sequenceArea":0}}]}""");
        Assert.Equal(new FixedColumns(0, 7, 11, 80), s.Resolve("a/x.cbl").Fixed);
    }

    [Fact]
    public void OverrideBooleanAndDebugLines()
    {
        var s = Ok("""{"overrides":[{"paths":["a/**"],"copyReplacing":false,"debugLines":"code"}]}""");
        Assert.False(s.Resolve("a/x.cbl").CopyReplacing);
        Assert.Equal("code", s.Resolve("a/x.cbl").DebugLines);
        Assert.True(s.Resolve("b/x.cbl").CopyReplacing);
    }

    [Fact]
    public void KnownGlobQuirkDoubleStarSlashDoesNotMatchTheRoot()
    {
        var s = Ok("""{"overrides":[{"paths":["**/legacy/**"],"sourceFormat":"fixed"}]}""");
        Assert.Equal("auto", s.Resolve("legacy/a.cbl").SourceFormat);          // documented quirk: write "legacy/**"
        Assert.Equal("fixed", s.Resolve("src/legacy/a.cbl").SourceFormat);
    }

    // .gitignore semantics: a pattern matches a path when it matches the file or any ancestor directory

    [Theory]
    [InlineData("legacy/")]
    [InlineData("legacy")]
    [InlineData("legacy/**")]
    public void AFolderPatternMatchesTheFilesInsideTheFolder(string pattern)
    {
        var s = Ok($$"""{"overrides":[{"paths":["{{pattern}}"],"sourceFormat":"fixed"}]}""");
        Assert.Equal("fixed", s.Resolve("legacy/a.cbl").SourceFormat);
        Assert.Equal("fixed", s.Resolve("legacy/deep/er/a.cbl").SourceFormat);
        Assert.Equal("auto", s.Resolve("modern/a.cbl").SourceFormat);
        Assert.Equal("auto", s.Resolve("legacy2/a.cbl").SourceFormat);
    }

    [Theory]
    [InlineData("legacy/")]       // the trailing slash has no root anchor: any depth
    [InlineData("legacy")]
    public void AFolderNamePatternAlsoMatchesAFolderBelowTheRoot(string pattern)
    {
        var s = Ok($$"""{"overrides":[{"paths":["{{pattern}}"],"sourceFormat":"fixed"}]}""");
        Assert.Equal("fixed", s.Resolve("a/legacy/x.cbl").SourceFormat);
        Assert.Equal("fixed", s.Resolve("a/b/legacy/c/x.cbl").SourceFormat);
    }

    [Fact]
    public void DoubleStarFolderPatternMatchesBelowTheRootButKeepsTheDocumentedRootQuirk()
    {
        var s = Ok("""{"overrides":[{"paths":["**/legacy/**"],"sourceFormat":"fixed"}]}""");
        Assert.Equal("fixed", s.Resolve("a/legacy/x.cbl").SourceFormat);
        Assert.Equal("auto", s.Resolve("legacy/x.cbl").SourceFormat);   // quirk of GlobMatcher: "**/" needs one segment before; write "legacy/**" for the root
    }

    [Fact]
    public void AnAnchoredFolderPatternDoesNotMatchANestedFolderOfTheSameName()
    {
        var s = Ok("""{"overrides":[{"paths":["legacy/**"],"sourceFormat":"fixed"}]}""");
        Assert.Equal("auto", s.Resolve("a/legacy/x.cbl").SourceFormat);
    }

    [Fact]
    public void FirstMatchWinsAlsoThroughAncestorMatches()
    {
        var s = Ok("""{"overrides":[{"paths":["legacy/"],"tabStop":2},{"paths":["legacy/a/**"],"tabStop":3}]}""");
        Assert.Equal(2, s.Resolve("legacy/a/x.cbl").TabStop);
    }

    [Fact]
    public void ATimeoutIsNoMatchAndIsRememberedOnceByOverrideIndex()
    {
        var s = Ok("""{"overrides":[{"paths":["a/**"],"tabStop":2},{"paths":["b/**"],"tabStop":3}]}""");
        s.MatchForTest = (_, _, _) => throw new System.Text.RegularExpressions.RegexMatchTimeoutException();
        Assert.Equal(8, s.Resolve("a/x.cbl").TabStop);       // no silent flip to an override
        Assert.Equal(8, s.Resolve("a/y.cbl").TabStop);
        Assert.Equal([0, 1], s.TimedOutOverrides);
    }

    [Fact]
    public void WithoutATimeoutNothingIsRemembered()
    {
        var s = Ok("""{"overrides":[{"paths":["a/**"],"tabStop":2}]}""");
        s.Resolve("a/x.cbl");
        Assert.Empty(s.TimedOutOverrides);
    }

    [Fact]
    public void PatternWithoutSlashMatchesTheFileNameAtAnyDepth()
    {
        var s = Ok("""{"overrides":[{"paths":["*.pco"],"sourceFormat":"free"}]}""");
        Assert.Equal("free", s.Resolve("a/b/x.pco").SourceFormat);
        Assert.Equal("auto", s.Resolve("a/b/x.cbl").SourceFormat);
    }

    // extensions

    [Fact]
    public void ExtensionsDefaultToTheBuiltInOnesAndFollowTheSettings()
    {
        Assert.Equal([".cbl", ".cob", ".cobol", ".cpy", ".copy", ".pco"], Ok("{}").Extensions);
        var s = Ok("""{"extensions":[".XYZ"]}""");
        Assert.Equal([".XYZ"], s.Extensions);
        Assert.True(s.IsCobolPath("a/b.xyz"));
        Assert.False(s.IsCobolPath("a/b.cbl"));
    }

    [Fact]
    public void ExtensionsOfTheGlobalDialectAreUsedWhenNotGiven() =>
        Assert.Equal(DialectProfiles.Get("microfocus").Extensions, Ok("""{"dialect":"microfocus"}""").Extensions);
}
