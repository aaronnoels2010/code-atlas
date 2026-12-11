using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Cli;

/// <summary>
/// Finds the assemblies the C# analyzers bind against besides the running runtime: the reference assemblies of the legacy .NET Framework
/// that the projects target, and the folders the user passes with --references. The host does this once, so a worker process only gets paths.
/// </summary>
internal sealed record ResolvedReferences(ReferenceSet? Set, string HashText, IReadOnlyList<string> Notes)
{
    public static ResolvedReferences None { get; } = new(null, "", []);
}

internal static class ReferenceResolver
{
    public const string FrameworkVariable = "CODEATLAS_FRAMEWORK_REFERENCES";
    private const string TargetFrameworkFacet = "dotnet.targetFramework", FrameworkOff = "off";

    public static ResolvedReferences Resolve(IReadOnlyList<ProjectInfo> projects, IReadOnlyList<string> userPaths, Func<string, string?> environment)
    {
        var notes = new List<string>();
        var framework = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        var setting = environment(FrameworkVariable);
        var wanted = projects.Where(p => p.Legacy && p.Facets.TryGetValue(TargetFrameworkFacet, out var tfm) && IsFrameworkVersion(tfm))
            .GroupBy(p => p.Facets[TargetFrameworkFacet], StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal).ToList();
        if (!string.Equals(setting, FrameworkOff, StringComparison.OrdinalIgnoreCase))
            foreach (var group in wanted)
            {
                var directory = FindFrameworkDirectory(group.Key, setting, environment);
                if (directory is null) { notes.Add(CliTexts.FrameworkReferencesMissing(group.Key, group.Count())); continue; }
                var files = AssemblyFiles(directory).Concat(AssemblyFiles(Path.Combine(directory, "Facades"))).ToList();
                framework[group.Key] = files;
                notes.Add(CliTexts.FrameworkReferencesUsed(group.Key, directory, files.Count));
            }

        var frameworkNames = framework.Values.SelectMany(v => v).Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var extra = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in userPaths)
            foreach (var file in File.Exists(path) ? [path] : AssemblyFiles(path))
            {
                var name = Path.GetFileName(file);
                if (frameworkNames.Contains(name) || !seen.Add(name)) continue;
                if (IsManagedAssembly(file)) extra.Add(Path.GetFullPath(file));
            }
        if (userPaths.Count > 0) notes.Add(CliTexts.ExtraReferencesUsed(extra.Count));

        if (framework.Count == 0 && extra.Count == 0) return new ResolvedReferences(null, "", notes);
        var set = new ReferenceSet(framework, extra);
        return new ResolvedReferences(set, ";references=" + HashOf(set), notes);
    }

    /// <summary>The config hash text: names and content hashes of the references, never their paths, so the same files give the same ID on any machine.</summary>
    private static string HashOf(ReferenceSet set)
    {
        var lines = new List<string>();
        foreach (var (tfm, files) in set.Framework) lines.AddRange(files.Select(f => $"fw:{tfm}:{Path.GetFileName(f)}:{ContentHash(f)}"));
        lines.AddRange(set.Extra.Select(f => $"x:{Path.GetFileName(f)}:{ContentHash(f)}"));
        lines.Sort(StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }

    private static string ContentHash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static IEnumerable<string> AssemblyFiles(string directory) =>
        Directory.Exists(directory) ? Directory.EnumerateFiles(directory, "*.dll").Order(StringComparer.Ordinal) : [];

    /// <summary>True for "v4.8", "v4.7.2" and so on. Newer .NET targets (net8.0) are not legacy projects and never use this.</summary>
    private static bool IsFrameworkVersion(string tfm) => tfm.Length > 1 && tfm[0] == 'v' && char.IsDigit(tfm[1]);

    internal static bool IsManagedAssembly(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            return pe.HasMetadata && pe.GetMetadataReader().IsAssembly;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The folder with the reference assemblies of one framework version: the setting, the Windows targeting pack, or the NuGet cache.</summary>
    internal static string? FindFrameworkDirectory(string tfm, string? setting, Func<string, string?> environment)
    {
        var moniker = "net" + tfm.TrimStart('v').Replace(".", "");
        var roots = new List<string>();
        if (!string.IsNullOrWhiteSpace(setting)) roots.Add(setting);
        if (OperatingSystem.IsWindows())
        {
            var programFiles = environment("ProgramFiles(x86)") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(programFiles)) roots.Add(Path.Combine(programFiles, "Reference Assemblies", "Microsoft", "Framework", ".NETFramework"));
        }
        var packages = environment("NUGET_PACKAGES") ?? Path.Combine(environment(OperatingSystem.IsWindows() ? "USERPROFILE" : "HOME") ?? "", ".nuget", "packages");
        var package = Path.Combine(packages, "microsoft.netframework.referenceassemblies." + moniker);
        if (Directory.Exists(package))
            roots.AddRange(Directory.EnumerateDirectories(package)
                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version(0, 0))
                .Select(d => Path.Combine(d, "build", ".NETFramework")));

        return roots.Select(r => Path.Combine(r, tfm)).FirstOrDefault(d => File.Exists(Path.Combine(d, "mscorlib.dll")));
    }
}
