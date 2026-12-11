namespace CodeAtlas.Core;

public enum Confidence { Exact, Heuristic, Unresolved }

public sealed record SourceSpan(string FilePath, int StartLine, int StartColumn, int EndLine, int EndColumn);

public static class NodeKinds
{
    public const string Repository = "repository", Project = "project", File = "file", Namespace = "namespace",
        Type = "type", Callable = "callable", Field = "field", Property = "property", External = "external",
        Endpoint = "endpoint", CallSite = "callsite";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Repository, Project, File, Namespace, Type, Callable, Field, Property, External, Endpoint, CallSite,
    };
}

public static class EdgeKinds
{
    public const string Contains = "contains", Declares = "declares", Inherits = "inherits", Implements = "implements",
        Calls = "calls", References = "references", DependsOn = "depends_on", CodeBehind = "code_behind",
        HandlesEvent = "handles_event", Exposes = "exposes", Consumes = "consumes";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Contains, Declares, Inherits, Implements, Calls, References, DependsOn, CodeBehind, HandlesEvent, Exposes, Consumes,
    };
}

/// <summary>Universal facet keys (schema ucg/1): each analyzer detects the patterns for its ecosystem; Core reads only the facets.</summary>
public static class CoreFacets
{
    public const string Test = "core.test";
    public const string Generated = "core.generated";
}

public sealed record Node(string Id, string Kind, string Name, SourceSpan? Span, string Extractor, string ExtractorVersion, IReadOnlyDictionary<string, string> Facets);

public sealed record Edge(string From, string To, string Kind, SourceSpan? Span, string Extractor, Confidence Confidence, IReadOnlyDictionary<string, string> Facets);

public sealed record Diagnostic(string Code, string Message, SourceSpan? Span, string Extractor);

public sealed record GraphFragment(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges, IReadOnlyList<Diagnostic> Diagnostics);

public static class SymbolId
{
    public static string Create(string scheme, string package, params string[] descriptors) =>
        $"{scheme}:{package}:{string.Join('/', descriptors)}";
}

public sealed class GraphConflictException(string message) : Exception(message);

public sealed class SnapshotCorruptException(string message, Exception? inner = null) : Exception(message, inner);
