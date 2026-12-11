using CodeAtlas.Core;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>ADR-002: parameter types in callable IDs are fully qualified.</summary>
public sealed class QualifiedIdTests
{
    private const string Types = """
        using System.Collections.Generic;
        #nullable enable
        namespace A { public class Foo { } }
        namespace B { public class Foo { } }
        namespace N { public class Outer { public class Inner { } } }
        """;

    private static GraphFragment Analyze(string code)
    {
        using var repo = new TempRepo().Write("L/C.cs", Types + "\n" + code).Project("L/L.csproj", "L", ["L/C.cs"]);
        return repo.Analyze().CSharp;
    }

    [Fact]
    public void SameSimpleNameInTwoNamespacesGivesTwoIdsAndNoCollision()
    {
        var cs = Analyze("public class C { public void Take(A.Foo f) { } public void Take(B.Foo f) { } }");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/Take(A.Foo)");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/Take(B.Foo)");
        Assert.DoesNotContain(cs.Diagnostics, d => d.Code == "csharp.id-collision");
    }

    [Fact]
    public void PrimitiveOnlyIdsAreUnchanged()
    {
        var cs = Analyze("public class C { public int Add(int a, int b) => a + b; public void S(string s, object o, bool b, double d) { } }");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/Add(int,int)");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/S(string,object,bool,double)");
    }

    [Theory]
    [InlineData("List<int> p", "System.Collections.Generic.List<int>")]
    [InlineData("Dictionary<string, A.Foo> p", "System.Collections.Generic.Dictionary<string, A.Foo>")]
    [InlineData("A.Foo[] p", "A.Foo[]")]
    [InlineData("int[,] p", "int[,]")]
    [InlineData("N.Outer.Inner p", "N.Outer.Inner")]
    [InlineData("(int, A.Foo) p", "(int, A.Foo)")]
    [InlineData("ref A.Foo p", "ref A.Foo")]
    [InlineData("out B.Foo p", "out B.Foo")]
    [InlineData("in A.Foo p", "in A.Foo")]
    [InlineData("string? p", "string")]
    [InlineData("A.Foo? p", "A.Foo")]
    [InlineData("int? p", "int?")]
    [InlineData("System.EventArgs p", "System.EventArgs")]
    public void ParameterTypesAreFullyQualified(string parameter, string expected)
    {
        var assign = parameter.StartsWith("out ", StringComparison.Ordinal) ? " p = default!;" : "";
        var cs = Analyze("public class C { public void M(" + parameter + ") {" + assign + "} }");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/M(" + expected + ")");
    }

    [Fact]
    public void PointerParameterIsQualified()
    {
        var cs = Analyze("public unsafe class C { public void M(int* p) { } public void Q(A.Foo*[] p) { } }");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/M(int*)");
    }

    [Fact]
    public void GenericMethodAndIndexerKeepTheirShape()
    {
        var cs = Analyze("public class C { public void G<T>(A.Foo f, T t) { } public int this[B.Foo f] => 0; }");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/G`1(A.Foo,T)");
        Assert.Contains(cs.Nodes, n => n.Id == "cs:L:C/this[](B.Foo)");
    }

    [Fact]
    public void SyntaxBuilderQualifiesThroughTheSemanticModelWhenTheTypeBinds()
    {
        const string code = Types + """
            public class C
            {
                public void Take(A.Foo f) { }
                public void Take(B.Foo f) { }
                public void L(List<int> l, N.Outer.Inner i, Missing.Type m) { }
            }
            """;
        var tree = CSharpSyntaxTree.ParseText(code);
        var compilation = CSharpCompilation.Create("L", [tree], CSharpAnalyzer.CoreReferences.Value);
        var model = compilation.GetSemanticModel(tree);
        foreach (var method in tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var symbol = model.GetDeclaredSymbol(method)!;
            var withModel = SymbolIds.Method("L", method, model);
            if (method.Identifier.Text == "L")
            {
                // Missing.Type does not bind: the written text stays for that parameter only.
                Assert.Equal("cs:L:C/L(System.Collections.Generic.List<int>,N.Outer.Inner,Type)", withModel);
            }
            else Assert.Equal(SymbolIds.Member("L", symbol), withModel);
        }
    }
}
