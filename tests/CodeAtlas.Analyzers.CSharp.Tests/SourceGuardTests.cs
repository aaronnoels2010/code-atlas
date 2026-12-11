using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class SourceGuardTests
{
    private const string Good = "namespace G { public class Good { public void M() { System.Math.Abs(1); } } }";

    private static string Nest(int depth, char open, char close) => new string(open, depth) + new string(close, depth);

    // ---------- file size cap ----------

    private static string Padded(long bytes) => Good + "\n//" + new string('x', (int)(bytes - Good.Length - 3));

    [Fact]
    public void CSharpFileOverTwoMiBIsSkippedWithRelativeDiagnostic()
    {
        using var repo = new TempRepo()
            .Write("Lib/Big.cs", Padded(RoslynGuard.MaxSourceBytes + 1))
            .Write("Lib/Small.cs", "namespace S { public class Small { } }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Big.cs", "Lib/Small.cs"]);
        var fragment = new CSharpAnalyzer().Analyze(repo.Order());
        var diag = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.source-too-large");
        Assert.Contains("Lib/Big.cs", diag.Message);
        Assert.DoesNotContain(repo.Root, diag.Message);
        Assert.DoesNotContain(fragment.Nodes, n => n.Id == SymbolIds.File("Lib/Big.cs"));
        Assert.DoesNotContain(fragment.Nodes, n => n.Name == "Good");
        Assert.Contains(fragment.Nodes, n => n.Name == "Small");
    }

    [Fact]
    public void CSharpFileOfExactlyTwoMiBIsAnalyzed()
    {
        using var repo = new TempRepo()
            .Write("Lib/Edge.cs", Padded(RoslynGuard.MaxSourceBytes))
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Edge.cs"]);
        var fragment = new CSharpAnalyzer().Analyze(repo.Order());
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.source-too-large");
        Assert.Contains(fragment.Nodes, n => n.Name == "Good");
    }

    [Fact]
    public void WebFormsCompileSkipsOversizeCodeBehindWithDiagnostic()
    {
        using var repo = WebFormsRepo(Padded(RoslynGuard.MaxSourceBytes + 1));
        var fragment = new WebFormsAnalyzer().Analyze(repo.Order());
        var diag = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.source-too-large");
        Assert.Equal("webforms-markup", diag.Extractor);
        Assert.DoesNotContain(repo.Root, diag.Message);
        Assert.DoesNotContain(fragment.Edges, e => e.Kind == EdgeKinds.CodeBehind && e.Confidence == Confidence.Exact);
    }

    private static TempRepo WebFormsRepo(string code) => new TempRepo()
        .Write("P/Page.aspx", "<%@ Page CodeBehind=\"Page.aspx.cs\" Inherits=\"G.Good\" %>\n<asp:Button runat=\"server\" OnClick=\"M\" />")
        .Write("P/Page.aspx.cs", code)
        .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);

    // ---------- bracket depth pre-check ----------

    [Fact]
    public void DepthOfExactlyTheCapIsAllowedAndOneMoreIsNot()
    {
        Assert.False(RoslynGuard.IsTooDeep(Nest(RoslynGuard.MaxNesting, '(', ')')));
        Assert.True(RoslynGuard.IsTooDeep(Nest(RoslynGuard.MaxNesting + 1, '(', ')')));
        Assert.True(RoslynGuard.IsTooDeep(Nest(RoslynGuard.MaxNesting + 1, '[', ']')));
        Assert.True(RoslynGuard.IsTooDeep(Nest(RoslynGuard.MaxNesting + 1, '{', '}')));
    }

    [Fact]
    public void BracketsInCommentsStringsAndCharsDoNotCount()
    {
        // 1500 per literal: above the precise cap (1000), and the context-free backstop (4000) sums the 3000 of the verbatim line.
        var many = new string('(', 1500);
        Assert.False(RoslynGuard.IsTooDeep("// " + many + "\nclass A {}"));
        Assert.False(RoslynGuard.IsTooDeep("/* " + many + " */ class A {}"));
        Assert.False(RoslynGuard.IsTooDeep("class A { string s = \"" + many + "\"; }"));
        Assert.False(RoslynGuard.IsTooDeep("class A { string s = @\"" + many + "\"\"" + many + "\"; }"));
        Assert.False(RoslynGuard.IsTooDeep("class A { string s = \"\"\"" + many + "\"\"\"; }"));
        Assert.False(RoslynGuard.IsTooDeep("class A { char c = '('; char d = '\\''; }"));
    }

    [Fact]
    public void BalancedSiblingsAndOrdinaryComparisonsAreNotDeep()
    {
        var siblings = string.Concat(Enumerable.Repeat("f(g(1));\n", 20000));
        Assert.False(RoslynGuard.IsTooDeep(siblings));
        var comparisons = string.Concat(Enumerable.Repeat("if (i<n) x = a<b || c=>d;\n", 20000));
        Assert.False(RoslynGuard.IsTooDeep(comparisons));
        Assert.False(RoslynGuard.IsTooDeep(string.Concat(Enumerable.Repeat("a<b && ", 900)) + "x;"));
    }

    [Fact]
    public void GenericLookingNestingAboveTheCapIsDeep()
    {
        Assert.True(RoslynGuard.IsTooDeep(string.Concat(Enumerable.Repeat("A<", 1001)) + "int" + new string('>', 1001)));
        Assert.False(RoslynGuard.IsTooDeep(string.Concat(Enumerable.Repeat("A<", 1000)) + "int" + new string('>', 1000)));
    }

    [Fact]
    public void TooDeepFileIsSkippedAndOthersStay()
    {
        using var repo = new TempRepo()
            .Write("Lib/Deep.cs", "class D { int M() { return " + Nest(RoslynGuard.MaxNesting + 1, '(', ')') + "; } }")
            .Write("Lib/Small.cs", "namespace S { public class Small { } }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Deep.cs", "Lib/Small.cs"]);
        var fragment = new CSharpAnalyzer().Analyze(repo.Order());
        var diag = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.source-too-deep");
        Assert.Contains("Lib/Deep.cs", diag.Message);
        Assert.DoesNotContain(repo.Root, diag.Message);
        Assert.DoesNotContain(fragment.Nodes, n => n.Name == "D");
        Assert.Contains(fragment.Nodes, n => n.Name == "Small");
    }

    // ---------- InsufficientExecutionStackException becomes a diagnostic ----------

    [Fact]
    public void ExecutionStackExceptionWhileParsingGivesFileDiagnostic()
    {
        using var repo = new TempRepo()
            .Write("Lib/Bad.cs", "namespace B { public class Bad { } }")
            .Write("Lib/Small.cs", "namespace S { public class Small { } }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Bad.cs", "Lib/Small.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), (stage, path) =>
        {
            if (stage == "parse" && path == "Lib/Bad.cs") throw new InsufficientExecutionStackException();
        });
        var fragment = analyzer.Analyze(repo.Order());
        var diag = Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.stack-depth");
        Assert.Contains("Lib/Bad.cs", diag.Message);
        Assert.DoesNotContain(fragment.Nodes, n => n.Name == "Bad");
        Assert.Contains(fragment.Nodes, n => n.Name == "Small");
    }

    [Fact]
    public void ExecutionStackExceptionWhileBindingKeepsOtherFiles()
    {
        using var repo = new TempRepo()
            .Write("Lib/Bad.cs", "namespace B { public class Bad { void M() { System.Math.Abs(1); } } }")
            .Write("Lib/Small.cs", "namespace S { public class Small { void M() { System.Math.Abs(2); } } }")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/Bad.cs", "Lib/Small.cs"]);
        var analyzer = new CSharpAnalyzer(Environment.Version.ToString(), (stage, path) =>
        {
            if (stage == "bind" && path == "Lib/Bad.cs") throw new InsufficientExecutionStackException();
        });
        var fragment = analyzer.Analyze(repo.Order());
        Assert.Single(fragment.Diagnostics, d => d.Code == "csharp.stack-depth" && d.Message.Contains("Lib/Bad.cs"));
        Assert.Contains(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.From.Contains("Small"));
        Assert.DoesNotContain(fragment.Edges, e => e.Kind == EdgeKinds.Calls && e.From.Contains("Bad"));
    }

    [Fact]
    public void ExecutionStackExceptionInWebFormsCompileGivesDiagnostic()
    {
        using var repo = WebFormsRepo("namespace G { public partial class Good { protected void M(object s, System.EventArgs e) { } } }");
        var analyzer = new WebFormsAnalyzer(TimeSpan.FromSeconds(2), (stage, path) =>
        {
            if (stage == "parse") throw new InsufficientExecutionStackException();
        });
        var fragment = analyzer.Analyze(repo.Order());
        Assert.Contains(fragment.Diagnostics, d => d.Code == "csharp.stack-depth" && d.Message.Contains("P/Page.aspx.cs"));
    }

    [Fact]
    public void WorkerExceptionsReachTheCaller()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => RoslynGuard.RunOnLargeStack<int>(() => throw new InvalidOperationException("boom"), CancellationToken.None));
        Assert.Equal("boom", ex.Message);
    }

    [Fact]
    public void WorkRunsOnAThreadWithALargeStack()
    {
        // 100000 frames of a few dozen bytes each would overflow the default 8 MiB main stack only for much larger frames.
        // This recursion uses about 100 MiB, which fits only on the 256 MiB analyzer thread.
        static int Recurse(int n) { Span<byte> pad = stackalloc byte[1000]; pad[0] = (byte)n; return n == 0 ? pad[0] : Recurse(n - 1) + pad[0] % 2; }
        var result = RoslynGuard.RunOnLargeStack(() => Recurse(100_000), CancellationToken.None);
        Assert.True(result >= 0);
    }
}
