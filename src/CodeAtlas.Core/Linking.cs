namespace CodeAtlas.Core;

public interface ILinker
{
    string Id { get; }
    string Version { get; }
    GraphFragment Link(Graph graph, CancellationToken cancellationToken = default);
}

public static class LinkerRunner
{
    /// <summary>
    /// Runs the linkers in order; each one sees the original graph plus the fragments of the earlier linkers.
    /// A linker node whose Id already exists with different content does not abort: the earlier node is kept and the Id is returned (once, sorted).
    /// </summary>
    public static (Graph Graph, IReadOnlyList<string> ConflictedIds) Run(Graph graph, IReadOnlyList<ILinker> linkers, CancellationToken cancellationToken = default)
    {
        var current = graph;
        var conflicted = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var linker in linkers)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fragment = linker.Link(current, cancellationToken);
            var builder = new GraphBuilder();
            builder.Add(new GraphFragment(current.Nodes, current.Edges, current.Diagnostics));
            builder.Add(fragment);
            var (next, ids) = builder.BuildLenient();
            conflicted.UnionWith(ids);
            current = next;
        }
        return (current, conflicted.ToList());
    }
}
