using System.Runtime.CompilerServices;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;

namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>Per work order state of the source phases: the file index for copybook lookup and the read and format caches.</summary>
internal sealed class SourceState
{
    private static readonly ConditionalWeakTable<PhaseContext, SourceState> States = new();

    private readonly Dictionary<string, Dictionary<string, List<string>>> _byFolder = new(StringComparer.Ordinal);
    private readonly HashSet<string> _files = new(StringComparer.Ordinal);

    private SourceState(PhaseContext ctx)
    {
        foreach (var path in Ord.SortedDistinct(ctx.Order.Files.Select(f => f.Path)))
        {
            _files.Add(path);
            var (folder, name) = Split(path);
            if (!_byFolder.TryGetValue(folder, out var names)) _byFolder[folder] = names = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            var key = Ord.Upper(name);
            if (!names.TryGetValue(key, out var list)) names[key] = list = [];
            list.Add(path);
        }
    }

    public Dictionary<(string Path, int TabStop), SourceFile?> Reads { get; } = [];
    public Dictionary<string, FormattedSource> Formatted { get; } = new(StringComparer.Ordinal);
    /// <summary>EXEC SQL INCLUDE members already reported missing (a copybook is seen once expanded and once on its own).</summary>
    public HashSet<(string Path, int Line, int Column)> IncludeDiagnosed { get; } = [];
    public HashSet<string> FormatDiagnosed { get; } = new(StringComparer.Ordinal);

    public static SourceState Of(PhaseContext ctx) => States.GetValue(ctx, c => new SourceState(c));

    public bool InWorkOrder(string path) => _files.Contains(path);

    /// <summary>Paths in <paramref name="folder"/> whose file name equals <paramref name="fileName"/> ignoring case, in ordinal order.</summary>
    public IReadOnlyList<string> Find(string folder, string fileName) =>
        _byFolder.TryGetValue(folder, out var names) && names.TryGetValue(Ord.Upper(fileName), out var list) ? list : [];

    /// <summary>
    /// THE copybook lookup (COPY and EXEC SQL INCLUDE): the folder of <paramref name="fromPath"/> first, then copybookPaths in order; extensions in order;
    /// file names compared ignoring case; only files of the work order.
    /// </summary>
    public IReadOnlyList<string> Lookup(string fromPath, DialectProfile profile, string name)
    {
        var folders = new List<string>(profile.CopybookPaths.Count + 1) { Split(fromPath).Folder };
        foreach (var p in profile.CopybookPaths) folders.Add(NormalizeFolder(p));
        foreach (var folder in folders)
            foreach (var ext in profile.CopybookExtensions)
            {
                var hit = Find(folder, name + ext);
                if (hit.Count > 0) return hit;
            }
        return [];
    }

    private static string NormalizeFolder(string p)
    {
        p = p.Trim().TrimEnd('/');
        return p == "." ? "" : p;
    }

    public static (string Folder, string Name) Split(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? ("", path) : (path[..i], path[(i + 1)..]);
    }
}
