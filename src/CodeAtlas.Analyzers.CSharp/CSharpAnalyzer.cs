using System.Diagnostics;
using System.Text.RegularExpressions;
using CodeAtlas.Core;
using Diagnostic = CodeAtlas.Core.Diagnostic;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// Roslyn analyzer: one compilation per project, no MSBuild and no NuGet.
/// Structure edges: project contains file and top-level namespace (or global-namespace type), namespace contains child
/// namespace and type, file declares type, type declares member and nested type.
/// Caller rule for calls: the smallest enclosing method-like member, property or field; lambdas and local functions belong to
/// that member; calls outside any member belong to the enclosing type; top-level statements belong to the entry method.
/// </summary>
public sealed class CSharpAnalyzer : IAnalyzer
{
    internal const string AnalyzerId = "csharp-roslyn";
    public string Id => AnalyzerId;
    private readonly string _runtimeVersion;

    /// <summary>The version carries the core-library runtime that binds the code, so a runtime change changes the snapshot ID.</summary>
    public string Version => VersionFor(_runtimeVersion);

    internal static string VersionFor(string runtimeVersion) => "0.2.0+rt" + runtimeVersion;

    /// <summary>Version of a default-constructed analyzer; what the other analyzer writes on the shared <c>ext::</c> nodes.</summary>
    internal static string DefaultVersion => VersionFor(Environment.Version.ToString());

    public CSharpAnalyzer() : this(Environment.Version.ToString())
    {
    }

    /// <summary>Test seam: lets a test pass another runtime version string.</summary>
    internal CSharpAnalyzer(string runtimeVersion) : this(runtimeVersion, null)
    {
    }

    /// <summary>Test seam: a probe called with ("parse" or "bind", repo-relative path) before that step; a test lets it throw.</summary>
    internal CSharpAnalyzer(string runtimeVersion, Action<string, string>? probe) : this(runtimeVersion, probe, GuardLimits.Default)
    {
    }

    /// <summary>Test seam: shorter time budgets and smaller caps.</summary>
    internal CSharpAnalyzer(string runtimeVersion, Action<string, string>? probe, GuardLimits limits)
    {
        _runtimeVersion = runtimeVersion;
        _probe = probe;
        _limits = limits;
    }

    private readonly Action<string, string>? _probe;
    private readonly GuardLimits _limits;

    public bool CanAnalyze(WorkOrder order) =>
        order.Projects.Any(p => p.SourceFiles.Any(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)));

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default) =>
        RoslynGuard.RunOnLargeStack(() => new Run(this, order, cancellationToken).Execute(), cancellationToken);

    internal static readonly Lazy<IReadOnlyList<MetadataReference>> CoreReferences = new(LoadCoreReferences);

    private static IReadOnlyList<MetadataReference> LoadCoreReferences()
    {
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string;
        var paths = tpa is null
            ? Directory.EnumerateFiles(Path.GetDirectoryName(typeof(object).Assembly.Location)!, "*.dll")
            : tpa.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return paths
            .Where(p => IsCoreAssembly(Path.GetFileNameWithoutExtension(p)))
            .OrderBy(Path.GetFileName, StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToList();
    }

    private static bool IsCoreAssembly(string name) =>
        name.StartsWith("System.", StringComparison.Ordinal) || name is "System" or "mscorlib" or "netstandard" or "Microsoft.CSharp";

    private sealed class Run
    {
        private static readonly SymbolDisplayFormat ExternalFormat = SymbolDisplayFormat.CSharpErrorMessageFormat;

        private readonly CSharpAnalyzer _owner;
        private readonly WorkOrder _order;
        private readonly Dictionary<string, Node> _nodes = new(StringComparer.Ordinal);
        private readonly List<Edge> _edges = [];
        private readonly List<Diagnostic> _diagnostics = [];
        private readonly HashSet<string> _projectNames = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _declaredNames = new(StringComparer.Ordinal); // csproj path -> ProjectInfo.Name as scanned
        private readonly Dictionary<string, SortedSet<string>> _implementers = new(StringComparer.Ordinal);

        private readonly CancellationToken _callerCt;
        private readonly ParseGate _gate;

        /// <summary>The token of the work in progress: the caller's token, or while a project binds, that token joined with the project's budget.</summary>
        private CancellationToken _ct;

        public Run(CSharpAnalyzer owner, WorkOrder order, CancellationToken cancellationToken)
        {
            _owner = owner;
            _order = order;
            _callerCt = _ct = cancellationToken;
            _gate = new ParseGate(owner._limits, owner._probe);
        }

        private void Report(string code, string message) => _diagnostics.Add(new Diagnostic(code, message, null, _owner.Id));

        public GraphFragment Execute()
        {
            try { return ExecuteCore(); }
            finally { _gate.Dispose(); }
        }

        private GraphFragment ExecuteCore()
        {
            var projects = UniqueNames(_order.Projects.OrderBy(p => p.Path, StringComparer.Ordinal));
            foreach (var p in projects) _projectNames.Add(p.Name);

            var references = ResolveReferences(projects);
            foreach (var p in projects)
            {
                _ct.ThrowIfCancellationRequested();
                AddProjectNode(p, references[p]);
            }

            var compiled = CompileAll(projects, references);
            ForEachProject(compiled, EmitDeclarations);
            ForEachProject(compiled, EmitLocalFunctions);
            ForEachProject(compiled, EmitEndpoints);
            ForEachProject(compiled, IndexDispatch);
            ForEachProject(compiled, EmitCalls);
            ApplyCoreFacets(projects);

            return new GraphFragment(_nodes.Values.ToList(), _edges, _diagnostics);
        }

        /// <summary>Universal facets from project kind and file path: test projects and generated files.
        /// One pass over the emitted nodes; Core reads only the facets.</summary>
        private void ApplyCoreFacets(List<ProjectInfo> projects)
        {
            var kindByName = new Dictionary<string, string>(StringComparer.Ordinal);
            var kindByPath = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var p in projects)
            {
                kindByName.TryAdd(p.Name, p.Kind);
                kindByPath.TryAdd(p.Path, p.Kind);
            }
            foreach (var id in _nodes.Keys.ToList())
            {
                var node = _nodes[id];
                var path = node.Span?.FilePath
                    ?? (node.Id.StartsWith("file::", StringComparison.Ordinal) ? node.Id[6..] : null);
                var segments = path is null ? [] : PathSegments(path);
                var isTest = IsTestSegments(segments)
                    || (ProjectNameOf(node.Id) is { } projectName && kindByName.GetValueOrDefault(projectName) == ProjectKinds.Test)
                    || (node.Id.StartsWith("proj::", StringComparison.Ordinal)
                        && kindByPath.GetValueOrDefault(node.Id[6..]) == ProjectKinds.Test);
                var isGenerated = IsGeneratedSegments(segments);
                if (!isTest && !isGenerated) continue;
                var facets = new Dictionary<string, string>(node.Facets, StringComparer.Ordinal);
                if (isTest) facets[CoreFacets.Test] = "true";
                if (isGenerated) facets[CoreFacets.Generated] = "true";
                _nodes[id] = node with { Facets = facets };
            }
        }

        private static string? ProjectNameOf(string id)
        {
            if (!id.StartsWith("cs:", StringComparison.Ordinal)) return null;
            var rest = id[3..];
            var cut = rest.IndexOf(':');
            return cut > 0 ? rest[..cut] : null;
        }

        private static bool IsTestSegments(string[] segments) =>
            segments.Any(s => s == "__tests__" || s == "Tests" || s.EndsWith(".Tests", StringComparison.Ordinal));

        private static bool IsGeneratedPath(string path) => IsGeneratedSegments(PathSegments(path));

        private static bool IsGeneratedSegments(string[] segments) =>
            segments.Length > 0 && (segments.Contains("obj")
                || segments[^1].EndsWith(".g.cs", StringComparison.OrdinalIgnoreCase)
                || segments[^1].EndsWith(".generated.cs", StringComparison.OrdinalIgnoreCase));

        private static string[] PathSegments(string path) =>
            path.Split('/', '\\', StringSplitOptions.RemoveEmptyEntries);

        private readonly Dictionary<ProjectInfo, Stopwatch> _bindClocks = [];
        private readonly HashSet<ProjectInfo> _bindTimedOut = [];

        /// <summary>
        /// One phase over all projects. A project the compiler cannot walk (too deep) gives a diagnostic, never a crash.
        /// Each project has one bind budget for all its phases together: when it runs out, the project keeps what it emitted,
        /// gets one diagnostic and skips its later phases. The budget works through the cancellation token that Roslyn and the emit loops check.
        /// </summary>
        private void ForEachProject(List<Compiled> compiled, Action<Compiled> phase)
        {
            foreach (var c in compiled)
            {
                _callerCt.ThrowIfCancellationRequested();
                if (_bindTimedOut.Contains(c.Project)) continue;
                if (!_bindClocks.TryGetValue(c.Project, out var clock)) _bindClocks[c.Project] = clock = new Stopwatch();
                var budget = _owner._limits.BindBudget;
                using var phaseBudget = CancellationTokenSource.CreateLinkedTokenSource(_callerCt);
                phaseBudget.CancelAfter(budget > clock.Elapsed ? budget - clock.Elapsed : TimeSpan.Zero);
                _ct = phaseBudget.Token;
                clock.Start();
                try { phase(c); }
                catch (InsufficientExecutionStackException)
                {
                    _diagnostics.Add(new Diagnostic(Resources.StackDepthCode, string.Format(Resources.StackDepthProjectMessage, c.Project.Name), null, _owner.Id));
                }
                catch (OperationCanceledException) when (!_callerCt.IsCancellationRequested && phaseBudget.IsCancellationRequested)
                {
                    _bindTimedOut.Add(c.Project);
                    var seconds = budget.TotalSeconds.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    _diagnostics.Add(new Diagnostic(Resources.BindTimeoutCode, string.Format(Resources.BindTimeoutMessage, c.Project.Name, seconds), null, _owner.Id));
                }
                finally
                {
                    clock.Stop();
                    _ct = _callerCt;
                }
            }
        }

        // ---------- project graph ----------

        private List<ProjectInfo> UniqueNames(IEnumerable<ProjectInfo> ordered)
        {
            var names = ProjectNames.Assign(_order.Projects);
            var result = new List<ProjectInfo>();
            foreach (var p in ordered)
            {
                _declaredNames[p.Path] = p.Name;
                var name = names[p.Path];
                if (name == p.Name) { result.Add(p); continue; }
                if (name == ProjectNames.EffectiveName(p)) { result.Add(p with { Name = name }); continue; } // blank stem: the file name, no diagnostic
                _diagnostics.Add(new Diagnostic(Resources.DuplicateProjectNameCode, string.Format(Resources.DuplicateProjectNameMessage, p.Name, p.Path, name), null, _owner.Id));
                result.Add(p with { Name = name });
            }
            return result;
        }

        private Dictionary<ProjectInfo, List<ProjectInfo>> ResolveReferences(List<ProjectInfo> projects)
        {
            var byPath = projects.GroupBy(p => p.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var byName = projects.GroupBy(p => _declaredNames[p.Path], StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var result = new Dictionary<ProjectInfo, List<ProjectInfo>>();
            foreach (var p in projects)
            {
                var list = new List<ProjectInfo>();
                foreach (var raw in p.ProjectReferences.OrderBy(r => r, StringComparer.Ordinal))
                {
                    var normalized = Paths.Normalize(raw);
                    var relativeToProject = Paths.Normalize(Paths.Combine(Paths.DirectoryOf(p.Path), raw));
                    if (Paths.LeavesRoot(relativeToProject) || Path.IsPathRooted(raw))
                    {
                        _diagnostics.Add(new Diagnostic(Resources.ProjectRefOutsideRootCode, string.Format(Resources.ProjectRefOutsideRootMessage, p.Name, raw), null, _owner.Id));
                        continue;
                    }
                    var target = byPath.GetValueOrDefault(normalized) ?? byPath.GetValueOrDefault(relativeToProject)
                        ?? byName.GetValueOrDefault(Path.GetFileNameWithoutExtension(normalized));
                    if (target is null)
                        _diagnostics.Add(new Diagnostic(Resources.UnresolvedProjectRefCode, string.Format(Resources.UnresolvedProjectRefMessage, p.Name, raw), null, _owner.Id));
                    else if (!list.Contains(target)) list.Add(target);
                }
                result[p] = list;
            }
            return result;
        }

        private void AddProjectNode(ProjectInfo p, List<ProjectInfo> refs)
        {
            var facets = new SortedDictionary<string, string>(p.Facets.ToDictionary(kv => kv.Key, kv => kv.Value), StringComparer.Ordinal)
            {
                [Facet.ProjectKind] = p.Kind,
                [Facet.Legacy] = p.Legacy ? "true" : "false",
            };
            AddNode(new Node(SymbolIds.Project(p.Path), NodeKinds.Project, p.Name, null, _owner.Id, _owner.Version, facets));
            foreach (var r in refs) AddEdge(SymbolIds.Project(p.Path), SymbolIds.Project(r.Path), EdgeKinds.DependsOn, null, Confidence.Exact);
        }

        private sealed record Compiled(ProjectInfo Project, CSharpCompilation Compilation, IReadOnlyList<SyntaxTree> Trees);

        private List<Compiled> CompileAll(List<ProjectInfo> projects, Dictionary<ProjectInfo, List<ProjectInfo>> references)
        {
            var state = new Dictionary<ProjectInfo, int>(); // 1 visiting, 2 done
            var ordered = new List<ProjectInfo>();
            var dropped = new HashSet<(ProjectInfo, ProjectInfo)>();

            void Visit(ProjectInfo p)
            {
                _ct.ThrowIfCancellationRequested();
                if (state.TryGetValue(p, out var s) && s == 2) return;
                state[p] = 1;
                foreach (var r in references[p])
                {
                    if (state.TryGetValue(r, out var rs) && rs == 1)
                    {
                        dropped.Add((p, r));
                        _diagnostics.Add(new Diagnostic(Resources.ProjectCycleCode, string.Format(Resources.ProjectCycleMessage, p.Name, r.Name), null, _owner.Id));
                    }
                    else Visit(r);
                }
                state[p] = 2;
                ordered.Add(p);
            }
            foreach (var p in projects) Visit(p);

            var compiled = new Dictionary<ProjectInfo, Compiled>();
            var result = new List<Compiled>();
            foreach (var p in ordered)
            {
                _ct.ThrowIfCancellationRequested();
                var trees = ParseSources(p);
                var refs = new List<MetadataReference>(ReferenceProvider.For(_order, p));
                foreach (var missing in ReferenceProvider.MissingAssemblies(p, refs))
                    _diagnostics.Add(new Diagnostic(Resources.ReferenceNotAvailableCode, string.Format(Resources.ReferenceNotAvailableMessage, p.Name, missing),
                        new SourceSpan(p.Path, 1, 1, 1, 1), _owner.Id));
                foreach (var r in references[p].Where(r => !dropped.Contains((p, r)) && compiled.ContainsKey(r)))
                    refs.Add(compiled[r].Compilation.ToMetadataReference());
                var hasTopLevel = trees.Any(t => t.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Any());
                var options = new CSharpCompilationOptions(hasTopLevel ? OutputKind.ConsoleApplication : OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false); // no pool threads: they have small stacks
                var compilation = CSharpCompilation.Create(p.Name, trees, refs, options);
                var c = new Compiled(p, compilation, trees);
                compiled[p] = c;
                result.Add(c);
            }
            return result;
        }

        private List<SyntaxTree> ParseSources(ProjectInfo p)
        {
            var parse = new CSharpParseOptions(LanguageVersion.Latest);
            var trees = new List<SyntaxTree>();
            foreach (var raw in p.SourceFiles.Select(Paths.Normalize).Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            {
                _ct.ThrowIfCancellationRequested();
                string text;
                if (Paths.LeavesRoot(raw) || Path.IsPathRooted(raw))
                {
                    _diagnostics.Add(new Diagnostic(Resources.MissingSourceCode, string.Format(Resources.MissingSourceMessage, raw, p.Name), null, _owner.Id));
                    continue;
                }
                try
                {
                    var full = _order.ResolvePath(raw);
                    if (new FileInfo(full).Length > RoslynGuard.MaxSourceBytes)
                    {
                        _diagnostics.Add(new Diagnostic(Resources.SourceTooLargeCode, string.Format(Resources.SourceTooLargeMessage, raw, RoslynGuard.MaxSourceBytes), null, _owner.Id));
                        continue;
                    }
                    text = File.ReadAllText(full);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _diagnostics.Add(new Diagnostic(Resources.MissingSourceCode, string.Format(Resources.MissingSourceMessage, raw, p.Name), null, _owner.Id));
                    continue;
                }
                var tree = _gate.Parse(raw, text, parse, Report, _ct);
                if (tree is null) continue;
                trees.Add(tree);
                AddNode(new Node(SymbolIds.File(raw), NodeKinds.File, Path.GetFileName(raw), null, _owner.Id, _owner.Version,
                    new Dictionary<string, string> { [Facet.Language] = "csharp" }));
                AddEdge(SymbolIds.Project(p.Path), SymbolIds.File(raw), EdgeKinds.Contains, null, Confidence.Exact);
            }
            return trees;
        }

        // ---------- declarations ----------

        private void EmitDeclarations(Compiled c)
        {
            var project = c.Project;
            var projectId = SymbolIds.Project(project.Path);
            EmitNamespace(c, c.Compilation.Assembly.GlobalNamespace, projectId);
            EmitEntryMethod(c, projectId);
        }

        private void EmitEntryMethod(Compiled c, string projectId)
        {
            var global = c.Trees
                .SelectMany(t => t.GetRoot().ChildNodes().OfType<GlobalStatementSyntax>().Take(1))
                .FirstOrDefault();
            if (global is null) return;
            var typeId = SymbolIds.EntryType(c.Project.Name);
            var methodId = SymbolIds.EntryMethod(c.Project.Name);
            var span = SpanOf(global);
            var filePath = global.SyntaxTree.FilePath;
            if (_nodes.TryAdd(typeId, new Node(typeId, NodeKinds.Type, SymbolIds.EntryTypeName, span, _owner.Id, _owner.Version,
                    new Dictionary<string, string> { [Facet.TypeKind] = "class", [Facet.Synthesized] = "true" })))
            {
                AddEdge(projectId, typeId, EdgeKinds.Contains, null, Confidence.Exact);
                AddEdge(SymbolIds.File(filePath), typeId, EdgeKinds.Declares, span, Confidence.Exact);
            }
            AddNode(new Node(methodId, NodeKinds.Callable, SymbolIds.EntryMethodName, span, _owner.Id, _owner.Version,
                new Dictionary<string, string> { [Facet.MethodKind] = "entry", [Facet.Synthesized] = "true" }));
            AddEdge(typeId, methodId, EdgeKinds.Declares, span, Confidence.Exact);
        }

        private void EmitNamespace(Compiled c, INamespaceSymbol ns, string parentId)
        {
            foreach (var child in ns.GetNamespaceMembers().OrderBy(n => n.Name, StringComparer.Ordinal))
            {
                _ct.ThrowIfCancellationRequested();
                if (!ContainsSourceTypes(child)) continue;
                var id = SymbolIds.Namespace(c.Project.Name, child);
                AddNode(new Node(id, NodeKinds.Namespace, child.Name, null, _owner.Id, _owner.Version, new Dictionary<string, string>()));
                AddEdge(parentId, id, EdgeKinds.Contains, null, Confidence.Exact);
                EmitNamespace(c, child, id);
            }
            foreach (var type in ns.GetTypeMembers().OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Arity))
            {
                _ct.ThrowIfCancellationRequested();
                if (!IsDeclared(type)) continue;
                EmitType(c, type, parentId, EdgeKinds.Contains);
            }
        }

        private static bool IsDeclared(ISymbol s) => !s.IsImplicitlyDeclared && s.Locations.Any(l => l.IsInSource);

        private static bool ContainsSourceTypes(INamespaceSymbol ns) =>
            ns.GetTypeMembers().Any(IsDeclared) || ns.GetNamespaceMembers().Any(ContainsSourceTypes);

        private void EmitType(Compiled c, INamedTypeSymbol type, string parentId, string parentEdge)
        {
            var id = SymbolIds.Type(c.Project.Name, type);
            var span = FirstSpan(type);
            var facets = new Dictionary<string, string>
            {
                [Facet.TypeKind] = type.TypeKind.ToString().ToLowerInvariant(),
                [Facet.Accessibility] = type.DeclaredAccessibility.ToString().ToLowerInvariant(),
            };
            if (!TryAddDeclared(new Node(id, NodeKinds.Type, type.Name, span, _owner.Id, _owner.Version, facets))) return;
            AddEdge(parentId, id, parentEdge, null, Confidence.Exact);
            foreach (var syntaxRef in type.DeclaringSyntaxReferences.OrderBy(r => r.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(r => r.Span.Start))
                AddEdge(SymbolIds.File(syntaxRef.SyntaxTree.FilePath), id, EdgeKinds.Declares, SpanOf(syntaxRef.GetSyntax()), Confidence.Exact);

            EmitBaseTypes(type, id, span);

            EmitMembers(c, type, id);
        }

        /// <summary>Members of a type. An extension block (C# 14) has no node: its members belong to the static class that holds the block.</summary>
        private void EmitMembers(Compiled c, INamedTypeSymbol container, string id)
        {
            var project = c.Project.Name;
            foreach (var member in container.GetMembers().OrderBy(m => m.Name, StringComparer.Ordinal)
                .ThenBy(m => FirstReference(m)?.SyntaxTree.FilePath ?? "", StringComparer.Ordinal).ThenBy(m => FirstReference(m)?.Span.Start ?? 0))
            {
                _ct.ThrowIfCancellationRequested();
                switch (member)
                {
                    case INamedTypeSymbol { IsExtension: true } block when IsDeclared(block):
                        EmitMembers(c, block, id);
                        break;
                    case INamedTypeSymbol nested when IsDeclared(nested):
                        EmitType(c, nested, id, EdgeKinds.Declares);
                        break;
                    case IMethodSymbol m when HasNode(m):
                        var methodFacets = new Dictionary<string, string> { [Facet.MethodKind] = m.MethodKind.ToString().ToLowerInvariant() };
                        if (IsHttpHandlerEntry(container, m)) methodFacets[Facet.HttpHandlerMethod] = "true";
                        EmitMember(project, id, m, NodeKinds.Callable, methodFacets);
                        break;
                    case IPropertySymbol p when IsDeclared(p):
                        EmitMember(project, id, p, NodeKinds.Property, []);
                        break;
                    case IFieldSymbol f when IsDeclared(f):
                        EmitMember(project, id, f, NodeKinds.Field, []);
                        break;
                }
            }
        }

        /// <summary>True for a method this analyzer emits a node for: declared in source, of a kind below.</summary>
        private static bool HasNode(IMethodSymbol m) =>
            IsDeclared(m) && m.MethodKind is MethodKind.Ordinary or MethodKind.Constructor or MethodKind.StaticConstructor
                or MethodKind.Destructor or MethodKind.UserDefinedOperator or MethodKind.Conversion or MethodKind.ExplicitInterfaceImplementation;

        private static readonly string[] HttpHandlerTypes = ["IHttpHandler", "IHttpAsyncHandler", "HttpTaskAsyncHandler"];

        /// <summary>
        /// ProcessRequest (or ProcessRequestAsync) of a class that is an ASP.NET HTTP handler: it is the entry of a request.
        /// A handler is found by its bound interfaces and also by the names in its base list, so it counts when System.Web does not bind.
        /// </summary>
        private static bool IsHttpHandlerEntry(INamedTypeSymbol type, IMethodSymbol method)
        {
            if (method.MethodKind != MethodKind.Ordinary || method.IsStatic) return false;
            if (method.Name is not ("ProcessRequest" or "ProcessRequestAsync")) return false;
            for (var t = type; t is not null; t = t.BaseType)
            {
                if (HttpHandlerTypes.Contains(t.Name, StringComparer.Ordinal) && t.ContainingNamespace?.ToDisplayString() == "System.Web") return true;
                if (t.AllInterfaces.Any(i => HttpHandlerTypes.Contains(i.Name, StringComparer.Ordinal) && i.ContainingNamespace?.ToDisplayString() == "System.Web")) return true;
            }
            return type.DeclaringSyntaxReferences
                .Select(r => r.GetSyntax())
                .OfType<BaseTypeDeclarationSyntax>()
                .SelectMany(d => d.BaseList?.Types ?? [])
                .Any(b => HttpHandlerTypes.Contains(SimpleName(b.Type), StringComparer.Ordinal));
        }

        private static string SimpleName(TypeSyntax type) => type switch
        {
            QualifiedNameSyntax q => SimpleName(q.Right),
            AliasQualifiedNameSyntax a => SimpleName(a.Name),
            GenericNameSyntax g => g.Identifier.Text,
            SimpleNameSyntax s => s.Identifier.Text,
            _ => "",
        };

        private void EmitMember(string project, string typeId, ISymbol member, string kind, Dictionary<string, string> facets)
        {
            var id = SymbolIds.Member(project, member);
            facets[Facet.Accessibility] = member.DeclaredAccessibility.ToString().ToLowerInvariant();
            var span = FirstSpan(member);
            if (TryAddDeclared(new Node(id, kind, member.Name, span, _owner.Id, _owner.Version, facets)))
                AddEdge(typeId, id, EdgeKinds.Declares, span, Confidence.Exact);
        }

        /// <summary>Local functions get a callable node below their member (or outer local function) so calls to them have a target.</summary>
        private void EmitLocalFunctions(Compiled c)
        {
            foreach (var tree in c.Trees)
            {
                _ct.ThrowIfCancellationRequested();
                var model = c.Compilation.GetSemanticModel(tree);
                foreach (var syntax in tree.GetRoot().DescendantNodes().OfType<LocalFunctionStatementSyntax>())
                {
                    _ct.ThrowIfCancellationRequested();
                    if (model.GetDeclaredSymbol(syntax) is not IMethodSymbol local) continue;
                    var parent = SymbolIds.LocalParentId(c.Project.Name, local.ContainingSymbol);
                    var id = SymbolIds.LocalFunction(c.Project.Name, local);
                    if (parent is null || id is null) continue;
                    // A parent without a node (an event, say) hangs the local function below the containing type instead.
                    if (!_nodes.ContainsKey(parent) && local.ContainingType is { } owner) parent = SymbolIds.Type(c.Project.Name, owner);
                    var span = SpanOf(syntax);
                    var facets = new Dictionary<string, string> { [Facet.MethodKind] = "local" };
                    if (TryAddDeclared(new Node(id, NodeKinds.Callable, local.Name, span, _owner.Id, _owner.Version, facets)))
                        AddEdge(parent, id, EdgeKinds.Declares, span, Confidence.Exact);
                }
            }
        }

        // ---------- endpoints (ASP.NET attribute routes) ----------

        private void EmitEndpoints(Compiled c)
        {
            string? Resolve(ExpressionSyntax e) =>
                c.Compilation.GetSemanticModel(e.SyntaxTree).GetConstantValue(e) is { HasValue: true, Value: string text } ? text : null;

            foreach (var type in AllSourceTypes(c.Compilation.Assembly.GlobalNamespace))
            {
                _ct.ThrowIfCancellationRequested();
                if (type is not { TypeKind: TypeKind.Class, IsAbstract: false, DeclaredAccessibility: Accessibility.Public, ContainingType: null, Arity: 0 }) continue;
                var classAttributes = AttributesOf(type).ToList();
                if (!EndpointRoutes.IsController(type.Name, classAttributes)) continue;
                var classRoutes = EndpointRoutes.ClassTemplates(classAttributes, Resolve);
                if (classRoutes.Unresolved is { } badClassRoute)
                {
                    ReportNonLiteral(badClassRoute);
                    continue;
                }
                var classTemplates = classRoutes.Templates;
                foreach (var method in type.GetMembers().OfType<IMethodSymbol>())
                {
                    if (method is not { MethodKind: MethodKind.Ordinary, DeclaredAccessibility: Accessibility.Public, IsStatic: false } || !IsDeclared(method)) continue;
                    var attributes = AttributesOf(method).ToList();
                    if (attributes.Any(a => EndpointRoutes.AttributeName(a) == "NonAction")) continue;
                    var from = SymbolIds.Member(c.Project.Name, method);
                    foreach (var route in EndpointRoutes.ActionRoutes(type.Name, method.Name, classTemplates, attributes, Resolve))
                        EmitEndpoint(c.Project, from, route);
                }
            }
            EmitMinimalEndpoints(c);
        }

        private static IEnumerable<AttributeSyntax> AttributesOf(ISymbol symbol) =>
            symbol.DeclaringSyntaxReferences
                .OrderBy(r => r.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(r => r.Span.Start)
                .Select(r => r.GetSyntax())
                .SelectMany(n => n switch
                {
                    BaseTypeDeclarationSyntax t => t.AttributeLists,
                    MethodDeclarationSyntax m => m.AttributeLists,
                    _ => [],
                })
                .SelectMany(l => l.Attributes);

        private void ReportNonLiteral(AttributeSyntax attribute) =>
            _diagnostics.Add(new Diagnostic(Resources.RouteNonLiteralCode, string.Format(Resources.RouteNonLiteralMessage, attribute.Name), SpanOf(attribute), _owner.Id));

        private void EmitEndpoint(ProjectInfo project, string from, ActionRoute route)
        {
            if (route.Template is null)
            {
                ReportNonLiteral(route.Attribute);
                return;
            }
            EmitEndpointCore(project, from, route.Method, route.Template, route.Attribute, Confidence.Exact,
                new Dictionary<string, string> { [Facet.HttpTemplate] = route.Template });
        }

        private void EmitEndpointCore(ProjectInfo project, string? from, string verb, string template, SyntaxNode spanNode, Confidence confidence, Dictionary<string, string> edgeFacets)
        {
            var path = HttpPaths.Normalize(template);
            if (!path.StartsWith('/') || template.Contains('\\') || HasLoneSurrogate(template))
            {
                _diagnostics.Add(new Diagnostic(Resources.RouteInvalidCode, string.Format(Resources.RouteInvalidMessage, ReplaceLoneSurrogates(template)), SpanOf(spanNode), _owner.Id));
                return;
            }
            var method = EndpointRoutes.FacetMethod(verb);
            var name = method + " " + path;
            var id = SymbolId.Create("endpoint", "", name);
            var facets = new Dictionary<string, string> { [Facet.HttpMethod] = method, [Facet.HttpPath] = path };
            if (project.Kind == ProjectKinds.Test) facets[CoreFacets.Test] = "true";
            if (IsGeneratedPath(spanNode.SyntaxTree.FilePath)) facets[CoreFacets.Generated] = "true";
            AddNode(new Node(id, NodeKinds.Endpoint, name, null, _owner.Id, _owner.Version, facets));
            if (from is not null && _nodes.ContainsKey(from))
                AddEdge(from, id, EdgeKinds.Exposes, SpanOf(spanNode), confidence, edgeFacets);
        }

        private static readonly Dictionary<string, string> MinimalVerbs = new(StringComparer.Ordinal)
        {
            ["MapGet"] = "GET", ["MapPost"] = "POST", ["MapPut"] = "PUT", ["MapDelete"] = "DELETE", ["MapPatch"] = "PATCH",
        };

        /// <summary>Minimal API registrations: <c>app.MapPost("path", Handler)</c> gives an endpoint node plus an
        /// exposes edge from the handler. Name-based like attribute routing; the path must be a string constant.
        /// A same-file <c>MapGroup("prefix")</c> variable joins its prefix to the path.</summary>
        private void EmitMinimalEndpoints(Compiled c)
        {
            string? ConstantString(SemanticModel model, ExpressionSyntax e) =>
                model.GetConstantValue(e, _ct) is { HasValue: true, Value: string text } ? text : null;

            ArgumentSyntax? PickArg(SeparatedSyntaxList<ArgumentSyntax> arguments, int positionalIndex, string name)
            {
                foreach (var a in arguments)
                    if (a.NameColon?.Name.Identifier.Text == name) return a;
                var positional = arguments.Where(a => a.NameColon is null).ToList();
                return positionalIndex < positional.Count ? positional[positionalIndex] : null;
            }

            string? ResolveNodeId(IMethodSymbol symbol)
            {
                var projectNames = new List<string> { c.Project.Name };
                projectNames.AddRange(_projectNames.Where(n => n != c.Project.Name).Order(StringComparer.Ordinal));
                foreach (var projectName in projectNames)
                {
                    if (SymbolIds.LocalFunction(projectName, symbol) is { } localId && _nodes.ContainsKey(localId))
                        return localId;
                    var memberId = SymbolIds.Member(projectName, symbol);
                    if (_nodes.ContainsKey(memberId)) return memberId;
                }
                return null;
            }

            foreach (var tree in c.Trees)
            {
                _ct.ThrowIfCancellationRequested();
                var model = c.Compilation.GetSemanticModel(tree);
                var root = tree.GetRoot(_ct);

                var groups = new Dictionary<ISymbol, string>(SymbolEqualityComparer.Default);
                foreach (var declarator in root.DescendantNodes().OfType<VariableDeclaratorSyntax>())
                {
                    _ct.ThrowIfCancellationRequested();
                    if (declarator.Initializer?.Value is InvocationExpressionSyntax groupCall
                        && groupCall.Expression is MemberAccessExpressionSyntax groupAccess
                        && groupAccess.Name.Identifier.Text == "MapGroup"
                        && groupCall.ArgumentList.Arguments.Count > 0
                        && ConstantString(model, groupCall.ArgumentList.Arguments[0].Expression) is { } prefix
                        && model.GetDeclaredSymbol(declarator, _ct) is { } local)
                        groups[local] = prefix;
                }

                foreach (var invocation in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
                {
                    _ct.ThrowIfCancellationRequested();
                    if (invocation.Expression is not MemberAccessExpressionSyntax access
                        || !MinimalVerbs.TryGetValue(access.Name.Identifier.Text, out var verb)) continue;
                    var arguments = invocation.ArgumentList.Arguments;
                    var pathArgument = PickArg(arguments, 0, "pattern");
                    var handlerArgument = PickArg(arguments, 1, "handler");
                    if (pathArgument is null || handlerArgument is null) continue;
                    if (ConstantString(model, pathArgument.Expression) is not { } rawPath)
                    {
                        _diagnostics.Add(new Diagnostic(Resources.RouteNonLiteralCode,
                            string.Format(Resources.RouteNonLiteralMapMessage, access.Name.Identifier.Text), SpanOf(invocation), _owner.Id));
                        continue;
                    }
                    var receiverSymbol = access.Expression is IdentifierNameSyntax receiver
                        ? model.GetSymbolInfo(receiver, _ct).Symbol
                        : null;
                    var template = receiverSymbol is not null && groups.TryGetValue(receiverSymbol, out var prefix)
                        ? prefix.TrimEnd('/') + "/" + rawPath.TrimStart('/')
                        : rawPath;

                    string? from = null;
                    var confidence = Confidence.Exact;
                    var edgeFacets = new Dictionary<string, string> { [Facet.HttpTemplate] = template };
                    var handlerExpression = handlerArgument.Expression;
                    while (handlerExpression is ParenthesizedExpressionSyntax paren) handlerExpression = paren.Expression;
                    var handlerSymbol = model.GetSymbolInfo(handlerExpression, _ct).Symbol as IMethodSymbol;
                    if (handlerSymbol is null || handlerSymbol.MethodKind == MethodKind.AnonymousFunction)
                    {
                        var group = model.GetMemberGroup(handlerExpression, _ct).OfType<IMethodSymbol>()
                            .Where(m => IsDeclared(m)).ToList();
                        if (group.Count == 1) handlerSymbol = group[0];
                    }
                    var enclosingMethod = invocation.Ancestors().OfType<MethodDeclarationSyntax>().FirstOrDefault() is { } methodDecl
                        ? model.GetDeclaredSymbol(methodDecl, _ct) as IMethodSymbol
                        : model.GetEnclosingSymbol(invocation.Span.Start, _ct) as IMethodSymbol;
                    var viaNameFallback = false;
                    if (handlerSymbol is null || handlerSymbol.MethodKind == MethodKind.AnonymousFunction || !IsDeclared(handlerSymbol))
                    {
                        // A method group against an unbound receiver gives no symbol: fall back to the unique
                        // declared overload of that name on the enclosing type. The edge stays Heuristic.
                        var handlerName = handlerExpression switch
                        {
                            IdentifierNameSyntax id => id.Identifier.Text,
                            MemberAccessExpressionSyntax ma => ma.Name.Identifier.Text,
                            _ => null,
                        };
                        var candidates = handlerName is null || enclosingMethod?.ContainingType is null
                            ? []
                            : enclosingMethod.ContainingType.GetMembers(handlerName).OfType<IMethodSymbol>()
                                .Where(m => IsDeclared(m) && m.MethodKind == MethodKind.Ordinary).ToList();
                        handlerSymbol = candidates.Count == 1 ? candidates[0] : null;
                        viaNameFallback = handlerSymbol is not null;
                    }
                    if (handlerSymbol is { } resolved && IsDeclared(resolved))
                    {
                        from = ResolveNodeId(resolved);
                        if (viaNameFallback && from is not null)
                        {
                            confidence = Confidence.Heuristic;
                            edgeFacets[Facet.HttpHandler] = "name-fallback";
                        }
                    }
                    if (from is null && enclosingMethod is { } enclosing && IsDeclared(enclosing))
                    {
                        from = ResolveNodeId(enclosing);
                        if (from is not null)
                        {
                            if (handlerExpression is AnonymousFunctionExpressionSyntax)
                            {
                                edgeFacets[Facet.HttpHandler] = "lambda";
                            }
                            else
                            {
                                confidence = Confidence.Heuristic;
                                edgeFacets[Facet.HttpHandler] = "unresolved";
                            }
                        }
                    }
                    EmitEndpointCore(c.Project, from, verb, template, invocation, confidence, edgeFacets);
                }
            }
        }

        private static bool HasLoneSurrogate(string text) => ReplaceLoneSurrogates(text) != text;

        /// <summary>Invalid UTF-16 (a surrogate without its pair) cannot be written; each one becomes U+FFFD.</summary>
        private static string ReplaceLoneSurrogates(string text)
        {
            var chars = text.ToCharArray();
            for (var i = 0; i < chars.Length; i++)
            {
                if (char.IsHighSurrogate(chars[i]) && i + 1 < chars.Length && char.IsLowSurrogate(chars[i + 1])) i++;
                else if (char.IsSurrogate(chars[i])) chars[i] = '\uFFFD';
            }
            return new string(chars);
        }

        /// <summary>Two different symbols with one ID: keep the node added first (emission is in sorted order) and report the other.</summary>
        private bool TryAddDeclared(Node node)
        {
            if (_nodes.TryAdd(node.Id, node)) return true;
            _diagnostics.Add(new Diagnostic(Resources.IdCollisionCode, string.Format(Resources.IdCollisionMessage, node.Id), node.Span, _owner.Id));
            return false;
        }

        private static SyntaxReference? FirstReference(ISymbol symbol) =>
            symbol.DeclaringSyntaxReferences
                .OrderBy(r => r.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(r => r.Span.Start)
                .FirstOrDefault();

        private void EmitBaseTypes(INamedTypeSymbol type, string id, SourceSpan? span)
        {
            if (type.TypeKind == TypeKind.Class && type.BaseType is { SpecialType: not SpecialType.System_Object } baseType)
                EmitTypeEdge(type, id, span, baseType, EdgeKinds.Inherits);
            foreach (var iface in type.Interfaces.OrderBy(i => i.ToDisplayString(ExternalFormat), StringComparer.Ordinal))
                EmitTypeEdge(type, id, span, iface, type.TypeKind == TypeKind.Interface ? EdgeKinds.Inherits : EdgeKinds.Implements);
        }

        private void EmitTypeEdge(INamedTypeSymbol type, string id, SourceSpan? span, INamedTypeSymbol target, string kind)
        {
            if (target.TypeKind == TypeKind.Error)
            {
                var name = target.ToDisplayString(ExternalFormat);
                AddEdge(id, AddExternal(name), kind, span, Confidence.Unresolved);
                _diagnostics.Add(new Diagnostic(Resources.UnresolvedBaseCode, string.Format(Resources.UnresolvedBaseMessage, name, type.Name), span, _owner.Id));
            }
            else if (TryProjectOf(target.OriginalDefinition, out var project))
                AddEdge(id, SymbolIds.Type(project, target.OriginalDefinition), kind, span, Confidence.Exact);
            else
                AddEdge(id, AddExternal(target.OriginalDefinition.ToDisplayString(ExternalFormat)), kind, span, Confidence.Exact);
        }

        // ---------- dispatch index (class hierarchy analysis) ----------

        private void IndexDispatch(Compiled c)
        {
            foreach (var type in AllSourceTypes(c.Compilation.Assembly.GlobalNamespace))
            {
                _ct.ThrowIfCancellationRequested();
                foreach (var m in type.GetMembers().OfType<IMethodSymbol>().Where(IsDeclared))
                {
                    if (!m.IsOverride) continue;
                    var impl = MethodId(m);
                    for (var b = m.OverriddenMethod; b is not null; b = b.OverriddenMethod)
                        AddImplementer(MethodId(b), impl);
                }
                if (type.TypeKind == TypeKind.Interface) continue;
                foreach (var iface in type.AllInterfaces)
                {
                    foreach (var member in iface.GetMembers().OfType<IMethodSymbol>().Where(m => m.MethodKind == MethodKind.Ordinary))
                    {
                        if (type.FindImplementationForInterfaceMember(member) is IMethodSymbol impl && TryProjectOf(impl, out _) && HasNode(impl))
                            AddImplementer(MethodId(member), MethodId(impl));
                    }
                }
            }
        }

        private void AddImplementer(string declared, string implementer)
        {
            if (declared == implementer) return;
            if (!_implementers.TryGetValue(declared, out var set)) _implementers[declared] = set = new SortedSet<string>(StringComparer.Ordinal);
            set.Add(implementer);
        }

        private static IEnumerable<INamedTypeSymbol> AllSourceTypes(INamespaceSymbol ns)
        {
            foreach (var child in ns.GetNamespaceMembers().OrderBy(n => n.Name, StringComparer.Ordinal))
                foreach (var t in AllSourceTypes(child)) yield return t;
            foreach (var t in ns.GetTypeMembers().OrderBy(t => t.Name, StringComparer.Ordinal).ThenBy(t => t.Arity))
                foreach (var n in WithNested(t)) yield return n;
        }

        private static IEnumerable<INamedTypeSymbol> WithNested(INamedTypeSymbol t)
        {
            if (!IsDeclared(t)) yield break;
            yield return t;
            foreach (var n in t.GetTypeMembers().OrderBy(x => x.Name, StringComparer.Ordinal).ThenBy(x => x.Arity))
                foreach (var x in WithNested(n)) yield return x;
        }

        // ---------- calls ----------

        private void EmitCalls(Compiled c)
        {
            foreach (var tree in c.Trees)
            {
                _ct.ThrowIfCancellationRequested();
                try { EmitCalls(c, tree); }
                catch (InsufficientExecutionStackException)
                {
                    _diagnostics.Add(new Diagnostic(Resources.StackDepthCode, string.Format(Resources.StackDepthFileMessage, tree.FilePath), null, _owner.Id));
                }
            }
        }

        private void EmitCalls(Compiled c, SyntaxTree tree)
        {
            _owner._probe?.Invoke("bind", tree.FilePath);
            _callerCache.Clear();
            var model = c.Compilation.GetSemanticModel(tree);
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<InvocationExpressionSyntax>())
            {
                _ct.ThrowIfCancellationRequested();
                if (IsNameOf(call, model)) continue;
                var caller = CallerOf(call, model, c.Project);
                var span = SpanOf(call);
                var info = model.GetSymbolInfo(call, _ct);
                if (info.Symbol is IMethodSymbol method)
                {
                    if (method.MethodKind == MethodKind.AnonymousFunction) continue;
                    if (method.MethodKind == MethodKind.LocalFunction)
                    {
                        if (SymbolIds.LocalFunction(c.Project.Name, method.OriginalDefinition) is { } localId)
                            AddEdge(caller, localId, EdgeKinds.Calls, span, Confidence.Exact);
                        continue;
                    }
                    EmitResolvedCall(caller, method, span, IsBaseCall(call));
                }
                else
                {
                    var name = SyntaxName(call.Expression);
                    AddEdge(caller, AddExternal(name), EdgeKinds.Calls, span, Confidence.Unresolved);
                    _diagnostics.Add(new Diagnostic(Resources.UnresolvedCallCode, string.Format(Resources.UnresolvedCallMessage, name), span, _owner.Id));
                }
            }
        }

        private static bool IsNameOf(InvocationExpressionSyntax call, SemanticModel model) =>
            call.Expression is IdentifierNameSyntax { Identifier.Text: "nameof" } && model.GetConstantValue(call).HasValue;

        /// <summary>A <c>base.M()</c> call runs the base method itself: it is never dispatched to an override.</summary>
        private static bool IsBaseCall(InvocationExpressionSyntax call) =>
            call.Expression is MemberAccessExpressionSyntax { Expression: BaseExpressionSyntax };

        private void EmitResolvedCall(string caller, IMethodSymbol bound, SourceSpan span, bool isBaseCall)
        {
            var method = (bound.ReducedFrom ?? bound).OriginalDefinition;
            var targetId = MethodId(method);
            AddEdge(caller, targetId, EdgeKinds.Calls, span, Confidence.Exact);

            if (isBaseCall) return;
            var viaInterface = method.ContainingType.TypeKind == TypeKind.Interface;
            if (!(viaInterface || method.IsVirtual || method.IsAbstract || method.IsOverride)) return;
            if (!_implementers.TryGetValue(targetId, out var implementers)) return;
            var facets = new Dictionary<string, string> { [Facet.Dispatch] = viaInterface ? "interface" : "virtual" };
            foreach (var impl in implementers)
                AddEdge(caller, impl, EdgeKinds.Calls, span, Confidence.Heuristic, facets);
        }

        private string MethodId(IMethodSymbol method)
        {
            var original = method.OriginalDefinition;
            return TryProjectOf(original, out var project) && HasNode(original)
                ? SymbolIds.Member(project, original)
                : AddExternal(original.ContainingType.ToDisplayString(ExternalFormat) + "." + original.Name);
        }

        /// <summary>Caller of a call, found by walking up the syntax. Results are cached per node so a long chain of calls stays linear.</summary>
        private string CallerOf(SyntaxNode node, SemanticModel model, ProjectInfo project)
        {
            var path = new List<SyntaxNode>();
            string? result = null;
            for (var a = node.Parent; a is not null; a = a.Parent)
            {
                if (_callerCache.TryGetValue(a, out var cached)) { result = cached; break; }
                path.Add(a);
                result = MatchCaller(a, model, project);
                if (result is not null) break;
            }
            result ??= SymbolIds.Project(project.Path);
            foreach (var visited in path) _callerCache[visited] = result;
            _callerCache[node] = result;
            return result;
        }

        private readonly Dictionary<SyntaxNode, string> _callerCache = [];

        private string? MatchCaller(SyntaxNode a, SemanticModel model, ProjectInfo project)
        {
            switch (a)
            {
                case GlobalStatementSyntax:
                    return SymbolIds.EntryMethod(project.Name);
                case MethodDeclarationSyntax or ConstructorDeclarationSyntax or DestructorDeclarationSyntax
                    or OperatorDeclarationSyntax or ConversionOperatorDeclarationSyntax or PropertyDeclarationSyntax or IndexerDeclarationSyntax:
                    if (model.GetDeclaredSymbol(a) is { } member && TryProjectOf(member, out var memberProject))
                        return SymbolIds.Member(memberProject, member);
                    break;
                case VariableDeclaratorSyntax { Parent.Parent: FieldDeclarationSyntax }:
                    if (model.GetDeclaredSymbol(a) is IFieldSymbol field && TryProjectOf(field, out var fieldProject))
                        return SymbolIds.Member(fieldProject, field);
                    break;
                case BaseTypeDeclarationSyntax:
                    if (model.GetDeclaredSymbol(a) is INamedTypeSymbol { IsExtension: false } type && TryProjectOf(type, out var typeProject))
                        return SymbolIds.Type(typeProject, type);
                    break;
            }
            return null;
        }

        private const int MaxSyntaxNameChars = 4096;

        /// <summary>Name of an unbound call from its syntax: a dotted name as written, else the last identifier.</summary>
        private static string SyntaxName(ExpressionSyntax expression)
        {
            // A huge expression would make ToString quadratic over a chain of calls; its last name is enough.
            var text = expression.FullSpan.Length > MaxSyntaxNameChars ? "(" : Regex.Replace(expression.ToString(), @"\s+", "");
            if (!text.Contains('(') && !text.Contains('[')) return text;
            return expression switch
            {
                MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
                MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
                _ => text,
            };
        }

        // ---------- helpers ----------

        private bool TryProjectOf(ISymbol symbol, out string project)
        {
            project = "";
            var assembly = symbol.ContainingAssembly?.Name;
            if (assembly is null || !_projectNames.Contains(assembly) || !symbol.Locations.Any(l => l.IsInSource)) return false;
            project = assembly;
            return true;
        }

        private string AddExternal(string displayName)
        {
            var node = ExternalNodes.Create(displayName, _owner.Version);
            AddNode(node);
            return node.Id;
        }

        private void AddNode(Node node) => _nodes.TryAdd(node.Id, node);

        private void AddEdge(string from, string to, string kind, SourceSpan? span, Confidence confidence, IReadOnlyDictionary<string, string>? facets = null) =>
            _edges.Add(new Edge(from, to, kind, span, _owner.Id, confidence, facets ?? new Dictionary<string, string>()));

        private static SourceSpan SpanOf(SyntaxNode node)
        {
            var s = node.SyntaxTree.GetLineSpan(node.Span);
            return new SourceSpan(node.SyntaxTree.FilePath, s.StartLinePosition.Line + 1, s.StartLinePosition.Character + 1,
                s.EndLinePosition.Line + 1, s.EndLinePosition.Character + 1);
        }

        private static SourceSpan? FirstSpan(ISymbol symbol)
        {
            var first = symbol.DeclaringSyntaxReferences
                .OrderBy(r => r.SyntaxTree.FilePath, StringComparer.Ordinal).ThenBy(r => r.Span.Start)
                .FirstOrDefault();
            return first is null ? null : SpanOf(first.GetSyntax());
        }
    }
}

/// <summary>Repo-relative path helpers: '/' separators, '..' resolved.</summary>
internal static class Paths
{
    public static string Normalize(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == ".." && parts.Count > 0 && parts[^1] != "..") parts.RemoveAt(parts.Count - 1);
            else parts.Add(part);
        }
        return string.Join('/', parts);
    }

    public static string DirectoryOf(string path)
    {
        var i = path.LastIndexOf('/');
        return i < 0 ? "" : path[..i];
    }

    /// <summary>True when a normalized relative path climbs above the root.</summary>
    public static bool LeavesRoot(string normalized) => normalized == ".." || normalized.StartsWith("../", StringComparison.Ordinal);

    public static string Combine(string directory, string relative) => directory.Length == 0 ? relative : directory + "/" + relative;
}
