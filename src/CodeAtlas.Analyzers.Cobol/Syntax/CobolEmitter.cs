using CodeAtlas.Analyzers.Cobol.Model;
using CodeAtlas.Analyzers.Cobol.Support;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>
/// Emit: the node and edge table of contract section 4. Every string from source text goes through <see cref="CobolText"/> (ids through
/// <see cref="CobolIds"/>). Nodes and edges are counted by the budgets; the first refusal stops everything (partial answer, one diagnostic).
/// The result is sorted ordinal, has unique ids and no edge whose end is not a node.
/// </summary>
internal sealed class CobolEmitter(PhaseContext ctx, LinkedModel model)
{
    private const string Version = SyntaxTexts.ExtractorVersion;

    private readonly List<Node> _nodes = [];
    private readonly List<Edge> _edges = [];
    private readonly HashSet<string> _nodeIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _edgeKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _badFiles = new(StringComparer.Ordinal);
    private bool _stopped;

    public GraphFragment Run()
    {
        var steps = 0;
        var files = model.Files.OrderBy(f => f.Path, StringComparer.Ordinal).ToList();
        foreach (var file in files) { if (!Alive(ref steps)) break; FileNode(file.Path); }
        foreach (var file in files)
        {
            if (!Alive(ref steps)) break;
            if (_badFiles.Contains(file.Path)) continue;
            foreach (var program in file.Programs) { if (!Alive(ref steps)) break; EmitProgram(file.Path, program); }
        }
        foreach (var file in files) { if (!Alive(ref steps)) break; EmitCopies(file); }
        foreach (var r in model.Resolutions) { if (!Alive(ref steps)) break; EmitResolution(r); }

        var ids = _nodeIds;
        var edges = _edges.Where(e => ids.Contains(e.From) && ids.Contains(e.To)).ToList();
        return new GraphFragment(
            _nodes.OrderBy(n => n.Id, StringComparer.Ordinal).ToList(),
            edges.OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ThenBy(e => e.Kind, StringComparer.Ordinal)
                .ThenBy(e => SpanKey(e.Span), StringComparer.Ordinal).ThenBy(e => FacetKey(e.Facets), StringComparer.Ordinal).ToList(),
            []);
    }

    private bool Alive(ref int steps)
    {
        if (_stopped) return false;
        if ((++steps & 0xFFF) == 0)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            if (!ctx.Budgets.CheckResources()) { _stopped = true; return false; }
        }
        return true;
    }

    // ---------- adding

    private bool AddNode(string id, string kind, string name, SourceSpan? span, IReadOnlyDictionary<string, string> facets, bool idCut = false)
    {
        if (_stopped) return false;
        if (_nodeIds.Contains(id)) return false;
        var node = new Node(id, kind, CobolText.Name(name), CleanSpan(span), CobolTexts.Extractor, Version, facets);
        if (!ctx.Budgets.TryAddNode(node)) { _stopped = true; return false; }
        _nodeIds.Add(id);
        _nodes.Add(node);
        // A name that is only cleaned (bad character replaced, hash suffix) gives no diagnostic; a cut one does (one for each element).
        // The name is cut when its cleaned text is over MaxName; the id is cut when CobolText.Id said so (exact flag from CobolIds, not a length guess).
        if (CobolText.Clean(name).Length > CobolText.MaxName || idCut)
            ctx.Diagnostics.Add(CobolTexts.CodeElementDropped, string.Format(SyntaxTexts.NameOverCap, CobolText.MaxName, CobolText.MaxId), node.Span);
        return true;
    }

    private void AddEdge(string from, string to, string kind, SourceSpan? span, Confidence confidence, IReadOnlyDictionary<string, string> facets)
    {
        if (_stopped) return;
        var clean = CleanSpan(span);
        var key = string.Join('\n', from, to, kind, SpanKey(clean), FacetKey(facets), (int)confidence);
        if (_edgeKeys.Contains(key)) return;
        var edge = new Edge(from, to, kind, clean, CobolTexts.Extractor, confidence, facets);
        if (!ctx.Budgets.TryAddEdge(edge)) { _stopped = true; return; }
        _edgeKeys.Add(key);
        _edges.Add(edge);
    }

    private static SortedDictionary<string, string> Facets(params (string Key, string? Value)[] pairs)
    {
        var d = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in pairs) if (v is not null) d[k] = CobolText.Facet(v);
        return d;
    }

    private static string SpanKey(SourceSpan? s) => s is null ? "" : $"{s.FilePath}:{s.StartLine}:{s.StartColumn}:{s.EndLine}:{s.EndColumn}";

    private static string FacetKey(IReadOnlyDictionary<string, string> f) =>
        string.Join('\n', f.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + "=" + x.Value));

    /// <summary>The span with a cleaned path, or null when the path or the numbers cannot be represented.</summary>
    private static SourceSpan? CleanSpan(SourceSpan? s)
    {
        if (s is null) return null;
        var path = CobolText.Id(s.FilePath);
        if (!SchemaValidator.IsValidRepoPath(path)) return null;
        if (s.StartLine < 1 || s.StartColumn < 1 || s.EndLine < 1 || s.EndColumn < 1) return null;
        if (s.EndLine < s.StartLine || (s.EndLine == s.StartLine && s.EndColumn < s.StartColumn)) return null;
        return s with { FilePath = path };
    }

    // ---------- files

    private bool FileNode(string path)
    {
        var clean = CobolText.Id(path);
        if (!SchemaValidator.IsValidRepoPath(clean))
        {
            _badFiles.Add(path);
            ctx.Diagnostics.Add(CobolTexts.CodeElementDropped, SyntaxTexts.ElementDropped);
            return false;
        }
        AddNode(CobolIds.File(path, out var cut), NodeKinds.File, CobolIds.FileName(path), null, Facets(), cut);
        return true;
    }

    private void EmitCopies(ParsedFile file)
    {
        foreach (var copy in file.Copies)
        {
            if (copy.ResolvedPath is null || _badFiles.Contains(file.Path)) continue;
            if (!SchemaValidator.IsValidRepoPath(CobolText.Id(copy.ResolvedPath)) || !SchemaValidator.IsValidRepoPath(CobolText.Id(copy.FromPath))) continue;
            AddNode(CobolIds.File(copy.ResolvedPath, out var cutTo), NodeKinds.File, CobolIds.FileName(copy.ResolvedPath), null, Facets(), cutTo);
            AddNode(CobolIds.File(copy.FromPath, out var cutFrom), NodeKinds.File, CobolIds.FileName(copy.FromPath), null, Facets(), cutFrom);
            AddEdge(CobolIds.File(copy.FromPath), CobolIds.File(copy.ResolvedPath), EdgeKinds.DependsOn, copy.Span, Confidence.Exact, Facets(("cobol.copy", copy.Name)));
        }
    }

    // ---------- programs

    private void EmitProgram(string path, ProgramModel program)
    {
        var fileId = CobolIds.File(path);
        var programId = CobolIds.Program(path, program.Name, out var programCut);
        if (!AddNode(programId, NodeKinds.Callable, program.Name, program.Span, Facets(("cobol.kind", "program")), programCut)) return;
        AddEdge(fileId, programId, EdgeKinds.Contains, program.Span, Confidence.Exact, Facets());

        foreach (var para in program.Paragraphs) AddParagraph(path, program, null, programId, para);
        foreach (var section in program.Sections)
        {
            var sectionId = CobolIds.Section(path, program.Name, section.Name, out var sectionCut);
            if (!AddNode(sectionId, NodeKinds.Callable, section.Name, section.Span, Facets(("cobol.kind", "section")), sectionCut)) continue;
            AddEdge(programId, sectionId, EdgeKinds.Contains, section.Span, Confidence.Exact, Facets());
            foreach (var para in section.Paragraphs) AddParagraph(path, program, section.Name, sectionId, para);
        }
        EmitItems(programId, program.DataItems);
        foreach (var f in program.Files) EmitSelect(programId, f);
    }

    private void AddParagraph(string path, ProgramModel program, string? section, string parentId, ParagraphModel para)
    {
        var id = CobolIds.Paragraph(path, program.Name, section, para.Name, out var cut);
        if (!AddNode(id, NodeKinds.Callable, para.Name, para.Span, Facets(("cobol.kind", "paragraph")), cut)) return;
        AddEdge(parentId, id, EdgeKinds.Contains, para.Span, Confidence.Exact, Facets());
    }

    /// <summary>Data items, depth first in source order, with an explicit stack (no recursion).</summary>
    private void EmitItems(string programId, IReadOnlyList<DataItemModel> top)
    {
        var stack = new Stack<(IReadOnlyList<DataItemModel> List, int Index, string ParentId, Dictionary<string, int> Counts)>();
        stack.Push((top, 0, programId, new Dictionary<string, int>(StringComparer.Ordinal)));
        while (stack.Count > 0 && !_stopped)
        {
            var (list, index, parentId, counts) = stack.Pop();
            if (index >= list.Count) continue;
            stack.Push((list, index + 1, parentId, counts));
            var item = list[index];

            counts.TryGetValue(item.Name, out var seen);
            counts[item.Name] = ++seen;
            var part = item.Name == "FILLER" || seen > 1 ? $"{item.Name}#{seen}" : item.Name;
            var id = CobolIds.DataItem(parentId, part, out var idCut);
            var facets = Facets(("cobol.level", item.Level.ToString(System.Globalization.CultureInfo.InvariantCulture)), ("cobol.pic", item.Pic),
                ("cobol.usage", item.Usage), ("cobol.occurs", item.Occurs), ("cobol.redefines", item.Redefines), ("cobol.area", AreaName(item.Area)),
                ("cobol.copybook", item.Copybook));
            if (!AddNode(id, NodeKinds.Field, item.Name, item.Span, facets, idCut)) continue;
            AddEdge(parentId, id, EdgeKinds.Contains, item.Span, Confidence.Exact, Facets());
            if (item.Children.Count > 0) stack.Push((item.Children, 0, id, new Dictionary<string, int>(StringComparer.Ordinal)));
        }
    }

    private static string AreaName(DataArea area) => area switch
    {
        DataArea.WorkingStorage => "working-storage",
        DataArea.Linkage => "linkage",
        DataArea.File => "file",
        _ => "local-storage",
    };

    private void EmitSelect(string programId, FileControl f)
    {
        if (f.AssignName is null || string.IsNullOrWhiteSpace(CobolText.Clean(f.AssignName))) return;
        var target = CobolIds.ExternalFile(f.AssignName, out var targetCut);
        AddNode(target, NodeKinds.External, f.AssignName, null, Facets(), targetCut);
        AddEdge(programId, target, EdgeKinds.References, f.Span, Confidence.Exact,
            Facets(("cobol.select", f.LogicalName), ("cobol.organization", f.Organization), ("cobol.access", f.Access)));
    }

    // ---------- statements

    private void EmitResolution(Resolution r)
    {
        if (_badFiles.Contains(r.OwnerPath)) return;
        var programId = CobolIds.Program(r.OwnerPath, r.OwnerProgram);
        var from = r.OwnerParagraph is null ? programId : CobolIds.Paragraph(r.OwnerPath, r.OwnerProgram, r.OwnerSection, r.OwnerParagraph);

        switch (r.Statement)
        {
            case PerformStatement p:
                foreach (var to in r.TargetIds)
                    AddEdge(from, to, EdgeKinds.Calls, p.Span, r.Confidence, Facets(("cobol.perform", p.Form.ToString().ToLowerInvariant())));
                break;
            case GoToStatement g:
                foreach (var to in r.TargetIds)
                    AddEdge(from, to, EdgeKinds.References, g.Span, r.Confidence, Facets(("cobol.goto", "true")));
                break;
            case CallStatement c:
                External(r, c.Target);
                foreach (var to in r.TargetIds)
                    AddEdge(from, to, EdgeKinds.Calls, c.Span, r.Confidence, Facets(("cobol.call", c.Dynamic ? "dynamic" : "static")));
                break;
            case SqlStatement s:
                External(r, s.Table);
                foreach (var to in r.TargetIds)
                    AddEdge(from, to, EdgeKinds.References, s.Span, r.Confidence, Facets(("cobol.sql", s.Verb)));
                break;
            case CicsStatement x:
                External(r, x.Name);
                foreach (var to in r.TargetIds)
                {
                    if (x.Kind == "program") AddEdge(from, to, EdgeKinds.Calls, x.Span, r.Confidence, Facets(("cobol.call", x.Dynamic ? "dynamic" : "static")));
                    else if (x.Dynamic) AddEdge(from, to, EdgeKinds.References, x.Span, r.Confidence, Facets(("cobol.cics", x.Verb), ("cobol.cics.dynamic", "true")));
                    else AddEdge(from, to, EdgeKinds.References, x.Span, r.Confidence, Facets(("cobol.cics", x.Verb)));
                }
                break;
        }
    }

    /// <summary>Adds the external node of every <c>ext::</c> target of the resolution (the name comes from the statement).</summary>
    private void External(Resolution r, string name)
    {
        foreach (var id in r.TargetIds)
            if (id.StartsWith("ext::", StringComparison.Ordinal)) AddNode(id, NodeKinds.External, name, null, Facets(), CobolIds.ExternalIdCut(id, name));
    }
}
