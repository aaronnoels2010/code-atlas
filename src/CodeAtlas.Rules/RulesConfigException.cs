namespace CodeAtlas.Rules;

/// <summary>Thrown when a separate rules/1 config file cannot be read or does not match the schema.</summary>
public sealed class RulesConfigException : Exception
{
    public string Code { get; }

    public RulesConfigException(string code, string message) : base(message)
    {
        Code = code;
    }
}
