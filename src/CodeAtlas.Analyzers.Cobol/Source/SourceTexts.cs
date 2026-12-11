namespace CodeAtlas.Analyzers.Cobol.Source;

/// <summary>Message templates of the source phases (read, format, preprocess). Templates use string.Format. Paths are repo-relative.</summary>
internal static class SourceTexts
{
    public const string FileBinary = "File '{0}' looks like a binary file and is skipped.";
    public const string FileNotInOrder = "File '{0}' is not in the work order and is not read.";
    public const string FileUnreadable = "File '{0}' cannot be read and is skipped.";

    public const string FormatDetected = "The source format of '{0}' was detected as {1} ({2}).";
    public const string ByDirective = "by directive";
    public const string ByHeuristic = "by heuristic";

    public const string LiteralUnterminated = "A literal is not closed at the end of the line. The line ends there.";

    public const string CopyMissing = "COPY member '{0}' is not found in the repo.";
    public const string CopyAmbiguous = "COPY member '{0}' matches more than one file by name ({1} files). The first in ordinal order is used.";
    public const string CopyCycle = "COPY member '{0}' is already being expanded and forms a cycle. The statement is skipped.";
    public const string CopyMalformed = "A COPY statement has no member name. The statement is skipped.";
    public const string ReplacingSkipped = "The REPLACING clause of COPY '{0}' is not applied: {1}.";
    public const string CopyTooDeep = "File '{0}' nests COPY deeper than {3} levels: COPY member '{1}' is at depth {2}. The deeper COPY statements of this file are skipped.";
    public const string ExpansionTooLargeChars = "File '{0}' expands to more than {1} characters. The rest is skipped.";
    public const string ReasonNotSimple = "it is not simple pseudo-text pairs";
    public const string ReasonTooLarge = "it is too large";
    public const string ReasonGrowth = "a line would grow too much";
}
