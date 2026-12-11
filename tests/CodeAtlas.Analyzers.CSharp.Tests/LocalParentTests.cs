using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Fix round 1 (F1): a local function whose parent symbol has no node hangs below the nearest emitted ancestor.</summary>
public sealed class LocalParentTests
{
    private static GraphFragment Analyze(string code)
    {
        using var repo = new TempRepo().Write("L/C.cs", code).Project("L/L.csproj", "L", ["L/C.cs"]);
        return repo.Analyze().CSharp;
    }

    [Fact]
    public void LocalFunctionInEventAccessorHangsBelowTheType()
    {
        var f = Analyze("public class E { public event System.Action Ev { add { void A1() {} } remove { } } }");
        Assert.Empty(SchemaChecks.Issues(f));
        Assert.Contains(f.Edges, e => e.Kind == EdgeKinds.Declares && e.From == "cs:L:E" && e.To.Contains("A1"));
    }

    [Theory]
    [InlineData("public int P { get { void F() {} return 0; } }")]
    [InlineData("public int P { get; set { void F() {} } }")]
    [InlineData("public int P { get; init { void F() {} } }")]
    [InlineData("public int this[int i] { get { void F() {} return 0; } }")]
    [InlineData("public event System.Action Ev { add { void F() {} } remove { void G() {} } }")]
    [InlineData("public static C operator +(C a, C b) { void F() {} return a; }")]
    [InlineData("public static implicit operator int(C a) { void F() {} return 0; }")]
    [InlineData("public C() { void F() {} }")]
    [InlineData("static C() { void F() {} }")]
    [InlineData("~C() { void F() {} }")]
    [InlineData("public System.Func<int> Fld = () => { void F() {} return 0; };")]
    [InlineData("public static System.Func<int> Fld = () => { int F() => 1; return F(); };")]
    [InlineData("public int Auto { get; } = new System.Func<int>(() => { void F() {} return 1; })();")]
    [InlineData("public void M() { void Outer() { void Inner() {} } }")]
    [InlineData("public int P { get { System.Action a = () => { void F() {} }; return 0; } }")]
    public void EveryAccessorKindLeavesNoDanglingEdge(string member)
    {
        var f = Analyze("public class C { " + member + " }");
        Assert.Empty(SchemaChecks.Issues(f));
        Assert.Contains(f.Nodes, n => n.Facets.TryGetValue("dotnet.methodKind", out var k) && k == "local");
    }
}
