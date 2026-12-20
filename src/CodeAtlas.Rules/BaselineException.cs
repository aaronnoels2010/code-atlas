namespace CodeAtlas.Rules;

/// <summary>Thrown when a separate baseline/1 file cannot be read or does not match the schema.</summary>
public sealed class BaselineException : Exception
{
    public string Code { get; }

    public BaselineException(string code, string message) : base(message)
    {
        Code = code;
    }
}
