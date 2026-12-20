namespace CodeAtlas.Insights;

/// <summary>Thrown when a separate L1 analysis config file cannot be read or does not match the analysis/1 schema.</summary>
public sealed class AnalysisConfigException : Exception
{
    public string Code { get; }

    public AnalysisConfigException(string code, string message) : base(message)
    {
        Code = code;
    }
}
