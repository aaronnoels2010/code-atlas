using System.Security.Cryptography;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Builds the WorkOrder by hand from fixtures/csharp-mixed, as the Scanner would for these four projects.</summary>
internal static class FixtureWorkOrder
{
    public static string FixtureRoot { get; } = FindFixture();

    private static string FindFixture()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "csharp-mixed");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("fixtures/csharp-mixed not found above " + AppContext.BaseDirectory);
    }

    private static readonly Dictionary<string, string> Languages = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp", [".aspx"] = "webforms-markup", [".ascx"] = "webforms-markup",
        [".master"] = "webforms-markup", [".asax"] = "webforms-markup",
    };

    private static readonly string[] Included = ["Lib", "ConsoleApp", "WebFormsApp", "CoreWeb"];

    public static WorkOrder Create(string? root = null)
    {
        root ??= FixtureRoot;
        var files = new List<ScannedFile>();
        foreach (var project in Included)
        {
            foreach (var full in Directory.EnumerateFiles(Path.Combine(root, project), "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, full).Replace('\\', '/');
                if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
                if (!Languages.TryGetValue(Path.GetExtension(full), out var lang)) continue;
                var bytes = File.ReadAllBytes(full);
                files.Add(new ScannedFile(rel, lang, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length));
            }
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));

        var empty = new Dictionary<string, string>();
        var projects = new List<ProjectInfo>
        {
            new("ConsoleApp/ConsoleApp.csproj", "ConsoleApp", ProjectKinds.Console, false,
                ["ConsoleApp/Program.cs"], ["Lib/Lib.csproj"], [], empty),
            new("CoreWeb/CoreWeb.csproj", "CoreWeb", ProjectKinds.AspNetCore, false,
                ["CoreWeb/Controllers/CalcController.cs", "CoreWeb/Program.cs"], ["Lib/Lib.csproj"], [], empty),
            new("Lib/Lib.csproj", "Lib", ProjectKinds.ClassLibrary, false,
                ["Lib/Calculator.cs"], [], [], empty),
            new("WebFormsApp/WebFormsApp.csproj", "WebFormsApp", ProjectKinds.AspNetWebForms, true,
                ["WebFormsApp/Default.aspx.cs", "WebFormsApp/Properties/AssemblyInfo.cs"], ["Lib/Lib.csproj"], [], empty),
        };
        return new WorkOrder(root, files, projects);
    }

    private static string FindWebJs()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "fixtures", "web-js");
            if (Directory.Exists(candidate)) return candidate;
        }
        throw new DirectoryNotFoundException("fixtures/web-js not found above " + AppContext.BaseDirectory);
    }

    public static string WebJsRoot { get; } = FindWebJs();

    /// <summary>Work order for fixtures/web-js (or a copy of it), built by hand: one ASP.NET Core project, facets as the Scanner writes them.</summary>
    public static WorkOrder CreateWebJs(string? root = null)
    {
        root ??= WebJsRoot;
        var files = new List<ScannedFile>();
        foreach (var full in Directory.EnumerateFiles(Path.Combine(root, "Api"), "*.cs", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(root, full).Replace('\\', '/');
            if (rel.Contains("/bin/") || rel.Contains("/obj/")) continue;
            var bytes = File.ReadAllBytes(full);
            files.Add(new ScannedFile(rel, "csharp", Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length));
        }
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        var facets = new Dictionary<string, string> { ["dotnet.targetFramework"] = "net10.0", ["dotnet.sdk"] = "Microsoft.NET.Sdk.Web" };
        var project = new ProjectInfo("Api/Api.csproj", "Api", ProjectKinds.AspNetCore, false, files.Select(f => f.Path).ToList(), [], [], facets);
        return new WorkOrder(root, files, [project]);
    }

    public static (Graph Graph, GraphFragment CSharp, GraphFragment WebForms) Analyze(WorkOrder order)
    {
        var cs = new CSharpAnalyzer().Analyze(order);
        var wf = new WebFormsAnalyzer().Analyze(order);
        var builder = new GraphBuilder();
        builder.Add(cs);
        builder.Add(wf);
        return (builder.Build(), cs, wf);
    }
}
