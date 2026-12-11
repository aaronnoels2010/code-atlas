namespace CodeAtlas.Analyzers.Web;

/// <summary>Diagnostic codes and message templates of this project (kept in one place).</summary>
internal static class WebTexts
{
    public const string SourceTooLargeCode = "web.source-too-large";
    public const string SourceTooLargeMessage = "JavaScript file '{0}' is larger than {1} bytes and is skipped.";
    public const string TooManyCallsCode = "web.too-many-calls";
    public const string TooManyCallsMessage = "JavaScript file '{0}' has more than {1} HTTP call sites. The rest are skipped.";
    public const string ReadFailedCode = "web.read-failed";
    public const string ReadFailedMessage = "JavaScript file '{0}' could not be read.";

    public const string DynamicPath = "<dynamic>";
}
