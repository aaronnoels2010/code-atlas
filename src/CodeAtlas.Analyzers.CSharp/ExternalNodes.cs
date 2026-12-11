using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// The one place that creates <c>ext::</c> nodes, for both analyzers, so the same external name always gives the same node
/// (Extractor <c>csharp-roslyn</c>, the C# analyzer version, no facets) and two analyzers never conflict.
/// </summary>
internal static class ExternalNodes
{
    public const string Unnamed = "<unnamed>";

    public static Node Create(string displayName, string version) =>
        new(SymbolIds.External(displayName), NodeKinds.External, NameOf(displayName), null, CSharpAnalyzer.AnalyzerId, version, new Dictionary<string, string>());

    /// <summary>Last dotted segment of the name (outside generic arguments and the parameter list). A blank segment gives the whole name; a blank name gives <see cref="Unnamed"/>. Never empty.</summary>
    public static string NameOf(string displayName)
    {
        var cut = displayName.IndexOf('(');
        var head = cut < 0 ? displayName : displayName[..cut];
        var last = -1;
        var depth = 0;
        for (var i = 0; i < head.Length; i++)
        {
            switch (head[i])
            {
                case '<': depth++; break;
                case '>': if (depth > 0) depth--; break;
                case '.' when depth == 0: last = i; break;
            }
        }
        var segment = head[(last + 1)..];
        if (!string.IsNullOrWhiteSpace(segment)) return segment;
        return string.IsNullOrWhiteSpace(displayName) ? Unnamed : displayName;
    }
}
