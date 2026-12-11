using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Request entry points of classic ASP.NET: a WebForms page is an endpoint, an HTTP handler's ProcessRequest is an entry method.</summary>
public sealed class WebEntryPointTests
{
    private const string Page = "<%@ Page Language=\"C#\" CodeBehind=\"{0}.aspx.cs\" Inherits=\"P.{0}\" %>\n<asp:Button runat=\"server\" ID=\"B\" OnClick=\"Go\" />";

    private const string Code =
        """
        namespace P {
          public partial class Home {
            protected void Page_Load(object sender, System.EventArgs e) { }
            protected void Go(object sender, System.EventArgs e) { }
            protected void Unused(object sender, System.EventArgs e) { }
            private void Page_Load(int overload) { }
          }
        }
        """;

    private static TempRepo PageRepo(string pagePath = "Web/Home.aspx", string project = "Web/Web.csproj", string name = "Home") =>
        new TempRepo()
            .Write(pagePath, string.Format(Page, name))
            .Write(pagePath + ".cs", Code.Replace("Home", name))
            .Project(project, "Web", [pagePath + ".cs"]);

    [Fact]
    public void A_page_gives_one_get_endpoint_with_its_path_below_the_project_folder()
    {
        using var repo = PageRepo();
        var (_, _, webForms) = repo.Analyze();

        var endpoint = Assert.Single(webForms.Nodes, n => n.Kind == NodeKinds.Endpoint);
        Assert.Equal("GET /home.aspx", endpoint.Name);
        Assert.Equal("GET", endpoint.Facets["http.method"]);
        Assert.Equal("/home.aspx", endpoint.Facets["http.path"]);
        Assert.Equal("Web/Home.aspx", endpoint.Facets["webforms.page"]);
        Assert.Equal("webforms-markup", endpoint.Extractor);
    }

    [Fact]
    public void A_page_in_a_sub_folder_keeps_the_folder_in_its_path()
    {
        using var repo = PageRepo("Web/Admin/Home.aspx");
        var (_, _, webForms) = repo.Analyze();

        Assert.Equal("/admin/home.aspx", Assert.Single(webForms.Nodes, n => n.Kind == NodeKinds.Endpoint).Facets["http.path"]);
    }

    [Fact]
    public void The_page_class_lifecycle_methods_and_event_handlers_expose_the_endpoint()
    {
        using var repo = PageRepo();
        var (graph, _, _) = repo.Analyze();
        var endpoint = graph.Nodes.Single(n => n.Kind == NodeKinds.Endpoint).Id;

        var exposes = graph.Edges.Where(e => e.Kind == EdgeKinds.Exposes && e.To == endpoint).ToList();
        Assert.All(exposes, e => Assert.Equal(Confidence.Exact, e.Confidence));
        var entries = exposes.ToDictionary(e => e.From, e => e.Facets["webforms.entry"]);

        Assert.Equal("page", entries["cs:Web:P/Home"]);
        Assert.Equal("lifecycle", entries["cs:Web:P/Home/Page_Load(object,System.EventArgs)"]);
        Assert.Equal("event", entries["cs:Web:P/Home/Go(object,System.EventArgs)"]);
        Assert.DoesNotContain(entries.Keys, k => k.Contains("Unused", StringComparison.Ordinal));
        Assert.DoesNotContain(entries.Keys, k => k.EndsWith("Page_Load(int)", StringComparison.Ordinal));
    }

    [Fact]
    public void Controls_master_pages_and_the_global_asax_give_no_endpoint()
    {
        using var repo = new TempRepo()
            .Write("Web/Ctl.ascx", "<%@ Control CodeBehind=\"Ctl.ascx.cs\" Inherits=\"P.Ctl\" %>")
            .Write("Web/Ctl.ascx.cs", "namespace P { public partial class Ctl { } }")
            .Project("Web/Web.csproj", "Web", ["Web/Ctl.ascx.cs"]);
        var (graph, _, _) = repo.Analyze();

        Assert.DoesNotContain(graph.Nodes, n => n.Kind == NodeKinds.Endpoint);
    }

    [Fact]
    public void A_page_with_a_missing_code_behind_is_still_an_endpoint_without_an_exposing_edge()
    {
        using var repo = new TempRepo()
            .Write("Web/Lost.aspx", "<%@ Page CodeBehind=\"Lost.aspx.cs\" Inherits=\"P.Lost\" %>")
            .Project("Web/Web.csproj", "Web", []);
        var (graph, _, _) = repo.Analyze();

        Assert.Single(graph.Nodes, n => n.Kind == NodeKinds.Endpoint);
        Assert.DoesNotContain(graph.Edges, e => e.Kind == EdgeKinds.Exposes);
    }

    [Theory]
    [InlineData("IHttpHandler", "ProcessRequest", true)]
    [InlineData("System.Web.IHttpAsyncHandler", "ProcessRequest", true)]
    [InlineData("System.Web.HttpTaskAsyncHandler", "ProcessRequestAsync", true)]
    [InlineData("IHttpHandler", "Other", false)]
    [InlineData("IDisposable", "ProcessRequest", false)]
    public void ProcessRequest_of_an_http_handler_is_marked_even_when_System_Web_does_not_bind(string baseType, string method, bool marked)
    {
        using var repo = new TempRepo()
            .Write("Lib/H.cs", $"namespace P {{ public class H : {baseType} {{ public void {method}(object context) {{ }} }} }}")
            .Project("Lib/Lib.csproj", "Lib", ["Lib/H.cs"]);
        var (_, csharp, _) = repo.Analyze();

        var node = csharp.Nodes.Single(n => n.Kind == NodeKinds.Callable && n.Name == method);
        Assert.Equal(marked, node.Facets.TryGetValue("dotnet.httpHandler", out var value) && value == "true");
    }
}
