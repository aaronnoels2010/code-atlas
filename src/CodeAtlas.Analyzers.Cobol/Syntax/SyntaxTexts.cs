namespace CodeAtlas.Analyzers.Cobol.Syntax;

/// <summary>Message templates of the syntax phases (string.Format). Codes are in <see cref="CobolTexts"/>.</summary>
internal static class SyntaxTexts
{
    public const string ExtractorVersion = "0.1.0";

    public const string LiteralUnterminated = "A literal has no closing quote. It ends at the end of the line.";
    public const string ExecUnterminated = "An EXEC block has no END-EXEC. It ends at the next division or at the end of the file.";
    public const string ExecSkipped = "EXEC {0} blocks are not parsed for facts in this profile.";
    public const string SyntaxData = "A data description entry is not valid. It is skipped.";
    public const string SyntaxSelect = "A SELECT entry has no file name. It is skipped.";
    public const string SyntaxProgramId = "PROGRAM-ID has no program name.";
    public const string SyntaxStatement = "A statement has no usable target. It is skipped.";
    public const string DuplicateProgram = "Program '{0}' is declared more than once in this file. The later one is renamed '{1}'.";
    public const string DuplicateParagraph = "Paragraph or section '{0}' is declared more than once in the same scope. The later one is renamed '{1}'.";
    public const string CallAmbiguous = "CALL '{0}' matches {1} programs in the repository. An edge goes to each of them.";
    public const string PerformRangeTooLarge = "PERFORM {0} THRU {1} covers more than {2} paragraphs. Only the first {2} get an edge.";
    public const string NameOverCap = "An element name is longer than {0} characters or its id is longer than {1}. The name or the id is cut.";
    public const string ElementDropped = "An element with an unusable name or path is dropped.";
}
