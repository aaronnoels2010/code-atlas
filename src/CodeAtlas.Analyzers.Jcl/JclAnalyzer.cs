using System.Text;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Jcl;

/// <summary>
/// Tolerant fixed-format JCL reader: jobs, steps, EXEC targets, DD datasets and PROC blocks.
/// Source text never makes it throw; a per-file failure gives one diagnostic.
/// </summary>
public sealed class JclAnalyzer : IAnalyzer
{
    /// <summary>Files larger than this are skipped with a diagnostic.</summary>
    internal const long MaxFileBytes = 1024 * 1024;

    public string Id => "jcl";
    public string Version => "0.1.0";

    public bool CanAnalyze(WorkOrder order) => order.Files.Any(f => f.Language == "jcl");

    public GraphFragment Analyze(WorkOrder order, CancellationToken cancellationToken = default)
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        var diagnostics = new List<Diagnostic>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        var files = order.Files
            .Where(f => f.Language == "jcl")
            .OrderBy(f => f.Path, StringComparer.Ordinal);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!seen.Add(file.Path)) continue;
            try { Process(order, file.Path, nodes, edges, diagnostics, cancellationToken); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                diagnostics.Add(new Diagnostic(JclTexts.ReadFailedCode, string.Format(JclTexts.ReadFailedMessage, file.Path), null, Id));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                diagnostics.Add(new Diagnostic(JclTexts.ParseFailedCode, string.Format(JclTexts.ParseFailedMessage, file.Path, ex.GetType().Name), null, Id));
            }
        }
        return new GraphFragment(nodes, edges, diagnostics);
    }

    private void Process(WorkOrder order, string path, List<Node> nodes, List<Edge> edges, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        var full = order.ResolvePath(path);
        if (new FileInfo(full).Length > MaxFileBytes)
        {
            diagnostics.Add(new Diagnostic(JclTexts.FileTooLargeCode, string.Format(JclTexts.FileTooLargeMessage, path, MaxFileBytes), null, Id));
            return;
        }
        var text = File.ReadAllText(full);
        var (fileNodes, fileEdges) = ParseFile(path, text, cancellationToken);
        nodes.AddRange(fileNodes);
        edges.AddRange(fileEdges);
    }

    private (List<Node> Nodes, List<Edge> Edges) ParseFile(string path, string text, CancellationToken cancellationToken)
    {
        var nodes = new List<Node>();
        var edges = new List<Edge>();
        var fileId = "file::" + path;
        var stemSeg = SegOr(Path.GetFileNameWithoutExtension(path), "FILE", keepDots: false);
        var usedIds = new HashSet<string>(StringComparer.Ordinal) { fileId };
        var lastSuffix = new Dictionary<string, int>(StringComparer.Ordinal);
        var externals = new Dictionary<string, Node>(StringComparer.Ordinal);
        var procByName = new Dictionary<string, string>(StringComparer.Ordinal);
        var pendingProcCalls = new List<(string StepId, string ProcSeg, SourceSpan Span)>();
        var unlabeledByParent = new Dictionary<string, int>(StringComparer.Ordinal);

        nodes.Add(new Node(fileId, NodeKinds.File, Path.GetFileName(path), null, Id, Version,
            new Dictionary<string, string> { ["core.language"] = "jcl" }));

        string Unique(string baseId)
        {
            if (usedIds.Add(baseId)) return baseId;
            // Start after the last suffix used for this base id, so many duplicates stay linear.
            // The usedIds probe still skips a literal id that ends in the same suffix.
            var n = lastSuffix.GetValueOrDefault(baseId, 1) + 1;
            while (true)
            {
                var candidate = baseId + "#" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                lastSuffix[baseId] = n;
                if (usedIds.Add(candidate)) return candidate;
                n++;
            }
        }

        void External(string extId, string name)
        {
            if (externals.ContainsKey(extId)) return;
            var node = new Node(extId, NodeKinds.External, name, null, Id, Version, new Dictionary<string, string>());
            externals[extId] = node;
            nodes.Add(node);
        }

        void Contains(string from, string to) =>
            edges.Add(new Edge(from, to, EdgeKinds.Contains, null, Id, Confidence.Exact, new Dictionary<string, string>()));

        var physical = text.Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Select(line => line.Length > 72 ? line[..72] : line)
            .ToArray();

        string? currentJobId = null, currentJobSeg = null;
        string? currentProcId = null, currentProcSeg = null, currentStepId = null;
        var procGenerated = 0;
        var inStream = false;

        for (var i = 0; i < physical.Length; i++)
        {
            if ((i & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            var content = physical[i];
            if (inStream)
            {
                if (!content.StartsWith("//", StringComparison.Ordinal)) continue;
                inStream = false;
            }
            if (!content.StartsWith("//", StringComparison.Ordinal)) continue;

            var startLine = i + 1;
            var logical = content;
            var endLine = startLine;
            var lastContent = content;
            while (logical.TrimEnd().EndsWith(",", StringComparison.Ordinal))
            {
                var next = i + 1;
                if (next >= physical.Length || !IsContinuation(physical[next])) break;
                i = next;
                endLine = i + 1;
                lastContent = physical[i];
                logical = logical.TrimEnd() + physical[i][2..].TrimStart();
            }
            var span = SpanFor(path, startLine, endLine, lastContent);

            var afterSlashes = logical[2..];
            if (afterSlashes.Length == 0 || afterSlashes[0] == '*' || afterSlashes.Trim().Length == 0) continue;
            string name, statement;
            if (char.IsWhiteSpace(afterSlashes[0]))
            {
                name = "";
                statement = afterSlashes.TrimStart();
            }
            else
            {
                var split = FirstWhitespace(afterSlashes);
                if (split < 0) { name = afterSlashes; statement = ""; }
                else { name = afterSlashes[..split]; statement = afterSlashes[(split + 1)..].TrimStart(); }
            }
            if (statement.Length == 0) continue;
            var opEnd = FirstWhitespace(statement);
            var operation = (opEnd < 0 ? statement : statement[..opEnd]).ToUpperInvariant();
            var paramsText = CutComment(opEnd < 0 ? "" : statement[(opEnd + 1)..].TrimStart());

            var (keyed, bare) = SplitParams(paramsText);

            switch (operation)
            {
                case "JOB":
                {
                    var seg = SegOr(name.Length > 0 ? name : Path.GetFileNameWithoutExtension(path), "JOB", keepDots: false);
                    var jobId = Unique($"jcl::{path}#{seg}");
                    nodes.Add(new Node(jobId, NodeKinds.Callable, seg, span, Id, Version,
                        new Dictionary<string, string> { ["jcl.kind"] = "job" }));
                    Contains(fileId, jobId);
                    currentJobId = jobId;
                    currentJobSeg = seg;
                    currentProcId = null;
                    currentProcSeg = null;
                    currentStepId = null;
                    break;
                }
                case "PROC":
                {
                    string seg;
                    if (name.Length > 0) seg = SegOr(name, "PROC", keepDots: false);
                    else if (bare.Count > 0 && SegOr(bare[0], "", keepDots: false).Length > 0) seg = SegOr(bare[0], "PROC", keepDots: false);
                    else seg = "PROC" + (++procGenerated).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    var procId = Unique($"jcl::{path}#{seg}");
                    nodes.Add(new Node(procId, NodeKinds.Callable, seg, span, Id, Version,
                        new Dictionary<string, string> { ["jcl.kind"] = "proc" }));
                    Contains(fileId, procId);
                    procByName.TryAdd(seg, procId);
                    currentProcId = procId;
                    currentProcSeg = seg;
                    currentStepId = null;
                    break;
                }
                case "PEND":
                    currentProcId = null;
                    currentProcSeg = null;
                    currentStepId = null;
                    break;
                case "EXEC":
                {
                    string parentId, parentSeg;
                    if (currentProcId is not null) { parentId = currentProcId; parentSeg = currentProcSeg!; }
                    else if (currentJobId is not null) { parentId = currentJobId; parentSeg = currentJobSeg!; }
                    else { parentId = fileId; parentSeg = stemSeg; }

                    var seg = name.Length > 0 ? SegOr(name, "", keepDots: false) : "";
                    if (seg.Length == 0)
                    {
                        var n = unlabeledByParent.GetValueOrDefault(parentId) + 1;
                        unlabeledByParent[parentId] = n;
                        seg = "STEP" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    }
                    var stepId = Unique($"jcl::{path}#{parentSeg}/{seg}");

                    var pgm = FirstValue(keyed, "PGM");
                    var proc = FirstValue(keyed, "PROC");
                    string? targetKind = null, targetSeg = null;
                    if (pgm is not null && Sanitize(Clean(pgm), keepDots: true).Trim('_').Length > 0)
                    {
                        targetKind = "program";
                        targetSeg = Sanitize(Clean(pgm), keepDots: true);
                    }
                    else if (proc is not null && Sanitize(Clean(proc), keepDots: true).Trim('_').Length > 0)
                    {
                        targetKind = "proc";
                        targetSeg = Sanitize(Clean(proc), keepDots: true);
                    }
                    else if (bare.Count > 0 && bare[0] != "*")
                    {
                        var bareSeg = Sanitize(Clean(bare[0]), keepDots: true);
                        if (bareSeg.Trim('_').Length > 0) { targetKind = "proc"; targetSeg = bareSeg; }
                    }

                    var facets = new Dictionary<string, string> { ["jcl.kind"] = "step" };
                    if (targetKind == "program") facets["jcl.pgm"] = targetSeg!;
                    else if (targetKind == "proc") facets["jcl.proc"] = targetSeg!;
                    nodes.Add(new Node(stepId, NodeKinds.Callable, seg, span, Id, Version, facets));
                    Contains(parentId, stepId);
                    currentStepId = stepId;

                    if (targetKind == "program")
                    {
                        var extId = "ext::jcl:program:" + targetSeg;
                        External(extId, targetSeg!);
                        edges.Add(new Edge(stepId, extId, EdgeKinds.Calls, span, Id, Confidence.Exact, new Dictionary<string, string>()));
                    }
                    else if (targetKind == "proc")
                    {
                        pendingProcCalls.Add((stepId, targetSeg!, span));
                    }
                    break;
                }
                case "DD":
                {
                    var isInStream = bare.Any(b => b is "*" or "DATA")
                        || keyed.Any(kv => kv.Value == "*");
                    var dataset = FirstValue(keyed, "DSNAME") ?? FirstValue(keyed, "DSN");
                    if (dataset is not null && currentStepId is not null)
                    {
                        var cleaned = Clean(dataset);
                        if (!cleaned.StartsWith('*') && cleaned.Length > 0)
                        {
                            var seg = Sanitize(cleaned, keepDots: true);
                            if (seg.Trim('_').Length > 0)
                            {
                                var extId = "ext::jcl:dataset:" + seg;
                                External(extId, seg);
                                var facets = new Dictionary<string, string>();
                                if (name.Length > 0)
                                {
                                    var ddSeg = SegOr(name, "", keepDots: false);
                                    if (ddSeg.Length > 0) facets["jcl.dd"] = ddSeg;
                                }
                                edges.Add(new Edge(currentStepId, extId, EdgeKinds.References, span, Id, Confidence.Exact, facets));
                            }
                        }
                    }
                    if (isInStream) inStream = true;
                    break;
                }
                case "INCLUDE":
                {
                    var member = FirstValue(keyed, "MEMBER") ?? (bare.Count > 0 ? bare[0] : null);
                    if (member is not null)
                    {
                        var seg = Sanitize(Clean(member), keepDots: true);
                        if (seg.Trim('_').Length > 0)
                        {
                            var extId = "ext::jcl:member:" + seg;
                            External(extId, seg);
                            edges.Add(new Edge(fileId, extId, EdgeKinds.References, span, Id, Confidence.Exact, new Dictionary<string, string>()));
                        }
                    }
                    break;
                }
                case "JCLLIB":
                {
                    var order = FirstValue(keyed, "ORDER");
                    if (order is not null)
                    {
                        var value = Clean(order);
                        if (value.StartsWith('(') && value.EndsWith(')')) value = value[1..^1];
                        foreach (var part in value.Split(','))
                        {
                            var seg = Sanitize(Clean(part), keepDots: true);
                            if (seg.Trim('_').Length == 0) continue;
                            var extId = "ext::jcl:dataset:" + seg;
                            External(extId, seg);
                            edges.Add(new Edge(fileId, extId, EdgeKinds.References, span, Id, Confidence.Exact,
                                new Dictionary<string, string> { ["jcl.jcllib"] = "true" }));
                        }
                    }
                    break;
                }
                default:
                    break;
            }
        }

        foreach (var (stepId, procSeg, span) in pendingProcCalls)
        {
            string target;
            if (procByName.TryGetValue(procSeg, out var inFile))
            {
                target = inFile;
            }
            else
            {
                target = "ext::jcl:proc:" + procSeg;
                External(target, procSeg);
            }
            edges.Add(new Edge(stepId, target, EdgeKinds.Calls, span, Id, Confidence.Exact, new Dictionary<string, string>()));
        }

        return (nodes, edges);
    }

    private static bool IsContinuation(string content)
    {
        if (content.Length <= 2 || !content.StartsWith("//", StringComparison.Ordinal)) return false;
        if (content[2] == '*') return false;
        var nameField = content.Substring(2, Math.Min(8, content.Length - 2));
        if (nameField.Trim().Length != 0) return false;
        if (content.Length <= 10) return false;
        return content[10..].Trim().Length != 0;
    }

    private static int FirstWhitespace(string s)
    {
        for (var i = 0; i < s.Length; i++)
            if (char.IsWhiteSpace(s[i])) return i;
        return -1;
    }

    private static SourceSpan SpanFor(string path, int startLine, int endLine, string lastContent)
    {
        var endColumn = Math.Min(73, Math.Max(2, lastContent.TrimEnd().Length + 1));
        return new SourceSpan(path, startLine, 1, endLine, endColumn);
    }

    /// <summary>Upper-cases text and replaces every character outside [A-Z0-9_.-] with '_'. Dots become '_' when keepDots is false.</summary>
    internal static string Sanitize(string raw, bool keepDots)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw.ToUpperInvariant())
        {
            if (c is >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-') sb.Append(c);
            else if (c == '.' && keepDots) sb.Append('.');
            else sb.Append('_');
        }
        return sb.ToString();
    }

    private static string SegOr(string raw, string fallback, bool keepDots)
    {
        var seg = Sanitize(raw, keepDots);
        return seg.Trim('_').Length == 0 ? fallback : seg;
    }

    /// <summary>Trims a parameter value and removes one pair of surrounding quotes when both ends carry the same quote.</summary>
    private static string Clean(string raw)
    {
        var value = raw.Trim();
        if (value.Length >= 2 && value[0] == value[^1] && value[0] is '\'' or '"')
            value = value[1..^1].Trim();
        return value;
    }

    private static string? FirstValue(List<(string Key, string Value)> keyed, string key)
    {
        foreach (var (k, v) in keyed)
            if (k == key) return v;
        return null;
    }

    /// <summary>Cuts the parameter text at the first top-level blank. Blanks inside quotes or parentheses stay. The cut text is a comment field.</summary>
    private static string CutComment(string paramsText)
    {
        var depth = 0;
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < paramsText.Length; i++)
        {
            var c = paramsText[i];
            if (inSingle)
            {
                if (c == '\'' && i + 1 < paramsText.Length && paramsText[i + 1] == '\'') i++;
                else if (c == '\'') inSingle = false;
                continue;
            }
            if (inDouble)
            {
                if (c == '"' && i + 1 < paramsText.Length && paramsText[i + 1] == '"') i++;
                else if (c == '"') inDouble = false;
                continue;
            }
            switch (c)
            {
                case '\'': inSingle = true; break;
                case '"': inDouble = true; break;
                case '(': depth++; break;
                case ')': if (depth > 0) depth--; break;
                case ' ' or '\t' when depth == 0:
                    return paramsText[..i].TrimEnd();
            }
        }
        return paramsText;
    }

    /// <summary>Splits parameters on top-level commas. Parentheses and single or double quotes protect commas. Unterminated quotes or parens run to the end.</summary>
    private static (List<(string Key, string Value)> Keyed, List<string> Bare) SplitParams(string paramsText)
    {
        var keyed = new List<(string, string)>();
        var bare = new List<string>();
        var tokens = new List<string>();
        var current = new StringBuilder();
        var depth = 0;
        var inSingle = false;
        var inDouble = false;
        for (var i = 0; i < paramsText.Length; i++)
        {
            var c = paramsText[i];
            if (inSingle)
            {
                current.Append(c);
                if (c == '\'' && i + 1 < paramsText.Length && paramsText[i + 1] == '\'') { current.Append(paramsText[++i]); }
                else if (c == '\'') inSingle = false;
                continue;
            }
            if (inDouble)
            {
                current.Append(c);
                if (c == '"' && i + 1 < paramsText.Length && paramsText[i + 1] == '"') { current.Append(paramsText[++i]); }
                else if (c == '"') inDouble = false;
                continue;
            }
            switch (c)
            {
                case '\'': inSingle = true; current.Append(c); break;
                case '"': inDouble = true; current.Append(c); break;
                case '(': depth++; current.Append(c); break;
                case ')': if (depth > 0) depth--; current.Append(c); break;
                case ',' when depth == 0:
                    tokens.Add(current.ToString());
                    current.Clear();
                    break;
                default: current.Append(c); break;
            }
        }
        tokens.Add(current.ToString());

        foreach (var token in tokens)
        {
            var trimmed = token.Trim();
            if (trimmed.Length == 0) continue;
            var eq = trimmed.IndexOf('=');
            if (eq > 0)
                keyed.Add((trimmed[..eq].Trim().ToUpperInvariant(), trimmed[(eq + 1)..].Trim()));
            else
                bare.Add(trimmed.ToUpperInvariant());
        }
        return (keyed, bare);
    }
}
