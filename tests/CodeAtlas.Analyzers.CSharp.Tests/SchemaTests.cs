using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

public sealed class SchemaTests
{
    [Fact]
    public void CsharpMixedFragmentsMeetTheSchemaRules()
    {
        var (graph, cs, wf) = FixtureWorkOrder.Analyze(FixtureWorkOrder.Create());
        Assert.Empty(SchemaChecks.DuplicateIdsInsideFragments(cs, wf));
        Assert.Empty(SchemaChecks.Issues(cs, wf));
        Assert.NotEmpty(graph.Nodes);
    }

    [Fact]
    public void WebJsFragmentsMeetTheSchemaRules()
    {
        var (_, cs, wf) = FixtureWorkOrder.Analyze(FixtureWorkOrder.CreateWebJs());
        Assert.Empty(SchemaChecks.DuplicateIdsInsideFragments(cs, wf));
        Assert.Empty(SchemaChecks.Issues(cs, wf));
    }

    [Fact]
    public void WebFormsAnalyzerVersionCarriesTheRuntime()
    {
        Assert.Equal("0.2.0+rt" + Environment.Version, new WebFormsAnalyzer().Version);
    }

    [Fact]
    public void NewFacetKeysAreWritten()
    {
        var (graph, _, wf) = FixtureWorkOrder.Analyze(FixtureWorkOrder.Create());
        Assert.Equal("csharp", graph.Nodes.Single(n => n.Id == "file::Lib/Calculator.cs").Facets["core.language"]);
        Assert.Equal("webforms-markup", wf.Nodes.Single(n => n.Id == "file::WebFormsApp/Default.aspx").Facets["core.language"]);
        var type = graph.Nodes.Single(n => n.Id == "cs:Lib:Lib/Calculator");
        Assert.Equal("class", type.Facets["dotnet.typeKind"]);
        Assert.Equal("public", type.Facets["dotnet.accessibility"]);
        Assert.Equal("ordinary", graph.Nodes.Single(n => n.Id == "cs:Lib:Lib/Calculator/Add(int,int)").Facets["dotnet.methodKind"]);
        Assert.Contains(graph.Edges, e => e.Facets.ContainsKey("dotnet.dispatch"));
    }

    [Fact]
    public void ProjectFacetsFromTheScannerAreCopiedThroughUnchanged()
    {
        var (graph, _, _) = FixtureWorkOrder.Analyze(FixtureWorkOrder.CreateWebJs());
        var project = graph.Nodes.Single(n => n.Id == "proj::Api/Api.csproj");
        Assert.Equal("net10.0", project.Facets["dotnet.targetFramework"]);
        Assert.Equal("Microsoft.NET.Sdk.Web", project.Facets["dotnet.sdk"]);
        Assert.Equal(ProjectKinds.AspNetCore, project.Facets["dotnet.projectKind"]);
        Assert.Equal("false", project.Facets["dotnet.legacy"]);
    }
}
