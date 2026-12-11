using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Support;

/// <summary>What every phase receives: the work order, the settings, the shared diagnostics and budgets, and the cancellation token.</summary>
internal sealed class PhaseContext(WorkOrder order, CobolSettings settings, DiagnosticBag diagnostics, BudgetTracker budgets, CancellationToken cancellation)
{
    public WorkOrder Order { get; } = order;
    public CobolSettings Settings { get; } = settings;
    public DiagnosticBag Diagnostics { get; } = diagnostics;
    public BudgetTracker Budgets { get; } = budgets;
    public CancellationToken Cancellation { get; } = cancellation;
}
