using System.Diagnostics;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>
/// The context-free backstops of <see cref="RoslynGuard.Check(string)"/>: they ignore string, char and comment rules, so a
/// desync of the precise scan cannot let a deep file through. Also the cheap line caps (directives, raw string lines).
/// </summary>
public sealed class BackstopTests
{
    private static string Repeat(string unit, int count) => new StringBuilder(unit.Length * count).Insert(0, unit, count).ToString();

    // ---------- the defect of round 2 ----------

    [Theory]
    [InlineData("$$\"{{", '(', ')', "}}\"")]
    [InlineData("$$@\"{{", '(', ')', "}}\"")]
    [InlineData("$$\"{{", '[', ']', "}}\"")]
    [InlineData("$$$\"{{{", '(', ')', "}}}\"")]
    public void DollarTwoStringWithMillionBracketsIsRejectedAtOnce(string open, char left, char right, string close)
    {
        var text = "class C { string x = " + open + new string(left, 1_000_000) + "1" + new string(right, 1_000_000) + close + "; }";
        Assert.True(text.Length is > 2_000_000 and < 2 * 1024 * 1024);
        var watch = Stopwatch.StartNew();
        Assert.NotEqual(RoslynGuard.Verdict.Ok, RoslynGuard.Check(text));
        Assert.True(watch.ElapsedMilliseconds < 1000, $"check took {watch.ElapsedMilliseconds} ms");
    }

    // ---------- naive depth ----------

    [Theory]
    [InlineData("(", ")")]
    [InlineData("[", "]")]
    [InlineData("{", "}")]
    public void NaiveDepthInsideAStringIsCountedAndCappedAt4000(string open, string close)
    {
        // The precise scan skips the string; only the backstop sees these brackets. "(1" repeated keeps every run short.
        string Text(int n) => "string s = \"" + Repeat(open + "1", n) + Repeat(close, n) + "\";";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(Text(RoslynGuard.MaxNaiveDepth)));
        Assert.Equal(RoslynGuard.Verdict.BracketBackstop, RoslynGuard.Check(Text(RoslynGuard.MaxNaiveDepth + 1)));
    }

    [Fact]
    public void NaiveDepthMixesBracketKindsAndCommentsCount()
    {
        var mixed = Repeat("([{", 1334); // 4002 open brackets in a comment
        Assert.Equal(RoslynGuard.Verdict.BracketBackstop, RoslynGuard.Check("// " + mixed + "\nclass A {}"));
        Assert.Equal(RoslynGuard.Verdict.BracketBackstop, RoslynGuard.Check("/* " + mixed + " */ class A {}"));
        Assert.NotEqual(RoslynGuard.Verdict.Ok, RoslynGuard.Check("class A { char c = '(" + mixed + "'; }")); // the precise scan sees real brackets here
    }

    [Fact]
    public void NaiveDepthIsClampedAtZero()
    {
        // 10000 closers first must not buy credit for 4001 openers afterwards.
        var text = "// " + new string(')', 10_000) + Repeat("(1", RoslynGuard.MaxNaiveDepth + 1) + "\nclass A {}";
        Assert.Equal(RoslynGuard.Verdict.BracketBackstop, RoslynGuard.Check(text));
    }

    // ---------- naive generic-looking depth (no brackets at all) ----------

    [Fact]
    public void NameAngleOpenersInsideAStringAreCountedAndCappedAt4000()
    {
        string Text(int n) => "string s = \"" + Repeat("a<", n) + "1" + new string('>', n) + "\";";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(Text(RoslynGuard.MaxNaiveDepth)));
        Assert.Equal(RoslynGuard.Verdict.BracketBackstop, RoslynGuard.Check(Text(RoslynGuard.MaxNaiveDepth + 1)));
    }

    [Fact]
    public void NameAngleOpenersResetAtSeparatorsAndComparisonsAreNotGenericDepth()
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("int x = " + Repeat("a<b, c<d, ", 50_000) + "0;"));
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(Repeat("if (a<b) x = a<b; ", 50_000)));
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("// " + Repeat("a<b ", 3000)));
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("// " + Repeat("a<b => c ", 3000)));
    }

    // ---------- run of one bracket character ----------

    [Theory]
    [InlineData('(')]
    [InlineData('[')]
    [InlineData('{')]
    [InlineData('<')]
    public void RunOfOneBracketCharacterIsCappedAt4000(char c)
    {
        // `x` before the run and a closer-free text: only the run signal can see this (a `<` run adds no depth).
        string Text(int n) => "// x" + new string(c, n) + "\n";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(Text(RoslynGuard.MaxBracketRun)));
        var verdict = RoslynGuard.Check(Text(RoslynGuard.MaxBracketRun + 1));
        // An opening run also reaches the depth cap on the same character; either signal is a rejection.
        Assert.True(verdict == RoslynGuard.Verdict.BracketRun || (c != '<' && verdict == RoslynGuard.Verdict.BracketBackstop), verdict.ToString());
        if (c == '<') Assert.Equal(RoslynGuard.Verdict.BracketRun, verdict);
    }

    [Fact]
    public void ClosingRunsAndOtherRepeatedCharactersAreNotCapped()
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("// " + new string(')', 100_000) + new string('=', 100_000) + new string('-', 100_000) + "\nclass A {}"));
    }

    // ---------- realistic files stay clean ----------

    [Fact]
    public void GeneratedFileOf20000MethodsIsClean()
    {
        var sb = new StringBuilder("namespace G { public partial class Big {\n");
        for (var i = 0; i < 20_000; i++)
            sb.Append("    public int M").Append(i).Append("(int a) { var s = System.Math.Abs(a) + M").Append((i + 1) % 20_000).Append("(a); return s + ").Append(i).Append("; }\n");
        sb.Append("} }\n");
        Assert.True(sb.Length > 1_500_000);
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(sb.ToString()));
    }

    [Fact]
    public void OrdinaryInterpolatedStringsAreClean()
    {
        var text = "class C { object M(int a, int b, int c, int d, int e) { return " + Repeat("$\"{a}{{lit}}{b:N2} {(c ? d : e)}\" + ", 5000) + "\"\"; } }";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(text));
    }

    [Fact]
    public void RegexStringsWithUnbalancedParenthesesAreClean()
    {
        // Each line leaves one bracket open for a context-free counter. 3000 of them stay under the cap of 4000.
        var sb = new StringBuilder("class C { void M() {\n");
        for (var i = 0; i < 3000; i++) sb.Append("  Use(new System.Text.RegularExpressions.Regex(@\"^(abc|d").Append(i).Append("\"));\n");
        sb.Append("  var chars = new[] { '(', '[', '{' };\n} }\n");
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(sb.ToString()));
    }

    [Fact]
    public void BigDataTablesAreClean()
    {
        var rows = "class T { static readonly int[][] Rows = {\n" + Repeat("  new[] { 1, 2, 3, 4, 5 },\n", 100_000) + "}; }\n";
        Assert.True(rows.Length > 2_000_000 / 2);
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(rows));
        var flat = "class T { static readonly byte[] Data = { " + Repeat("17,", 600_000) + "0 }; }";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(flat));
    }

    [Fact]
    public void SeparatorBannersAreClean()
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("// " + new string('<', 80) + " (((((((( [[[[[[ {{{{{{\nclass A {}"));
    }

    // ---------- directive cap ----------

    [Fact]
    public void FiveThousandConditionalDirectivesAreAllowedAndOneMoreIsNot()
    {
        var ok = Repeat("#if X\n", 2500) + "class A {}\n" + Repeat("#endif\n", 2500);
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(ok));
        Assert.Equal(RoslynGuard.Verdict.TooManyDirectives, RoslynGuard.Check(ok + "#else\n"));
    }

    [Theory]
    [InlineData("#if A\n", "#endif\n")]
    [InlineData("#if A\r", "#endif\r")]
    [InlineData("#if A\r\n", "#endif\r\n")]
    [InlineData("#if A\u2028", "#endif\u2028")]
    [InlineData("   # if A\n", "\t#endif\n")]
    [InlineData("/**/#if A\n", "#endif\n")]
    [InlineData("#if A\n#elif B\n", "#endif\n")]
    public void DirectivesAreCountedWhateverTheLineBreakOrIndent(string open, string close)
    {
        var text = Repeat(open, 5000) + "class A {}\n" + Repeat(close, 5000);
        Assert.Equal(RoslynGuard.Verdict.TooManyDirectives, RoslynGuard.Check(text));
    }

    [Fact]
    public void OtherDirectivesAreNotCountedBecauseTheyAreCheap()
    {
        var text = Repeat("#region R\n#pragma warning disable CS1591\n#nullable enable\n#line 1\n#endregion\n", 20_000) + "class A {}\n";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(text));
    }

    [Fact]
    public void WordsThatOnlyStartLikeDirectivesAreNotCounted()
    {
        var text = "class A { string s = \"# iffy #elsewhere #endiffy\"; }\n" + Repeat("// #ifdef is C\n", 3) + "int[] a = { 1 }; // #1\n";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(text));
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(Repeat("#ifx\n#elsey\n", 6000)));
    }

    // ---------- raw string line cap ----------

    private static string RawLiteral(string open, int lines, string close = "\"\"\"") =>
        "class A { string s = " + open + "\n" + Repeat("a\n", lines - 2) + close + "; }";

    [Fact]
    public void RawStringOf5000LinesIsAllowedAndOneMoreIsNot()
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(RawLiteral("\"\"\"", RoslynGuard.MaxRawStringLines)));
        Assert.Equal(RoslynGuard.Verdict.RawStringTooLong, RoslynGuard.Check(RawLiteral("\"\"\"", RoslynGuard.MaxRawStringLines + 1)));
    }

    [Theory]
    [InlineData("$\"\"\"")]
    [InlineData("$$\"\"\"")]
    [InlineData("\"\"\"\"")]
    [InlineData("$\"\"\"\"")]
    public void RawStringLinesAreCountedForEveryRawFlavour(string open)
    {
        var close = open.TrimStart('$');
        Assert.Equal(RoslynGuard.Verdict.RawStringTooLong, RoslynGuard.Check(RawLiteral(open, RoslynGuard.MaxRawStringLines + 1, close)));
    }

    [Fact]
    public void RawStringLinesAreCountedAcrossHolesAndCrLf()
    {
        var holes = "class A { string s = $\"\"\"\n" + Repeat("{x}\r\n", 5001) + "\"\"\"; }";
        Assert.Equal(RoslynGuard.Verdict.RawStringTooLong, RoslynGuard.Check(holes));
        var crlf = "class A { string s = \"\"\"\r\n" + Repeat("a\r\n", 5000) + "\"\"\"; }";
        Assert.Equal(RoslynGuard.Verdict.RawStringTooLong, RoslynGuard.Check(crlf));
    }

    [Fact]
    public void LongVerbatimAndRegularStringsAreNotRawStrings()
    {
        var verbatim = "class A { string s = @\"\n" + Repeat("a\n", 20_000) + "\"; }";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(verbatim));
    }

    [Fact]
    public void ManyShortRawStringsAreAllowed()
    {
        var text = "class A {\n" + Repeat("  string s = \"\"\"\n    a\n    \"\"\";\n", 20_000) + "}\n";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check(text));
    }

    // ---------- analyzer level: structural caps after the parse ----------

    private static GraphFragment Analyze(string source, out TempRepo repo)
    {
        repo = new TempRepo().Write("Lib/F.cs", source).Project("Lib/Lib.csproj", "Lib", ["Lib/F.cs"]);
        return new CSharpAnalyzer().Analyze(repo.Order());
    }

    [Fact]
    public void BaseListOf1000TypesIsAnalysedAndOneMoreIsSkipped()
    {
        string Text(int n) => "class C : " + string.Join(",", Enumerable.Range(0, n).Select(i => "I" + i)) + " { }";
        var ok = Analyze(Text(RoslynGuard.MaxBaseTypes), out var repo1);
        using var _1 = repo1;
        Assert.DoesNotContain(ok.Diagnostics, d => d.Code == "csharp.source-too-complex");
        Assert.Contains(ok.Nodes, n => n.Name == "C");

        var bad = Analyze(Text(RoslynGuard.MaxBaseTypes + 1), out var repo2);
        using var _2 = repo2;
        var d = Assert.Single(bad.Diagnostics, d => d.Code == "csharp.source-too-complex");
        Assert.Contains("Lib/F.cs", d.Message);
        Assert.DoesNotContain(bad.Nodes, n => n.Name == "C");
    }

    [Fact]
    public void FiveThousandCallsInOneStatementAreAnalysedAndOneMoreIsSkipped()
    {
        string Text(int n) => "class C { int f() => 1; void M() { var x = " + Repeat("f()+", n - 1) + "f(); } }";
        var ok = Analyze(Text(RoslynGuard.MaxInvocationsPerStatement), out var repo1);
        using var _1 = repo1;
        Assert.DoesNotContain(ok.Diagnostics, d => d.Code == "csharp.source-too-complex");
        Assert.Contains(ok.Edges, e => e.Kind == EdgeKinds.Calls);

        var bad = Analyze(Text(RoslynGuard.MaxInvocationsPerStatement + 1), out var repo2);
        using var _2 = repo2;
        Assert.Single(bad.Diagnostics, d => d.Code == "csharp.source-too-complex" && d.Message.Contains("Lib/F.cs"));
    }

    [Fact]
    public void ManyStatementsWithOneCallEachAreNotCounted()
    {
        var ok = Analyze("class C { int f() => 1; void M() { " + Repeat("f(); ", 30_000) + "} }", out var repo);
        using var _ = repo;
        Assert.DoesNotContain(ok.Diagnostics, d => d.Code == "csharp.source-too-complex");
    }
}
