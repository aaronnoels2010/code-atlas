namespace CodeAtlas.Analyzers.Jcl;

/// <summary>Diagnostic codes and message templates of this project (kept in one place).</summary>
internal static class JclTexts
{
    public const string FileTooLargeCode = "jcl.file-too-large";
    public const string FileTooLargeMessage = "JCL file '{0}' is larger than {1} bytes and is skipped.";
    public const string ReadFailedCode = "jcl.read-failed";
    public const string ReadFailedMessage = "JCL file '{0}' could not be read.";
    public const string ParseFailedCode = "jcl.parse-failed";
    public const string ParseFailedMessage = "JCL file '{0}' could not be parsed ({1}).";
}
