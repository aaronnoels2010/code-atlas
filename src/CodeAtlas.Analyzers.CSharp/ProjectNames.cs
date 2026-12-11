using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>Unique project name segments, shared by both analyzers so their IDs agree.</summary>
internal static class ProjectNames
{
    /// <summary>
    /// Maps csproj path to the ID segment. The later of two projects with one name (ordinal path order) gets
    /// <c>Name@repo-relative.dir.with.dots</c>.
    /// </summary>
    /// <summary>The project name; when the csproj stem is blank, the file name (for example <c>.csproj</c>). Never empty.</summary>
    public static string EffectiveName(ProjectInfo p) =>
        string.IsNullOrWhiteSpace(p.Name) ? Path.GetFileName(Paths.Normalize(p.Path)) : p.Name;

    public static Dictionary<string, string> Assign(IEnumerable<ProjectInfo> projects)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in projects.OrderBy(p => p.Path, StringComparer.Ordinal))
        {
            if (result.ContainsKey(p.Path)) continue;
            var name = EffectiveName(p);
            if (!used.Add(name))
            {
                var directory = Paths.DirectoryOf(Paths.Normalize(p.Path)).Replace('/', '.');
                var baseName = name + "@" + (directory.Length == 0 ? "root" : directory);
                name = baseName;
                for (var n = 2; !used.Add(name); n++) name = baseName + "-" + n;
            }
            result[p.Path] = name;
        }
        return result;
    }
}
