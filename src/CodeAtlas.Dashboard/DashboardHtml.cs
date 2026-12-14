using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Dashboard;

/// <summary>Renders the self-contained dashboard page for one snapshot.</summary>
public static class DashboardHtml
{
    /// <summary>Marker in the embedded template that the snapshot payload replaces.</summary>
    public const string DataToken = "__CODEATLAS_DATA__";

    private static readonly Lazy<string> Template = new(LoadTemplate);

    public static string Render(Graph graph, SnapshotManifest manifest) =>
        Template.Value.Replace(DataToken, DashboardData.ToJson(graph, manifest), StringComparison.Ordinal);

    private static string LoadTemplate()
    {
        using var stream = typeof(DashboardHtml).Assembly.GetManifestResourceStream("CodeAtlas.Dashboard.dashboard.html")
            ?? throw new InvalidOperationException("dashboard template is missing from the assembly");
        using var reader = new StreamReader(stream, new UTF8Encoding(false));
        return reader.ReadToEnd();
    }
}
