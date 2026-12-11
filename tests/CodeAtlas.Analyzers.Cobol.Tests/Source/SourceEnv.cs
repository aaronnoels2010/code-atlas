using System.Text;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Source;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Source;

/// <summary>A temporary repo on disk plus a phase context over it. Test helper for the read, format and preprocess phases.</summary>
internal sealed class SourceEnv : IDisposable
{
    private readonly List<string> _paths = [];

    public SourceEnv()
    {
        Root = Path.Combine(Path.GetTempPath(), "cobol-src-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }
    public IReadOnlyList<string> Paths => _paths;
    public DiagnosticBag Bag { get; private set; } = new();
    public PhaseContext Context { get; private set; } = null!;

    public SourceEnv Add(string path, string text) => AddBytes(path, new UTF8Encoding(false).GetBytes(text));

    public SourceEnv AddBytes(string path, byte[] bytes)
    {
        var full = Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, bytes);
        if (!_paths.Contains(path)) _paths.Add(path);
        return this;
    }

    /// <summary>Builds the context over the files added so far.</summary>
    public SourceEnv Build(string? settingsJson = null, BudgetLimits? limits = null, Func<long>? clock = null)
    {
        Bag = new DiagnosticBag();
        var settings = settingsJson is null ? CobolSettings.Empty : Parse(settingsJson);
        var files = _paths.Select(p => new ScannedFile(p, "cobol", "h", new FileInfo(Path.Combine(Root, p.Replace('/', Path.DirectorySeparatorChar))).Length)).ToList();
        var order = new WorkOrder(Root, files, []);
        Context = new PhaseContext(order, settings, Bag, new BudgetTracker(Bag, limits, clock), CancellationToken.None);
        return this;
    }

    private static CobolSettings Parse(string json)
    {
        Assert.True(CobolSettings.TryParse(json, out var s, out var problems), string.Join("; ", problems));
        return s!;
    }

    public DialectProfile Profile(string path) => Context.Settings.Resolve(path);

    public SourceFile? Read(string path) => SourcePhases.Read(Context, path, Profile(path));

    public FormattedSource Format(string path)
    {
        var file = Read(path);
        Assert.NotNull(file);
        return SourcePhases.Format(Context, file!, Profile(path));
    }

    public ExpandedSource Expand(string path) => SourcePhases.Preprocess(Context, Format(path), Profile(path));

    public IReadOnlyList<Diagnostic> Diagnostics => Bag.ToList();

    public IEnumerable<Diagnostic> Codes(string code) => Bag.ToList().Where(d => d.Code == code);

    public void Dispose()
    {
        try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    public static IReadOnlyList<string> Texts(FormattedSource s) => s.Lines.Select(l => l.Text).ToList();
    public static IReadOnlyList<string> Texts(ExpandedSource s) => s.Lines.Select(l => l.Text).ToList();
}
