using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class FixRound2Tests
{
    // ---------- disk paths ----------

    [Fact]
    public void CSharpAnalyzerReadsThroughDiskPaths()
    {
        using var repo = new TempRepo()
            .Write("Lib/real_name.cs", "namespace L { public class C { public void M() { } } }", scanned: false)
            .Scanned("Lib/virtual.cs")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/virtual.cs"]);
        var order = repo.Order() with { DiskPaths = new Dictionary<string, string> { ["Lib/virtual.cs"] = "Lib/real_name.cs" } };
        var fragment = new CSharpAnalyzer().Analyze(order);
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code == "csharp.missing-source");
        Assert.Contains(fragment.Nodes, n => n.Kind == NodeKinds.File && n.Id == SymbolIds.File("Lib/virtual.cs"));
        Assert.Contains(fragment.Nodes, n => n.Name == "M");
    }

    [Fact]
    public void WebFormsAnalyzerReadsMarkupAndCodeBehindThroughDiskPaths()
    {
        const string markup = "<%@ Page Language=\"C#\" CodeBehind=\"Page.aspx.cs\" Inherits=\"P.Page\" %>\n<asp:Button runat=\"server\" ID=\"B\" OnClick=\"Go\" />";
        const string code = "namespace P { public partial class Page { protected void Go(object s, System.EventArgs e) { } } }";
        using var repo = new TempRepo()
            .Write("P/real.aspx", markup, scanned: false)
            .Write("P/real.cs", code, scanned: false)
            .Scanned("P/Page.aspx").Scanned("P/Page.aspx.cs")
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);
        var order = repo.Order() with
        {
            DiskPaths = new Dictionary<string, string> { ["P/Page.aspx"] = "P/real.aspx", ["P/Page.aspx.cs"] = "P/real.cs" },
        };
        var fragment = new WebFormsAnalyzer().Analyze(order);
        Assert.DoesNotContain(fragment.Diagnostics, d => d.Code is "webforms.missing-code-behind" or "webforms.read-failed");
        Assert.Contains(fragment.Edges, e => e.Kind == EdgeKinds.HandlesEvent && e.Confidence == Confidence.Exact);
    }

    // ---------- project names ----------

    [Fact]
    public void SuffixedProjectNameNeverEqualsAnotherSegment()
    {
        var empty = new Dictionary<string, string>();
        ProjectInfo P(string path, string name) => new(path, name, ProjectKinds.ClassLibrary, false, [], [], [], empty);
        var names = ProjectNames.Assign([P("x/X.csproj", "A"), P("A/A.csproj", "A"), P("B/B.csproj", "A@x")]);
        Assert.Equal(3, names.Values.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("A", names["A/A.csproj"]);
        Assert.Equal("A@x", names["B/B.csproj"]);
        Assert.Equal("A@x-2", names["x/X.csproj"]);
    }

    // ---------- ambiguous handler ----------

    [Fact]
    public void OverloadedHandlerIsUnresolvedWithDiagnostic()
    {
        const string markup = "<%@ Page Language=\"C#\" CodeBehind=\"Page.aspx.cs\" Inherits=\"P.Page\" %>\n<asp:Button runat=\"server\" ID=\"B\" OnClick=\"Go\" />";
        const string code = "namespace P { public partial class Page { protected void Go(object s, System.EventArgs e) { } protected void Go(int i) { } } }";
        using var repo = new TempRepo()
            .Write("P/Page.aspx", markup).Write("P/Page.aspx.cs", code)
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);
        var fragment = new WebFormsAnalyzer().Analyze(repo.Order());
        var edge = Assert.Single(fragment.Edges, e => e.Kind == EdgeKinds.HandlesEvent);
        Assert.Equal(Confidence.Unresolved, edge.Confidence);
        Assert.StartsWith("ext::", edge.To);
        Assert.Contains(fragment.Diagnostics, d => d.Code == "webforms.handler-ambiguous");
    }
}
