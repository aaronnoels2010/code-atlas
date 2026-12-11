namespace CodeAtlas.Analyzers.CSharp;

/// <summary>
/// The time and size limits of one analysis. Tests pass smaller values through the internal constructors of the analyzers;
/// production code always uses <see cref="Default"/>.
/// </summary>
/// <param name="ParseBudget">Longest time one file may take to parse. A file over budget is skipped.</param>
/// <param name="BindBudget">Longest time one project may take to bind (all emit phases together). A project over budget keeps what it emitted.</param>
/// <param name="MaxAbandonedParses">Parses allowed to run past the budget and be abandoned in one Analyze call. After that, files are skipped without a parse.</param>
/// <param name="MaxDirectiveLines">Most #if, #elif, #else and #endif directives accepted in one file.</param>
/// <param name="MaxRawStringLines">Most lines accepted in one raw string literal.</param>
internal sealed record GuardLimits(
    TimeSpan ParseBudget,
    TimeSpan BindBudget,
    int MaxAbandonedParses,
    int MaxDirectiveLines,
    int MaxRawStringLines)
{
    public static GuardLimits Default { get; } = new(TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(60), 8, RoslynGuard.MaxDirectiveLines, RoslynGuard.MaxRawStringLines);
}
