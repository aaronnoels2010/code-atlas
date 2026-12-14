using System.Text;
using System.Xml;
using System.Xml.Linq;
using CodeAtlas.Core;

namespace CodeAtlas.Scanner;

internal static class ProjectParser
{
    public static ProjectInfo Parse(string root, string csprojPath, IReadOnlyList<ScannedFile> allFiles,
        IReadOnlyDictionary<string, string> diskPaths, List<Diagnostic> diagnostics)
    {
        var name = Path.GetFileNameWithoutExtension(csprojPath);
        var dir = DirOf(csprojPath);
        XDocument doc;
        try
        {
            doc = LoadXml(Path.Combine(root, diskPaths.GetValueOrDefault(csprojPath, csprojPath)));
            if (doc.Root is null || doc.Root.Name.LocalName != "Project") throw new FormatException("Root element is not Project.");
        }
        catch (Exception e) when (e is XmlException or FormatException or IOException or UnauthorizedAccessException)
        {
            diagnostics.Add(new Diagnostic(ScannerTexts.CodeProjectUnreadable, ScannerTexts.ProjectUnreadable,
                new SourceSpan(csprojPath, 1, 1, 1, 1), RepositoryScanner.Extractor));
            return new ProjectInfo(csprojPath, name, ProjectKinds.Unknown, false, [], [], [], new Dictionary<string, string>());
        }

        var project = doc.Root!;
        var sdk = project.Attribute("Sdk")?.Value.Split('/')[0].Trim();
        if (string.IsNullOrEmpty(sdk)) sdk = null;
        var packagesConfigRel = Join(dir, "packages.config");
        var hasPackagesConfig = diskPaths.ContainsKey(packagesConfigRel);
        var legacy = sdk is null && (project.Attribute("ToolsVersion") is not null
            || project.Name.NamespaceName.Contains("msbuild/2003") || hasPackagesConfig);

        var props = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in project.Elements().Where(e => e.Name.LocalName == "PropertyGroup").Elements())
            props[p.Name.LocalName] = p.Value.Trim();
        bool Flag(string key) => props.TryGetValue(key, out var v) && v.Equals("true", StringComparison.OrdinalIgnoreCase);

        var items = project.Elements().Where(e => e.Name.LocalName == "ItemGroup").Elements().ToList();
        string[] Include(string item) => items.Where(i => i.Name.LocalName == item)
            .Select(i => i.Attribute("Include")?.Value.Trim()).Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).ToArray();

        var packages = new HashSet<string>(Include("PackageReference"), StringComparer.Ordinal);
        if (hasPackagesConfig)
        {
            try
            {
                foreach (var id in LoadXml(Path.Combine(root, diskPaths[packagesConfigRel])).Descendants().Where(e => e.Name.LocalName == "package")
                             .Select(e => e.Attribute("id")?.Value).OfType<string>())
                    packages.Add(id);
            }
            catch (Exception e) when (e is XmlException or FormatException or IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(ScannerTexts.CodePackagesConfigUnreadable, ScannerTexts.PackagesConfigUnreadable,
                    new SourceSpan(packagesConfigRel, 1, 1, 1, 1), RepositoryScanner.Extractor));
            }
        }

        var references = Include("Reference").Select(r => r.Split(',')[0].Trim()).ToList();
        var assemblyReferences = references.Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();
        var projectReferences = new List<string>();
        foreach (var inc in Include("ProjectReference"))
        {
            var rel = Resolve(root, dir, inc);
            if (rel is null)
                diagnostics.Add(new Diagnostic(ScannerTexts.CodeProjectReferenceOutsideRoot, ScannerTexts.ProjectReferenceOutsideRoot,
                    new SourceSpan(csprojPath, 1, 1, 1, 1), RepositoryScanner.Extractor));
            else projectReferences.Add(rel);
        }
        projectReferences = projectReferences.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToList();

        var owned = OwnedFiles(dir, allFiles);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        if (!legacy)
            foreach (var f in owned.Where(f => f.Language == "csharp")) sources.Add(f.Path);
        var known = allFiles.Where(f => f.Language == "csharp").Select(f => f.Path).ToHashSet(StringComparer.Ordinal);
        foreach (var inc in Include("Compile"))
        {
            var rel = Resolve(root, dir, inc);
            if (rel is not null && known.Contains(rel)) sources.Add(rel);
        }

        string tfm = props.GetValueOrDefault("TargetFramework")
            ?? props.GetValueOrDefault("TargetFrameworks")
            ?? props.GetValueOrDefault("TargetFrameworkVersion") ?? "";
        var facets = new Dictionary<string, string>(StringComparer.Ordinal);
        if (tfm.Length > 0) facets["dotnet.targetFramework"] = tfm;
        if (sdk is not null) facets["dotnet.sdk"] = sdk;

        var ctx = new KindContext(root, dir, sdk, legacy, props, Flag, packages, references, owned, allFiles);
        return new ProjectInfo(csprojPath, name, KindDetector.Detect(ctx), legacy,
            sources.OrderBy(x => x, StringComparer.Ordinal).ToList(), projectReferences,
            packages.OrderBy(x => x, StringComparer.Ordinal).ToList(), facets,
            assemblyReferences.Count == 0 ? null : assemblyReferences);
    }

    /// <summary>Files under the project folder that are not inside a sub-folder holding another csproj.</summary>
    private static List<ScannedFile> OwnedFiles(string dir, IReadOnlyList<ScannedFile> allFiles)
    {
        var prefix = dir.Length == 0 ? "" : dir + "/";
        var nestedDirs = allFiles.Where(f => f.Path.EndsWith(".csproj", StringComparison.Ordinal) && f.Path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(f => DirOf(f.Path)).Where(d => d != dir).ToList();
        return allFiles.Where(f => f.Path.StartsWith(prefix, StringComparison.Ordinal)
            && !nestedDirs.Any(n => f.Path.StartsWith(n + "/", StringComparison.Ordinal))).ToList();
    }

    /// <summary>NFC repo-relative path of an include, or null when it leaves the repo root or is too long to be a path.</summary>
    private static string? Resolve(string root, string dir, string include)
    {
        string full;
        try
        {
            full = Path.GetFullPath(Path.Combine(root, dir, include.Replace('\\', '/')));
        }
        catch (Exception e) when (e is PathTooLongException or ArgumentException or NotSupportedException)
        {
            return null;
        }
        var rel = Path.GetRelativePath(root, full).Replace('\\', '/').Normalize(NormalizationForm.FormC);
        return rel == ".." || rel.StartsWith("../", StringComparison.Ordinal) || Path.IsPathRooted(rel) ? null : rel;
    }

    internal const int MaxXmlBytes = 1024 * 1024;
    internal const int MaxXmlDepth = 100;

    /// <summary>Loads project XML under hard caps: 1 MiB size, 1 MiB characters, depth 100. A breach throws <see cref="FormatException"/>.</summary>
    private static XDocument LoadXml(string path)
    {
        byte[] bytes;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            if (stream.Length > MaxXmlBytes) throw new FormatException("XML file is too large.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            bytes = buffer.ToArray();
        }
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = MaxXmlBytes,
        };
        // Streaming pre-pass: stop at the first node deeper than the cap, before any tree is built.
        using (var scan = XmlReader.Create(new MemoryStream(bytes), settings))
            while (scan.Read())
                if (scan.Depth > MaxXmlDepth) throw new FormatException("XML nesting is too deep.");
        using var reader = XmlReader.Create(new MemoryStream(bytes), settings);
        return XDocument.Load(reader);
    }

    internal static string DirOf(string path) { var i = path.LastIndexOf('/'); return i < 0 ? "" : path[..i]; }
    internal static string Join(string dir, string name) => dir.Length == 0 ? name : dir + "/" + name;
}

internal sealed record KindContext(string Root, string Dir, string? Sdk, bool Legacy,
    IReadOnlyDictionary<string, string> Props, Func<string, bool> Flag, IReadOnlySet<string> Packages,
    IReadOnlyList<string> References, IReadOnlyList<ScannedFile> Owned, IReadOnlyList<ScannedFile> AllFiles);

internal static class KindDetector
{
    private static readonly string[] WebFormsExtensions = [".aspx", ".ascx", ".master", ".asax"];
    private const string WebFormsGuid = "349c5851-65df-11da-9384-00065b846f21";

    public static string Detect(KindContext c)
    {
        bool Pkg(Func<string, bool> p) => c.Packages.Any(p);
        bool HasExt(params string[] exts) => c.Owned.Any(f => exts.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase));
        bool Starts(string s, string prefix) => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        var exe = c.Props.GetValueOrDefault("OutputType") is "Exe" or "WinExe";

        if (c.Flag("IsTestProject") || Pkg(p => Starts(p, "xunit") || Starts(p, "nunit") || Starts(p, "MSTest") || p.Equals("Microsoft.NET.Test.Sdk", StringComparison.OrdinalIgnoreCase)))
            return ProjectKinds.Test;
        if (c.AllFiles.Any(f => f.Path == ProjectParser.Join(c.Dir, "host.json")) || Pkg(p => Starts(p, "Microsoft.Azure.Functions") || p.Equals("Microsoft.NET.Sdk.Functions", StringComparison.OrdinalIgnoreCase)))
            return ProjectKinds.AzureFunctions;
        if (IsUnity(c)) return ProjectKinds.Unity;
        if (c.Flag("UseMaui") || Pkg(p => Starts(p, "Xamarin.") || Starts(p, "Microsoft.Maui")))
            return ProjectKinds.MauiOrXamarin;
        if (HasExt(".svc") || c.References.Any(r => r.Equals("System.ServiceModel", StringComparison.OrdinalIgnoreCase)))
            return ProjectKinds.WcfService;
        if ((c.Legacy && c.Props.GetValueOrDefault("ProjectTypeGuids", "").Contains(WebFormsGuid, StringComparison.OrdinalIgnoreCase)) || HasExt(WebFormsExtensions))
            return ProjectKinds.AspNetWebForms;
        if (c.Legacy && (c.References.Any(r => Starts(r, "System.Web.Mvc")) || Pkg(p => Starts(p, "Microsoft.AspNet.Mvc"))))
            return ProjectKinds.AspNetMvcLegacy;
        if (HasExt(".razor") || c.Sdk == "Microsoft.NET.Sdk.BlazorWebAssembly") return ProjectKinds.Blazor;
        var web = c.Sdk == "Microsoft.NET.Sdk.Web";
        if (web) return ProjectKinds.AspNetCore;
        if (c.Sdk == "Microsoft.NET.Sdk.Worker" || (exe && Pkg(p => p == "Microsoft.Extensions.Hosting")))
            return ProjectKinds.WorkerService;
        if (c.Flag("UseWindowsForms")) return ProjectKinds.WinForms;
        if (c.Flag("UseWPF")) return ProjectKinds.Wpf;
        return exe ? ProjectKinds.Console : ProjectKinds.ClassLibrary;
    }

    private static bool IsUnity(KindContext c)
    {
        var current = Path.Combine(c.Root, c.Dir);
        var root = Path.GetFullPath(c.Root);
        while (true)
        {
            if (Directory.Exists(Path.Combine(current, "Assets")) && Directory.Exists(Path.Combine(current, "ProjectSettings"))) return true;
            if (Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar) == root.TrimEnd(Path.DirectorySeparatorChar)) return false;
            var parent = Path.GetDirectoryName(Path.GetFullPath(current));
            if (parent is null) return false;
            current = parent;
        }
    }
}
