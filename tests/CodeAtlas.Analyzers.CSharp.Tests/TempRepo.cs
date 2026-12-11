using System.Security.Cryptography;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>A throw-away repository on disk. Files are written by relative path; the work order is built by hand.</summary>
internal sealed class TempRepo : IDisposable
{
    private readonly List<ScannedFile> _files = [];
    private readonly List<ProjectInfo> _projects = [];

    public TempRepo()
    {
        Container = Path.Combine(Path.GetTempPath(), "codeatlas-" + Guid.NewGuid().ToString("N"));
        Root = Path.Combine(Container, "repo");
        Directory.CreateDirectory(Root);
    }

    /// <summary>Parent of the repo root, for files outside the root.</summary>
    public string Container { get; }
    public string Root { get; }

    public TempRepo Write(string relativePath, string content, bool scanned = true)
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        if (scanned) AddScanned(relativePath, File.ReadAllBytes(full));
        return this;
    }

    public TempRepo Scanned(string relativePath)
    {
        AddScanned(relativePath, []);
        return this;
    }

    private void AddScanned(string relativePath, byte[] bytes)
    {
        var language = Path.GetExtension(relativePath).ToLowerInvariant() switch
        {
            ".cs" => "csharp",
            ".aspx" or ".ascx" or ".master" or ".asax" => "webforms-markup",
            _ => "unknown",
        };
        _files.Add(new ScannedFile(relativePath, language, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), bytes.Length));
    }

    public TempRepo Project(string path, string name, string[] sources, string[]? references = null, string kind = ProjectKinds.ClassLibrary)
    {
        _projects.Add(new ProjectInfo(path, name, kind, false, sources, references ?? [], [], new Dictionary<string, string>()));
        return this;
    }

    public WorkOrder Order() => new(Root, _files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList(), _projects);

    public (Graph Graph, GraphFragment CSharp, GraphFragment WebForms) Analyze() => FixtureWorkOrder.Analyze(Order());

    public void Dispose()
    {
        try { Directory.Delete(Container, true); }
        catch (IOException) { /* best effort */ }
    }
}
