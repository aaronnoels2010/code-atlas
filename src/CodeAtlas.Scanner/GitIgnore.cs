using System.Text;
using System.Text.RegularExpressions;
using CodeAtlas.Core;

namespace CodeAtlas.Scanner;

/// <summary>Root .gitignore basics: directory names, name globs and anchored path globs. Negation is not supported.</summary>
internal sealed class GitIgnore
{
    internal const long MaxBytes = 256 * 1024;
    internal const int MaxRules = 1000;

    private readonly List<GlobMatcher> _rules = [];
    private readonly List<Diagnostic> _diagnostics;

    private GitIgnore(List<Diagnostic> diagnostics) => _diagnostics = diagnostics;

    public static GitIgnore Load(string root, List<Diagnostic> diagnostics)
    {
        var result = new GitIgnore(diagnostics);
        var info = new FileInfo(Path.Combine(root, ".gitignore"));
        if (info.LinkTarget is not null || (info.Exists && info.Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            RepositoryScanner.Skip(diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, ".gitignore");
            return result;
        }
        string[] lines;
        try
        {
            if (!info.Exists) return result;
            using var opened = RegularFile.TryOpen(info.FullName);
            if (opened is null)
            {
                RepositoryScanner.Skip(diagnostics, ScannerTexts.CodeEntrySkipped, ScannerTexts.EntrySkipped, ".gitignore");
                return result;
            }
            if (opened.Length > MaxBytes)
            {
                RepositoryScanner.Skip(diagnostics, ScannerTexts.CodeGitIgnoreTooLarge, ScannerTexts.GitIgnoreTooLarge, ".gitignore");
                return result;
            }
            using var reader = new StreamReader(opened, Encoding.UTF8, true, 4096, leaveOpen: true);
            lines = reader.ReadToEnd().Split('\n');
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            RepositoryScanner.Skip(diagnostics, ScannerTexts.CodeFileUnreadable, ScannerTexts.FileUnreadable, ".gitignore");
            return result;
        }
        result.AddRules(lines, ".gitignore");
        return result;
    }

    /// <summary>Adds rule lines in the given order. Stops at the shared rule cap with one cap diagnostic labelled with <paramref name="source"/>.</summary>
    internal void AddRules(IEnumerable<string> lines, string source)
    {
        foreach (var raw in lines)
            if (!AddRule(raw, source)) break;
    }

    /// <summary>Adds one rule line. Returns false when the rule cap stopped the add.</summary>
    internal bool AddRule(string raw, string source)
    {
        var line = raw.Trim();
        if (line.Length == 0 || line[0] == '#' || line[0] == '!') return true;
        if (line.Trim('/').Length == 0) return true;
        if (_rules.Count >= MaxRules)
        {
            RepositoryScanner.Skip(_diagnostics, ScannerTexts.CodeGitIgnoreRuleCap, ScannerTexts.RuleCapFor(source), source);
            return false;
        }
        if (GlobMatcher.TryCompile(line, out var matcher, out _)) _rules.Add(matcher!);
        else RepositoryScanner.Skip(_diagnostics, ScannerTexts.CodeGitIgnoreRule, ScannerTexts.RuleNotEvaluatedFor(source), source);
        return true;
    }

    public bool IsIgnored(string relPath, string name, bool isDir)
    {
        foreach (var r in _rules)
        {
            try
            {
                if (r.IsMatch(relPath, isDir)) return true;
            }
            catch (RegexMatchTimeoutException)
            {
                RepositoryScanner.Skip(_diagnostics, ScannerTexts.CodeGitIgnoreRule, ScannerTexts.GitIgnoreRule, relPath);
            }
        }
        return false;
    }
}
