using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Fix round 2 (FX2-CSharp): CONTRACT "Fix round 2 decisions" item 4 a to g. A scan of untrusted code never aborts or leaves a dangling edge.</summary>
public sealed class FixRound3Tests
{
    private const string Attrs = """
        using System;
        public class RouteAttribute : Attribute { public RouteAttribute(string t) { } }
        public class HttpGetAttribute : Attribute { public HttpGetAttribute(string t = "") { } }
        public class ApiControllerAttribute : Attribute { }
        public class NonActionAttribute : Attribute { }
        public class NonControllerAttribute : Attribute { }

        """;

    private static (Graph Graph, GraphFragment CSharp, GraphFragment WebForms) Run(string code)
    {
        using var repo = new TempRepo().Write("P/a.cs", code).Project("P/P.csproj", "P", ["P/a.cs"]);
        return repo.Analyze();
    }

    private static void AssertClean((Graph Graph, GraphFragment CSharp, GraphFragment WebForms) r) => Assert.Empty(SchemaChecks.Clean(r));

    // ---- a: extension blocks ----

    [Fact]
    public void ExtensionBlockMembersBelongToTheStaticClass()
    {
        var r = Run("class E { extension(string s) { public int Len => s.Length; public static int St() => 1; } }");
        AssertClean(r);
        Assert.DoesNotContain(r.CSharp.Nodes, n => n.Kind == NodeKinds.Type && n.Name.Length == 0);
        Assert.Contains(r.CSharp.Nodes, n => n.Id == "cs:P:E/Len");
        Assert.Contains(r.CSharp.Nodes, n => n.Id == "cs:P:E/St()");
    }

    [Fact]
    public void GenericExtensionBlockAndCallsToItsMembersResolve()
    {
        var r = Run("""
            static class Ext { extension<T>(T t) { public string Show() => t?.ToString() ?? ""; public bool Has => t is not null; } }
            class U { string M() => "x".Show(); bool B() => 1.Has; }
            """);
        AssertClean(r);
        Assert.Contains(r.CSharp.Edges, e => e.Kind == EdgeKinds.Calls && e.From == "cs:P:U/M()" && e.To == "cs:P:Ext/Show()");
    }

    // ---- b: project file name without stem ----

    [Theory]
    [InlineData(".csproj")]
    [InlineData(" .csproj")]
    public void BlankProjectStemUsesTheFileName(string file)
    {
        using var repo = new TempRepo().Write("P/a.cs", "class A { }").Project("P/" + file, "", ["P/a.cs"]);
        var r = repo.Analyze();
        AssertClean(r);
        Assert.Equal(file, r.CSharp.Nodes.Single(n => n.Kind == NodeKinds.Project).Name);
    }

    // ---- c and d: external names ----

    [Theory]
    [InlineData("A.")]
    [InlineData("...")]
    [InlineData(" ")]
    public void BlankLastSegmentOfInheritsKeepsAName(string inherits)
    {
        using var repo = new TempRepo().Write("P/a.cs", "class A { }").Write("P/c.aspx", "<%@ Page Language=\"C#\" Inherits=\"" + inherits + "\" %>")
            .Project("P/P.csproj", "P", ["P/a.cs"]);
        AssertClean(repo.Analyze());
    }

    [Theory]
    [InlineData("Foo.Bar")]
    [InlineData("System.Web.UI.Page")]
    [InlineData("Page")]
    public void SharedExternalNodesAreIdenticalInBothAnalyzers(string name)
    {
        using var repo = new TempRepo()
            .Write("P/b.cs", "class Y : " + name + " {}")
            .Write("P/c.aspx", "<%@ Page Inherits=\"" + name + "\" %>")
            .Project("P/P.csproj", "P", ["P/b.cs"]);
        var r = repo.Analyze();
        AssertClean(r);
        var cs = r.CSharp.Nodes.Single(n => n.Id == "ext::" + name);
        var wf = r.WebForms.Nodes.Single(n => n.Id == "ext::" + name);
        Assert.Equal((cs.Id, cs.Kind, cs.Name, cs.Span, cs.Extractor, cs.ExtractorVersion), (wf.Id, wf.Kind, wf.Name, wf.Span, wf.Extractor, wf.ExtractorVersion));
        Assert.Empty(cs.Facets);
        Assert.Empty(wf.Facets);
        Assert.Equal("csharp-roslyn", wf.Extractor);
        Assert.Equal(new CSharpAnalyzer().Version, wf.ExtractorVersion);
    }

    // ---- e: calls to nodeless targets ----

    [Fact]
    public void DelegateInvokeAndRecordMembersGoToExternalNodes()
    {
        var r = Run("delegate void D(int x); record R(int A); class C { D d; void M(){ d(1); d.Invoke(2); } void N<T>(T t) where T : System.IEquatable<T> { t.Equals(t); } void O(R a, R b) { a.Equals(b); } }");
        AssertClean(r);
        var calls = r.CSharp.Edges.Where(e => e.Kind == EdgeKinds.Calls && e.From == "cs:P:C/M()").ToList();
        Assert.Equal(2, calls.Count);
        Assert.Single(calls.Select(e => e.To).Distinct());
        Assert.All(calls, e => Assert.StartsWith("ext::", e.To));
    }

    [Fact]
    public void SweepOverSynthesizedAndSpecialMembersLeavesNoDanglingEdge()
    {
        var r = Run("""
            using System;
            delegate int D(int x);
            record R(int A, string B);
            record struct RS(int A);
            enum En { A, B }
            [Flags] enum Fl { A = 1, B = 2 }
            interface IOp<T> where T : IOp<T> { static abstract T operator +(T a, T b); static abstract T Make(); }
            struct Num : IOp<Num> { public static Num operator +(Num a, Num b) => a; public static Num Make() => default; }
            static class Gen { public static T Sum<T>(T a, T b) where T : IOp<T> => a + b; public static T New<T>() where T : IOp<T> => T.Make(); }
            static class Ext { extension(string s) { public int Len => s.Length; public static int St() => 1; public int Twice() => s.Length * 2; } }
            class C
            {
                event Action Ev { add { Console.WriteLine(); } remove { Console.WriteLine(); } }
                int P { get => Helper(); set { Helper(); } init { Helper(); } }
                int Helper() => 1;
                D d = x => x;
                void M(R a, R b, RS s, En e, Fl f)
                {
                    d(1); d.Invoke(2); d.BeginInvoke(1, null, null);
                    a.Equals(b); a.GetHashCode(); a.ToString(); a.Equals((object)b);
                    var copy = a with { A = 2 };
                    var (x, y) = a;
                    s.Equals(s); s.ToString();
                    e.ToString(); f.HasFlag(Fl.A); Enum.GetName(e); e.CompareTo(e);
                    var t = (1, "a"); t.ToString(); t.Item1.ToString(); t.Equals(t);
                    var anon = new { X = 1 }; anon.ToString(); anon.Equals(anon); anon.GetHashCode();
                    int Local(int i) => i + 1; Local(1); Func<int, int> g = Local; g(2);
                    "s".Len.ToString(); "s".Twice(); Ext.St();
                    Ev += () => { }; Ev -= () => { };
                    var n = nameof(C); var ty = typeof(C).ToString();
                    var sum = Gen.Sum(new Num(), new Num()); Gen.New<Num>();
                    var op = new Num() + new Num();
                    int[] arr = new int[2]; arr.GetLength(0); arr.Clone();
                    string.Join(",", arr); ((IComparable)1).CompareTo(2);
                }
                void Q<T>(T t) where T : IEquatable<T> { t.Equals(t); }
            }
            """);
        AssertClean(r);
    }

    // ---- f: lone surrogate in a route ----

    [Fact]
    public void LoneSurrogateRouteGivesDiagnosticAndNoEndpoint()
    {
        var f = Run(Attrs + "[Route(\"api\")] public class XController { [HttpGet(\"\\ud800\")] public void A() { } }");
        AssertClean(f);
        Assert.DoesNotContain(f.CSharp.Nodes, n => n.Kind == NodeKinds.Endpoint);
        Assert.Contains(f.CSharp.Diagnostics, d => d.Code == "csharp.route-invalid");
    }

    // ---- g: controller eligibility ----

    [Theory]
    [InlineData("internal class AController { [HttpGet(\"/x\")] public void A() { } }")]
    [InlineData("public class Outer { public class AController { [HttpGet(\"/x\")] public void A() { } } }")]
    [InlineData("public class AController<T> { [HttpGet(\"/x\")] public void A() { } }")]
    [InlineData("[NonController] public class AController { [HttpGet(\"/x\")] public void A() { } }")]
    [InlineData("[ApiController, NonController] public class A { [HttpGet(\"/x\")] public void A1() { } }")]
    public void IneligibleControllersGiveNoEndpoint(string code)
    {
        var f = Run(Attrs + code);
        AssertClean(f);
        Assert.DoesNotContain(f.CSharp.Nodes, n => n.Kind == NodeKinds.Endpoint);
    }

    [Fact]
    public void PublicTopLevelControllerStillGivesEndpoint()
    {
        var f = Run(Attrs + "public class AController { [HttpGet(\"/x\")] public void A() { } [NonAction][HttpGet(\"/n\")] public void B() { } }");
        Assert.Single(f.CSharp.Nodes, n => n.Kind == NodeKinds.Endpoint);
    }

    // ---- fixtures ----

    [Fact]
    public void FixturesAreCleanWithNoEmptyName()
    {
        AssertClean(FixtureWorkOrder.Analyze(FixtureWorkOrder.Create()));
        var copy = Path.Combine(Path.GetTempPath(), "codeatlas-fx-" + Guid.NewGuid().ToString("N"));
        try
        {
            CopyDirectory(FixtureWorkOrder.WebJsRoot, copy);
            AssertClean(FixtureWorkOrder.Analyze(FixtureWorkOrder.CreateWebJs(copy)));
        }
        finally { try { Directory.Delete(copy, true); } catch (IOException) { } }
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var f in Directory.EnumerateFiles(from)) File.Copy(f, Path.Combine(to, Path.GetFileName(f)));
        foreach (var d in Directory.EnumerateDirectories(from)) CopyDirectory(d, Path.Combine(to, Path.GetFileName(d)));
    }
}
