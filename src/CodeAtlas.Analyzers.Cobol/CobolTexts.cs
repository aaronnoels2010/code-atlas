namespace CodeAtlas.Analyzers.Cobol;

/// <summary>Diagnostic codes and every user-visible message template of this project (kept in one place). Templates use string.Format.</summary>
internal static class CobolTexts
{
    public const string Extractor = "cobol";

    // diagnostic codes (contract section 4)
    public const string CodeSyntax = "cobol.syntax", CodeCopyMissing = "cobol.copy-missing", CodeCopyAmbiguous = "cobol.copy-ambiguous",
        CodeCopyCycle = "cobol.copy-cycle", CodeCopyTooDeep = "cobol.copy-too-deep", CodeExpansionTooLarge = "cobol.expansion-too-large",
        CodeReplacingSkipped = "cobol.replacing-skipped", CodeExecUnterminated = "cobol.exec-unterminated", CodeExecSkipped = "cobol.exec-skipped",
        CodeLiteralUnterminated = "cobol.literal-unterminated", CodeFormatDetected = "cobol.format-detected",
        CodeFileTooLarge = "cobol.file-too-large", CodeFileBinary = "cobol.file-binary", CodeTooManyLines = "cobol.too-many-lines",
        CodeTooManyItems = "cobol.too-many-items", CodeDuplicateProgram = "cobol.duplicate-program",
        CodeDuplicateParagraph = "cobol.duplicate-paragraph", CodePerformRangeTooLarge = "cobol.perform-range-too-large",
        CodeCallAmbiguous = "cobol.call-ambiguous", CodeElementDropped = "cobol.element-dropped", CodeAnswerTooLarge = "cobol.answer-too-large",
        CodeDeadlineExceeded = "cobol.deadline-exceeded", CodePhaseFailed = "cobol.phase-failed";

    // phase failure
    public const string PhaseFailed = "Phase '{0}' failed for '{1}'. The later phases continue with the data that exists.";
    public const string PhaseFailedNoFile = "Phase '{0}' failed. The later phases continue with the data that exists.";

    public const string SettingsIgnored = "The settings of the work order cannot be read. The defaults are used.";

    // budgets (one message per budget)
    public const string BudgetFileBytes = "File '{0}' is larger than {1} bytes and is skipped.";
    public const string BudgetTotalBytes = "The files read reach {1} bytes. File '{0}' and the files after it are skipped.";
    public const string BudgetLinesPerFile = "File '{0}' has more than {1} lines. The rest of the file is skipped.";
    public const string BudgetLogicalLines = "File '{0}' reaches {1} logical lines after expansion. The rest is skipped.";
    public const string BudgetCopyDepth = "File '{0}' nests COPY deeper than {1} levels. The deeper COPY statements are skipped.";
    public const string BudgetCopiesPerFile = "File '{0}' has more than {1} COPY statements. The rest are skipped.";
    public const string BudgetDataItems = "Program in '{0}' has more than {1} data items. The rest are skipped.";
    public const string BudgetParagraphs = "Program in '{0}' has more than {1} paragraphs. The rest are skipped.";
    public const string BudgetNodes = "The answer reaches {1} nodes. No more nodes are added.";
    public const string BudgetEdges = "The answer reaches {1} edges. No more edges are added.";
    public const string BudgetAnswerSize = "The answer reaches {1} bytes in estimate. No more elements are added.";
    public const string BudgetWallClock = "The analysis runs longer than {1} seconds. The answer is partial.";
    public const string BudgetHeap = "The analysis uses more than {1} bytes of memory. The answer is partial.";

    // settings problems (the caller adds the prefix "analyzers.cobol: ")
    public const string SettingsTooLarge = "the section is larger than {0} bytes";
    public const string SettingsNotJson = "the section is not valid JSON, or it is nested deeper than {0} levels";
    public const string SettingsNotObject = "the section must be a JSON object";
    public const string SettingsUnknownKey = "{0}: unknown key";
    public const string SettingsDuplicateKey = "{0}: duplicate key";
    public const string SettingsWrongType = "{0}: must be {1}";
    public const string SettingsOutOfRange = "{0}: must be an integer from {1} to {2}";
    public const string SettingsUnknownValue = "{0}: unknown value. Allowed: {1}";
    public const string SettingsBadGlob = "{0}: not a valid glob pattern";
    public const string SettingsBadValue = "{0}: {1}";
    public const string SettingsTooMany = "{0}: at most {1} entries are allowed";
    public const string SettingsTooFew = "{0}: at least {1} entry is needed";
    public const string SettingsStringTooLong = "{0}: a string is longer than {1} characters";
    public const string SettingsColumnOrder = "{0}: the columns must satisfy sequenceArea < indicatorColumn <= areaAEnd < textEnd";

    public const string TypeObject = "a JSON object", TypeArrayOfStrings = "an array of strings", TypeString = "a string",
        TypeBoolean = "true or false", TypeArrayOfObjects = "an array of objects";
    public const string ValueExtension = "an extension must start with '.' and have no '/', '\\' or white space",
        ValuePath = "a path must be repo-relative, with '/' separators and no '..' segment",
        ValueWord = "a word may hold only letters, digits, '-' and '_'";
}
