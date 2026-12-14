using System.Text.RegularExpressions;
using CodeAtlas.Core;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis;
using Diagnostic = CodeAtlas.Core.Diagnostic;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// Reads .aspx, .ascx, .master and .asax markup. Links the markup file to its code-behind type (code_behind) and
/// OnEvent="Handler" attributes of runat="server" elements to handler methods (handles_event).
/// Handlers are found by parsing the code-behind file with Roslyn syntax only.
/// </summary>
public sealed class WebFormsAnalyzer : IAnalyzer
{
    private static readonly string[] Extensions = [".aspx", ".ascx", ".master", ".asax"];

    /// <summary>Markup larger than this is skipped with a diagnostic.</summary>
    internal const long MaxMarkupBytes = 1024 * 1024;

    private static readonly TimeSpan DefaultMatchTimeout = TimeSpan.FromSeconds(2);

    // NonBacktracking gives linear time, so a crafted attribute run cannot cause quadratic work; the timeout is a second guard.
    private readonly Regex _directive;
    private readonly Regex _tag;
    private readonly Regex _attribute;
    private readonly Regex _identifier;

    public string Id => "webforms-markup";
    public string Version => "0.2.0+rt" + RuntimeVersion.Current;

    public WebFormsAnalyzer() : this(DefaultMatchTimeout)
    {
    }

    /// <summary>Test seam: regex match timeout.</summary>
    internal WebFormsAnalyzer(TimeSpan matchTimeout) : this(matchTimeout, null)
    {
    }

    private readonly Action<string, string>? _probe;

    /// <summary>Test seam: a probe called with ("parse", repo-relative path) before a code-behind file is parsed; a test lets it throw.</summary>
    internal WebFormsAnalyzer(TimeSpan matchTimeout, Action<string, string>? probe) : this(matchTimeout, probe, GuardLimits.Default)
    {
    }

    private readonly GuardLimits _limits;

    /// <summary>Test seam: shorter time budgets and smaller caps.</summary>
    internal WebFormsAnalyzer(TimeSpan matchTimeout, Action<string, string>? probe, GuardLimits limits)
    {
        _probe = probe;
        _limits = limits;
        const RegexOptions safe = RegexOptions.NonBacktracking | RegexOptions.CultureInvariant;
        _directive = new Regex(@"<%@\s*(?<kind>\w+)(?<attrs>.*?)%>", safe | RegexOptions.Singleline, matchTimeout);
        _tag = new Regex(@"<(?<tag>[A-Za-z][\w:.\-]*)(?<attrs>\s[^<>]*)>", safe, matchTimeout);
        _attribute = new Regex(@"(?<name>[\w:.\-]+)\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)')", safe, matchTimeout);
        _identifier = new Regex(@"^[A-Za-z_]\w*$", safe, matchTimeout);
    }

    public bool CanAnalyze(WorkOrder order) => order.Files.Any(IsMarkup);

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) =>
        RoslynGuard.RunOnLargeStack(() => new Run(this, order, cancellationToken).Execute(), cancellationToken);

    private static bool IsMarkup(ScannedFile f) =>
        f.Language == "webforms-markup" && Extensions.Contains(Path.GetExtension(f.Path), StringComparer.OrdinalIgnoreCase);

    private sealed class Run(WebFormsAnalyzer owner, WorkOrder order, CancellationToken ct)
    {
        private readonly Dictionary<string, string> _projectNames = ProjectNames.Assign(order.Projects);
        private readonly Dictionary<string, ProjectCompile> _compiles = new(StringComparer.Ordinal);
        private readonly ParseGate _gate = new(owner._limits, owner._probe);

        private sealed record ProjectCompile(CSharpCompilation Compilation, Dictionary<string, SyntaxTree> Trees);

        private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);
        private readonly List<Edge> _edges = [];
        private readonly List<Diagnostic> _diagnostics = [];

        public GraphFragment Execute()
        {
            try { return ExecuteCore(); }
            finally { _gate.Dispose(); }
        }

        private GraphFragment ExecuteCore()
        {
            foreach (var file in order.Files.Where(IsMarkup).OrderBy(f => f.Path, StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                var path = Paths.Normalize(file.Path);
                try { Process(path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Diag(Resources.ReadFailedCode, string.Format(Resources.ReadFailedMessage, path), null);
                }
                catch (RegexMatchTimeoutException)
                {
                    Diag(Resources.RegexTimeoutCode, string.Format(Resources.RegexTimeoutMessage, path), null);
                }
                catch (InsufficientExecutionStackException)
                {
                    Diag(Resources.StackDepthCode, string.Format(Resources.StackDepthFileMessage, path), null);
                }
            }
            return new GraphFragment(_nodes.Values.ToList(), _edges, _diagnostics);
        }

        private void Process(string path)
        {
            if (Paths.LeavesRoot(path))
            {
                Diag(Resources.PathOutsideRootCode, string.Format(Resources.PathOutsideRootMessage, path), null);
                return;
            }
            if (new FileInfo(order.ResolvePath(path)).Length > MaxMarkupBytes)
            {
                Diag(Resources.FileTooLargeCode, string.Format(Resources.FileTooLargeMessage, path, MaxMarkupBytes), null);
                return;
            }
            var fileId = SymbolIds.File(path);
            _nodes.TryAdd(fileId, new Node(fileId, NodeKinds.File, Path.GetFileName(path), null, owner.Id, owner.Version,
                new Dictionary<string, string> { [Facet.Language] = "webforms-markup" }));
            var endpointId = path.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase) ? EmitPageEndpoint(path) : null;

            var text = File.ReadAllText(order.ResolvePath(path));
            var lines = new LineMap(text);
            var directive = owner._directive.Match(text);
            if (!directive.Success)
            {
                Diag(Resources.NoDirectiveCode, string.Format(Resources.NoDirectiveMessage, path), null);
                return;
            }
            var directiveSpan = lines.Span(path, directive.Index, directive.Length);
            var attributes = ReadAttributes(directive.Groups["attrs"].Value);
            if (!attributes.TryGetValue("Inherits", out var inherits) || inherits.Length == 0)
            {
                Diag(Resources.NoInheritsCode, string.Format(Resources.NoInheritsMessage, path), directiveSpan);
                return;
            }

            var directory = Paths.DirectoryOf(path);
            var codeBehind = attributes.TryGetValue("CodeBehind", out var cb) ? cb
                : attributes.TryGetValue("CodeFile", out var cf) ? cf : Path.GetFileName(path) + ".cs";
            var codeBehindPath = Paths.Normalize(Paths.Combine(directory, codeBehind));
            if (Paths.LeavesRoot(codeBehindPath))
            {
                Diag(Resources.CodeBehindOutsideRootCode, string.Format(Resources.CodeBehindOutsideRootMessage, codeBehind, path), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }
            var project = FindProject(path, codeBehindPath);
            if (project is not null)
                AddEdge(SymbolIds.Project(project.Path), fileId, EdgeKinds.Contains, null, Confidence.Exact);

            var full = order.ResolvePath(codeBehindPath);
            if (!File.Exists(full) && !order.Files.Any(f => f.Path == codeBehindPath))
            {
                Diag(Resources.MissingCodeBehindCode, string.Format(Resources.MissingCodeBehindMessage, codeBehindPath, path), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }
            if (project is null)
            {
                Diag(Resources.NoProjectCode, string.Format(Resources.NoProjectMessage, path), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }
            if (!project.SourceFiles.Select(Paths.Normalize).Contains(codeBehindPath))
            {
                Diag(Resources.CodeBehindNotCompiledCode, string.Format(Resources.CodeBehindNotCompiledMessage, codeBehindPath, project.Name), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }

            var projectName = _projectNames[project.Path];
            var compile = CompileOf(project, projectName);
            if (!compile.Trees.TryGetValue(codeBehindPath, out var tree))
            {
                Diag(Resources.ReadFailedCode, string.Format(Resources.ReadFailedMessage, codeBehindPath), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }
            var expected = SymbolId.Create(SymbolIds.Scheme, projectName, inherits.Split('.', StringSplitOptions.RemoveEmptyEntries));
            var declaration = tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>()
                .FirstOrDefault(t => SymbolIds.Type(projectName, t) == expected);
            if (declaration is null)
            {
                Diag(Resources.TypeNotFoundCode, string.Format(Resources.TypeNotFoundMessage, inherits, path, codeBehindPath), directiveSpan);
                Unresolved(fileId, inherits, EdgeKinds.CodeBehind, directiveSpan, null);
                return;
            }
            AddEdge(fileId, expected, EdgeKinds.CodeBehind, directiveSpan, Confidence.Exact);

            // The page is a request entry point. Its code runs through the page class and through its lifecycle and event methods.
            // The target ID comes from the symbol, the same way CSharpAnalyzer builds it. If a parameter type does not
            // bind in this single-project compilation, the ID cannot be proven to match, so the edge is not Exact.
            var model = compile.Compilation.GetSemanticModel(tree);
            var methods = declaration.ChildNodes().OfType<MethodDeclarationSyntax>()
                .Select(m => model.GetDeclaredSymbol(m))
                .OfType<IMethodSymbol>()
                .Select(m => (m.Name, Id: SymbolIds.Member(projectName, m), Verified: !m.Parameters.Any(p => SymbolIds.ContainsError(p.Type)), Lifecycle: IsLifecycle(m)))
                .OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
            if (endpointId is not null)
            {
                Expose(endpointId, expected, directiveSpan, "page");
                foreach (var m in methods.Where(m => m.Verified && m.Lifecycle))
                    Expose(endpointId, m.Id, directiveSpan, "lifecycle");
            }
            foreach (Match tag in owner._tag.Matches(text))
            {
                ct.ThrowIfCancellationRequested();
                EmitHandlers(fileId, endpointId, path, inherits, tag, methods, lines);
            }
        }

        private static readonly HashSet<string> LifecycleMethods = new(StringComparer.Ordinal)
        {
            "Page_PreInit", "Page_Init", "Page_InitComplete", "Page_PreLoad", "Page_Load", "Page_LoadComplete", "Page_PreRender",
            "Page_PreRenderComplete", "Page_SaveStateComplete", "Page_Unload", "Page_Error",
            "OnPreInit", "OnInit", "OnInitComplete", "OnPreLoad", "OnLoad", "OnLoadComplete", "OnPreRender", "OnPreRenderComplete", "OnUnload", "OnError",
        };

        /// <summary>A lifecycle name with the shape ASP.NET calls: <c>Page_X(object, EventArgs)</c> or <c>OnX(EventArgs)</c>. An overload with other parameters is not one.</summary>
        private static bool IsLifecycle(IMethodSymbol m) =>
            LifecycleMethods.Contains(m.Name) && !m.IsStatic
            && (m.Name.StartsWith("Page_", StringComparison.Ordinal)
                ? m.Parameters.Length == 2 && m.Parameters[0].Type.SpecialType == SpecialType.System_Object && m.Parameters[1].Type.Name == "EventArgs"
                : m.Parameters.Length == 1 && m.Parameters[0].Type.Name == "EventArgs");

        private readonly HashSet<(string, string)> _exposed = [];

        /// <summary>One exposes edge from a page class or method to the page endpoint. A pair is written once.</summary>
        private void Expose(string endpointId, string from, SourceSpan span, string entry)
        {
            if (!_exposed.Add((endpointId, from))) return;
            AddEdge(from, endpointId, EdgeKinds.Exposes, span, Confidence.Exact, new Dictionary<string, string> { [Facet.WebFormsEntry] = entry });
        }

        /// <summary>
        /// The endpoint of a page: GET and the path below the web project folder, lower-cased like every endpoint path.
        /// Postbacks use the same URL. Controls, master pages and the Global.asax give no endpoint.
        /// </summary>
        private string EmitPageEndpoint(string path)
        {
            var project = FindProject(path, "");
            var directory = project is null ? "" : Paths.DirectoryOf(Paths.Normalize(project.Path));
            var relative = directory.Length > 0 && path.StartsWith(directory + "/", StringComparison.Ordinal) ? path[(directory.Length + 1)..] : path;
            var urlPath = HttpPaths.Normalize(relative);
            var name = "GET " + urlPath;
            var id = SymbolId.Create("endpoint", "", name);
            _nodes.TryAdd(id, new Node(id, NodeKinds.Endpoint, name, null, owner.Id, owner.Version,
                new Dictionary<string, string> { [Facet.HttpMethod] = "GET", [Facet.HttpPath] = urlPath, [Facet.WebFormsPage] = path }));
            return id;
        }

        private void EmitHandlers(string fileId, string? endpointId, string path, string inherits, Match tag, List<(string Name, string Id, bool Verified, bool Lifecycle)> methods, LineMap lines)
        {
            var attrsGroup = tag.Groups["attrs"];
            var attrs = owner._attribute.Matches(attrsGroup.Value).ToList();
            if (!attrs.Any(a => a.Groups["name"].Value.Equals("runat", StringComparison.OrdinalIgnoreCase)
                    && a.Groups["value"].Value.Equals("server", StringComparison.OrdinalIgnoreCase))) return;
            var control = attrs.FirstOrDefault(a => a.Groups["name"].Value.Equals("ID", StringComparison.OrdinalIgnoreCase))?.Groups["value"].Value
                ?? tag.Groups["tag"].Value;

            foreach (var attr in attrs)
            {
                ct.ThrowIfCancellationRequested();
                var name = attr.Groups["name"].Value;
                var handler = attr.Groups["value"].Value.Trim();
                if (name.Length < 3 || !name.StartsWith("On", StringComparison.OrdinalIgnoreCase) || !char.IsLetter(name[2])
                    || name.StartsWith("OnClient", StringComparison.OrdinalIgnoreCase) || !owner._identifier.IsMatch(handler)) continue;
                var eventName = name[2..];
                var span = lines.Span(path, attrsGroup.Index + attr.Index, attr.Length);
                var facets = new Dictionary<string, string> { [Facet.Control] = control, [Facet.Event] = eventName };
                var candidates = methods.Where(m => m.Name == handler).ToList();
                var found = candidates.FirstOrDefault();
                if (candidates.Count > 1)
                {
                    Diag(Resources.HandlerAmbiguousCode, string.Format(Resources.HandlerAmbiguousMessage, handler, eventName, control, inherits, candidates.Count), span);
                    Unresolved(fileId, inherits + "." + handler, EdgeKinds.HandlesEvent, span, facets);
                }
                else if (found.Id is not null && found.Verified)
                {
                    AddEdge(fileId, found.Id, EdgeKinds.HandlesEvent, span, Confidence.Exact, facets);
                    if (endpointId is not null) Expose(endpointId, found.Id, span, "event");
                }
                else if (found.Id is not null)
                {
                    Diag(Resources.HandlerIdUnverifiedCode, string.Format(Resources.HandlerIdUnverifiedMessage, handler, eventName, control), span);
                    Unresolved(fileId, inherits + "." + handler, EdgeKinds.HandlesEvent, span, facets);
                }
                else
                {
                    Diag(Resources.HandlerNotFoundCode, string.Format(Resources.HandlerNotFoundMessage, handler, eventName, control, inherits), span);
                    Unresolved(fileId, inherits + "." + handler, EdgeKinds.HandlesEvent, span, facets);
                }
            }
        }

        /// <summary>One compilation per project from its .cs sources (framework and supplied references only), shared by all markup files of the project.</summary>
        private ProjectCompile CompileOf(ProjectInfo project, string name)
        {
            if (_compiles.TryGetValue(project.Path, out var cached)) return cached;
            var parse = new CSharpParseOptions(LanguageVersion.Latest);
            var trees = new Dictionary<string, SyntaxTree>(StringComparer.Ordinal);
            foreach (var raw in project.SourceFiles.Select(Paths.Normalize).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal))
            {
                ct.ThrowIfCancellationRequested();
                if (Paths.LeavesRoot(raw)) continue;
                try
                {
                    var full = order.ResolvePath(raw);
                    if (new FileInfo(full).Length > RoslynGuard.MaxSourceBytes)
                    {
                        Diag(Resources.SourceTooLargeCode, string.Format(Resources.SourceTooLargeMessage, raw, RoslynGuard.MaxSourceBytes), null);
                        continue;
                    }
                    var text = File.ReadAllText(full);
                    var tree = _gate.Parse(raw, text, parse, (code, message) => Diag(code, message, null), ct);
                    if (tree is not null) trees[raw] = tree;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* reported when a markup file needs this file */ }
            }
            var compilation = CSharpCompilation.Create(name, trees.OrderBy(t => t.Key, StringComparer.Ordinal).Select(t => t.Value),
                ReferenceProvider.For(order, project), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
            return _compiles[project.Path] = new ProjectCompile(compilation, trees);
        }

        private ProjectInfo? FindProject(string markupPath, string codeBehindPath)
        {
            var owning = order.Projects.OrderBy(p => p.Path, StringComparer.Ordinal)
                .FirstOrDefault(p => p.SourceFiles.Select(Paths.Normalize).Contains(codeBehindPath));
            if (owning is not null) return owning;
            return order.Projects
                .Where(p => Paths.DirectoryOf(Paths.Normalize(p.Path)) is var d && (d.Length == 0 || markupPath.StartsWith(d + "/", StringComparison.Ordinal)))
                .OrderByDescending(p => Paths.DirectoryOf(Paths.Normalize(p.Path)).Length).ThenBy(p => p.Path, StringComparer.Ordinal)
                .FirstOrDefault();
        }

        private Dictionary<string, string> ReadAttributes(string text)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match m in owner._attribute.Matches(text)) result.TryAdd(m.Groups["name"].Value, m.Groups["value"].Value);
            return result;
        }

        private void Unresolved(string from, string externalName, string kind, SourceSpan span, IReadOnlyDictionary<string, string>? facets)
        {
            var node = ExternalNodes.Create(externalName, CSharpAnalyzer.DefaultVersion);
            _nodes.TryAdd(node.Id, node);
            AddEdge(from, node.Id, kind, span, Confidence.Unresolved, facets);
        }

        private void AddEdge(string from, string to, string kind, SourceSpan? span, Confidence confidence, IReadOnlyDictionary<string, string>? facets = null) =>
            _edges.Add(new Edge(from, to, kind, span, owner.Id, confidence, facets ?? new Dictionary<string, string>()));

        private void Diag(string code, string message, SourceSpan? span) => _diagnostics.Add(new Diagnostic(code, message, span, owner.Id));
    }

    /// <summary>Offset to 1-based line and column.</summary>
    private sealed class LineMap
    {
        private readonly List<int> _starts = [0];

        public LineMap(string text)
        {
            for (var i = 0; i < text.Length; i++)
                if (text[i] == '\n') _starts.Add(i + 1);
        }

        public SourceSpan Span(string path, int offset, int length)
        {
            var (l1, c1) = At(offset);
            var (l2, c2) = At(offset + length);
            return new SourceSpan(path, l1, c1, l2, c2);
        }

        private (int Line, int Column) At(int offset)
        {
            var i = _starts.BinarySearch(offset);
            if (i < 0) i = ~i - 1;
            return (i + 1, offset - _starts[i] + 1);
        }
    }
}
