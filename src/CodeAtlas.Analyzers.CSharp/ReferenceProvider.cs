using System.Collections.Concurrent;
using CodeAtlas.Core;
using Microsoft.CodeAnalysis;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// The metadata references of one project: the reference assemblies of its legacy framework when the work order has them
/// (otherwise the running runtime), plus the assemblies the user supplied.
/// </summary>
internal static class ReferenceProvider
{
    private static readonly ConcurrentDictionary<string, MetadataReference> Cache = new(StringComparer.Ordinal);
    private const string TargetFrameworkFacet = "dotnet.targetFramework";

    public static IReadOnlyList<MetadataReference> For(WorkOrder order, ProjectInfo project)
    {
        var set = order.References;
        if (set is null) return CSharpAnalyzer.CoreReferences.Value;
        var refs = new List<MetadataReference>();
        if (FrameworkPaths(set, project) is { } framework) refs.AddRange(framework.Select(Load));
        else refs.AddRange(CSharpAnalyzer.CoreReferences.Value);
        refs.AddRange(set.Extra.Select(Load));
        return refs;
    }

    private static IReadOnlyList<string>? FrameworkPaths(ReferenceSet set, ProjectInfo project) =>
        project.Legacy && project.Facets.TryGetValue(TargetFrameworkFacet, out var tfm) && set.Framework.TryGetValue(tfm, out var paths) ? paths : null;

    private static MetadataReference Load(string path) => Cache.GetOrAdd(path, p => MetadataReference.CreateFromFile(p));

    /// <summary>
    /// Assembly names a project declares with a Reference item and that no reference of its compilation provides.
    /// Framework assemblies are left out: with no reference assemblies for the framework they all look missing, and that is a property of the machine.
    /// </summary>
    public static IReadOnlyList<string> MissingAssemblies(ProjectInfo project, IReadOnlyList<MetadataReference> references)
    {
        if (project.AssemblyReferences is not { Count: > 0 } declared) return [];
        var available = new HashSet<string>(references.OfType<PortableExecutableReference>()
            .Select(r => Path.GetFileNameWithoutExtension(r.FilePath ?? "")), StringComparer.OrdinalIgnoreCase);
        return declared.Where(n => !IsFrameworkAssembly(n) && !available.Contains(n)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
    }

    private static readonly string[] FrameworkNames = ["System", "mscorlib", "WindowsBase", "netstandard", "Accessibility"];
    private static readonly string[] FrameworkPrefixes = ["System.", "Microsoft.", "Presentation", "UIAutomation"];

    private static bool IsFrameworkAssembly(string name) =>
        FrameworkNames.Contains(name, StringComparer.OrdinalIgnoreCase)
        || FrameworkPrefixes.Any(p => name.StartsWith(p, StringComparison.OrdinalIgnoreCase));
}
