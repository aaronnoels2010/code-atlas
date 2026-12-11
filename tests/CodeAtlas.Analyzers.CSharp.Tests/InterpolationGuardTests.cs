using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Interpolation holes are code to Roslyn, so the pre-check must count them as code.</summary>
public sealed class InterpolationGuardTests
{
    private static GraphFragment Analyze(string source, out TempRepo repo)
    {
        repo = new TempRepo().Write("Lib/F.cs", source).Project("Lib/Lib.csproj", "Lib", ["Lib/F.cs"]);
        return new CSharpAnalyzer().Analyze(repo.Order());
    }

    private static string Wrap(string expr) => "class C { string M(int a, int b, int c, int d, int e, int x) { var s = " + expr + "; return s; } static string Leaf() => \"\"; }";

    [Fact]
    public void ExactDefectFileIsRejectedWithDiagnostic()
    {
        var text = "class C { string s = $\"{" + new string('(', 1_000_000) + "1" + new string(')', 1_000_000) + "}\"; }";
        Assert.Equal(2_000_030, text.Length);
        Assert.True(RoslynGuard.IsTooDeep(text));
    }

    [Fact]
    public void NestedInterpolationAtDepth20IsAnalysedAndCallsAppear()
    {
        var expr = "Leaf()";
        for (var i = 0; i < 20; i++) expr = "$\"{ " + expr + " }\"";
        var fragment = Analyze(Wrap(expr), out var repo);
        using var _ = repo;
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.To.EndsWith("Leaf()"));
    }

    [Fact]
    public void OrdinaryInterpolationHasNoDiagnostic()
    {
        var fragment = Analyze(Wrap("$\"{a}{{literal}}{b:N2} {(c ? d : e)}\""), out var repo);
        using var _ = repo;
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains(fragment.Nodes, n => n.Name == "C");
    }

    private static string HoleOf(int length) => "x" + new string(' ', length - 1);

    [Fact]
    public void HoleOf9999CharactersIsAccepted()
    {
        var fragment = Analyze(Wrap("$\"{" + HoleOf(9_999) + "}\""), out var repo);
        using var _ = repo;
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains(fragment.Nodes, n => n.Name == "C");
    }

    [Fact]
    public void HoleOf10001CharactersIsRejectedWithItsOwnMessage()
    {
        var fragment = Analyze(Wrap("$\"{" + HoleOf(10_001) + "}\""), out var repo);
        using var _ = repo;
        var d = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains("interpolation hole", d.Message);
        Assert.Contains("Lib/F.cs", d.Message);
        Assert.DoesNotContain(fragment.Nodes, n => n.Name == "C");
    }

    [Fact]
    public void CollectionInitializerWith1500LessThanEntriesIsAnalysed()
    {
        var entries = string.Join(", ", Enumerable.Repeat("a<b", 1500));
        var fragment = Analyze("class C { int a, b; object M() { return new System.Collections.Generic.List<bool> { " + entries + " }; } }", out var repo);
        using var _ = repo;
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains(fragment.Nodes, n => n.Name == "C");
    }

    [Fact]
    public void ChainedTernaryWith1500ComparisonsIsAnalysed()
    {
        var chain = string.Concat(Enumerable.Repeat("a<b?x:", 1500)) + "1";
        var fragment = Analyze("class C { int a, b, x; int M() { return " + chain + "; } }", out var repo);
        using var _ = repo;
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains(fragment.Nodes, n => n.Name == "C");
    }

    [Fact]
    public void RealGenericNestingStillGetsTheGenericMessage()
    {
        var text = "class C { " + string.Concat(Enumerable.Repeat("A<", 1001)) + "int" + new string('>', 1001) + " v; }";
        var fragment = Analyze(text, out var repo);
        using var _ = repo;
        var d = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains("generic", d.Message);
        Assert.DoesNotContain("nests brackets", d.Message);
    }

    [Theory]
    [InlineData("$\"{x:N2}{x,5:0.0}{{a}}{x}}}\"")]
    [InlineData("$\"{ \"}\" }{ '{' }{ global::System.String.Empty }\"")]
    [InlineData("$@\"{x}\"\"{{y}}\"\" {(a > b ? \"p\" : \"q\")}\"")]
    [InlineData("$\"\"\"{x} \"\" {{ not a hole }}\"\"\"")]
    [InlineData("$$\"\"\"{{x}} {y} {{{x}}}\"\"\"")]
    public void TrickyInterpolationScansAsBalancedWithoutVerdict(string expr)
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Check("class C { object M() { return " + expr + "; } } class D { }"));
        // the scan must come out of every string: a trailing deep run proves the state is back to code
        Assert.Equal(RoslynGuard.Verdict.TooDeep, RoslynGuard.Check("class C { object M() { return " + expr + "; " + new string('(', 1001) + " } }"));
    }

    // ---------- $$"..." (single quote, several dollars): Roslyn opens a hole at `{{` ----------

    [Theory]
    [InlineData("$$\"{{", "}}\"")]
    [InlineData("$$@\"{{", "}}\"")]
    [InlineData("@$$\"{{", "}}\"")]
    [InlineData("$$$\"{{{", "}}}\"")]
    public void MultiDollarSingleQuoteStringHoleIsCountedAsCodeByThePreciseScan(string open, string close)
    {
        string Text(int n) => "class C { string x = " + open + new string('(', n) + "1" + new string(')', n) + close + "; }";
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Precise(Text(RoslynGuard.MaxNesting - 2), GuardLimits.Default));
        Assert.Equal(RoslynGuard.Verdict.TooDeep, RoslynGuard.Precise(Text(RoslynGuard.MaxNesting + 5), GuardLimits.Default));
    }

    [Theory]
    [InlineData("$$\"{{x}} {y} {{{x}}} {{(a ? b : c)}}\"")]
    [InlineData("$$@\"{{x}}\"\" {y}\"")]
    [InlineData("$$$\"{{{x}}} {{y}} {z}\"")]
    public void MultiDollarSingleQuoteStringComesBackToCode(string expr)
    {
        Assert.Equal(RoslynGuard.Verdict.Ok, RoslynGuard.Precise("class C { object M() { return " + expr + "; } } class D { }", GuardLimits.Default));
        Assert.Equal(RoslynGuard.Verdict.TooDeep, RoslynGuard.Precise("class C { object M() { return " + expr + "; " + new string('(', 1001) + " } }", GuardLimits.Default));
    }
}
