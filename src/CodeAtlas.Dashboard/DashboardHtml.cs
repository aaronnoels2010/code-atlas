using System.Text;
using CodeAtlas.Core;
using CodeAtlas.Insights;
using CodeAtlas.Rules;

namespace CodeAtlas.Dashboard;

/// <summary>Renders one self-contained snapshot dashboard page from the embedded template.</summary>
public static class DashboardHtml
{
    public const string DataToken = "__CODEATLAS_DATA__";

    private static readonly Lazy<string> Template = new(LoadTemplate);

    public static string Render(Graph graph, SnapshotManifest manifest)
    {
        var insight = new InsightBuilder().Build(graph, manifest);
        var audit = new RuleEngine().Analyze(insight);
        return Render(graph, manifest, insight, audit);
    }

    public static string Render(Graph graph, SnapshotManifest manifest, InsightSnapshot insight, AuditResult audit,
        ChangeImpactReport? impact = null, HealthSummary? health = null) =>
        Template.Value.Replace(DataToken, DashboardData.ToJson(graph, manifest, insight, audit, impact, health), StringComparison.Ordinal);

    private static string LoadTemplate()
    {
        using var stream = typeof(DashboardHtml).Assembly.GetManifestResourceStream("CodeAtlas.Dashboard.dashboard.html")
            ?? throw new InvalidOperationException("The embedded dashboard template is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: false);
        return reader.ReadToEnd();
    }
}
