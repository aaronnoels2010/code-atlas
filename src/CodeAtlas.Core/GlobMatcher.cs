using System.Text.RegularExpressions;

namespace CodeAtlas.Core;

/// <summary>
/// One compiled glob rule over repo-relative '/' paths. '**' matches across '/', '*' within a segment, '?' one non-'/' character.
/// A pattern with a '/' other than a trailing one (or a leading '/') is anchored to the repo root; any other pattern matches the last path segment at any depth.
/// A trailing '/' limits the rule to directories. Matching is case-sensitive, linear time and bounded by a timeout. Immutable.
/// </summary>
public sealed class GlobMatcher
{
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    private readonly Regex _regex;
    private readonly bool _dirOnly;
    private readonly bool _matchPath;

    private GlobMatcher(Regex regex, bool dirOnly, bool matchPath)
    {
        _regex = regex;
        _dirOnly = dirOnly;
        _matchPath = matchPath;
    }

    /// <summary>Compiles one rule. Does not trim, and knows no comments or negation. Returns false with a problem text when the rule is empty or cannot be compiled.</summary>
    public static bool TryCompile(string pattern, out GlobMatcher? matcher, out string? problem)
    {
        matcher = null;
        problem = null;
        var dirOnly = pattern.EndsWith('/');
        var line = pattern.TrimEnd('/');
        var anchored = line.StartsWith('/');
        line = line.TrimStart('/');
        if (line.Length == 0)
        {
            problem = CoreTexts.GlobPatternEmpty;
            return false;
        }
        try
        {
            var body = Regex.Escape(line).Replace(@"\*\*", ".*").Replace(@"\*", "[^/]*").Replace(@"\?", "[^/]");
            var regex = new Regex("^" + body + "$", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, MatchTimeout);
            matcher = new GlobMatcher(regex, dirOnly, anchored || line.Contains('/'));
            return true;
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            problem = CoreTexts.GlobPatternInvalid;
            return false;
        }
    }

    /// <summary>True when the rule matches. Throws <see cref="RegexMatchTimeoutException"/> when the match timeout expires.</summary>
    public bool IsMatch(string repoRelativePath, bool isDirectory = false)
    {
        if (_dirOnly && !isDirectory) return false;
        var target = _matchPath ? repoRelativePath.AsSpan() : repoRelativePath.AsSpan(repoRelativePath.LastIndexOf('/') + 1);
        return _regex.IsMatch(target);
    }
}
