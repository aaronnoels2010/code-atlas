namespace CodeAtlas.Scanner;

/// <summary>Diagnostic codes and message texts of the scanner. Messages never contain absolute paths or raw exception text.</summary>
public static class ScannerTexts
{
    public const string CodeProjectUnreadable = "SCAN001";
    public const string CodePackagesConfigUnreadable = "SCAN002";
    public const string CodeEntrySkipped = "SCAN003";
    public const string CodeProjectReferenceOutsideRoot = "SCAN004";
    public const string CodeFileUnreadable = "SCAN005";
    public const string CodeDuplicateNfcName = "SCAN006";
    public const string CodeDirectoryUnreadable = "SCAN007";
    public const string CodeGitIgnoreTooLarge = "SCAN008";
    public const string CodeGitIgnoreRule = "SCAN009";
    public const string CodeGitIgnoreRuleCap = "SCAN010";
    public const string CodeInvalidPath = "SCAN011";

    public const string CodeConfigUnreadable = "CFG001";
    public const string CodeConfigTooLarge = "CFG002";
    public const string CodeConfigNotJson = "CFG003";
    public const string CodeConfigUnknownKey = "CFG004";
    public const string CodeConfigIgnore = "CFG005";
    public const string CodeConfigLanguages = "CFG006";
    public const string CodeConfigAnalyzers = "CFG007";
    /// <summary>Raised by the CLI when an analyzer rejects its settings; defined here with the other config codes.</summary>
    public const string CodeConfigAnalyzerRejected = "CFG008";

    public const string ProjectUnreadable = "Cannot parse project file.";
    public const string PackagesConfigUnreadable = "Cannot parse packages.config.";
    public const string EntrySkipped = "Skipped a symbolic link, reparse point or non-regular file.";
    public const string ProjectReferenceOutsideRoot = "Dropped a project reference that leaves the repository root.";
    public const string FileUnreadable = "Skipped a file that cannot be read.";
    public const string DuplicateNfcName = "Skipped an entry whose normalized name equals an earlier entry.";
    public const string DirectoryUnreadable = "Skipped a directory that cannot be listed.";
    public const string GitIgnoreTooLarge = "Ignored the .gitignore file because it is larger than 256 KiB.";
    public const string GitIgnoreRule = "Ignored a .gitignore rule that cannot be evaluated.";
    public const string GitIgnoreRuleCap = "Read only the first 1000 .gitignore rules and ignored the rest.";
    public static string RuleCapFor(string source) => $"Read only the first 1000 {source} rules and ignored the rest.";
    public static string RuleNotEvaluatedFor(string source) => $"Ignored a {source} rule that cannot be evaluated.";

    /// <summary>Skipped entry whose repo-relative path is not a valid graph path. The path is repo-relative, never absolute.</summary>
    public static string InvalidPath(string relPath) =>
        $"Skipped an entry whose path cannot be stored in the graph: {relPath}";

    public const string ConfigUnreadable = "The .codeatlas.json file is a symbolic link, not a regular file, or cannot be read.";
    public const string ConfigTooLarge = "The .codeatlas.json file is larger than 64 KiB.";
    public const string ConfigNotJson = "The .codeatlas.json file is not a valid JSON object. Comments, trailing commas, duplicate keys and nesting deeper than 8 levels are not allowed.";
    public const string ConfigIgnore = "The ignore section of .codeatlas.json must be an array of 1 to 200 rules. A rule has 1 to 256 characters, no control character, no backslash, and does not start with ! or #.";
    public const string ConfigLanguages = "The languages section of .codeatlas.json must be an object of at most 100 entries. A key is a new extension such as .svelte. A value is a new language name such as svelte. A built-in extension or language name is not allowed.";

    public const string ConfigAnalyzers = "The analyzers section of .codeatlas.json must be an object of at most 16 entries. A key is an analyzer id such as cobol (lower case letters, digits and -, 1 to 32 characters, starting with a letter). A value is a JSON object of at most 16 KiB and 8 levels, without control characters.";
    public static string ConfigAnalyzerRejected(string id, string problem) => $"analyzers.{id}: {problem}";

    /// <summary>Unknown top-level key. The key text is shortened and control characters are replaced.</summary>
    public static string ConfigUnknownKey(string key)
    {
        var shown = new string(key.Take(64).Select(c => char.IsControl(c) ? '?' : c).ToArray());
        return $"The .codeatlas.json file has an unknown key: {shown}. Allowed keys are ignore, languages and analyzers.";
    }
}
