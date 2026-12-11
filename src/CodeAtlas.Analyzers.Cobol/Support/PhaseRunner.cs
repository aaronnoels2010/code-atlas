namespace CodeAtlas.Analyzers.Cobol.Support;

public enum CobolPhase { Read, Format, Preprocess, Scan, Parse, Link, Emit }

/// <summary>
/// Runs one phase in its own try/catch. A failure adds ONE <c>cobol.phase-failed</c> diagnostic that names the phase and the file
/// (never the exception text) and returns the fallback, so later phases run with what exists.
/// The optional <c>fault</c> function is an internal test seam: when it returns true for (phase, file) the phase throws.
/// It is set only through the internal constructor of the analyzer, never from source text or config.
/// </summary>
internal sealed class PhaseRunner(DiagnosticBag diagnostics, Func<CobolPhase, string, bool>? fault = null)
{
    private sealed class InjectedFault : Exception;

    public T Run<T>(CobolPhase phase, string file, Func<T> body, Func<T> fallback)
    {
        try
        {
            if (fault?.Invoke(phase, file) == true) throw new InjectedFault();
            return body();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception)
        {
            var name = phase.ToString().ToLowerInvariant();
            diagnostics.Add(CobolTexts.CodePhaseFailed,
                file.Length == 0 ? string.Format(CobolTexts.PhaseFailedNoFile, name) : string.Format(CobolTexts.PhaseFailed, name, file));
            return fallback();
        }
    }
}
