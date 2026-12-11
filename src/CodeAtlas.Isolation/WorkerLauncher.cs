namespace CodeAtlas.Isolation;

/// <summary>How to start a worker. The host appends <c>__worker</c> and the analyzer id to <paramref name="LeadingArguments"/>.</summary>
public sealed record WorkerLauncher(string FileName, IReadOnlyList<string> LeadingArguments)
{
    public const string WorkerArgument = "__worker";

    public static WorkerLauncher ForCurrentProcess()
    {
        var path = Environment.ProcessPath ?? throw new InvalidOperationException(IsolationTexts.NoProcessPath);
        var name = Path.GetFileNameWithoutExtension(path);
        return string.Equals(name, "dotnet", StringComparison.OrdinalIgnoreCase)
            ? new WorkerLauncher(path, [Environment.GetCommandLineArgs()[0]])
            : new WorkerLauncher(path, []);
    }
}
