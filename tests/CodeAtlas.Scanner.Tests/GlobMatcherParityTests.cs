using CodeAtlas.Core;

namespace CodeAtlas.Scanner.Tests;

/// <summary>Expected values were recorded from GitIgnore before it was changed to use GlobMatcher.</summary>
public class GlobMatcherParityTests
{
    private static readonly (string Pattern, string Path, bool IsDir, bool Expected)[] Cases =
    [
        ("*.log", "a.log", false, true),
        ("*.log", "dir/a.log", false, true),
        ("*.log", "a.logx", false, false),
        ("*.log", "a/.log", false, true),
        ("*.log", "A.LOG", false, false),
        ("build", "build", true, true),
        ("build", "src/build", true, true),
        ("build", "build", false, true),
        ("build/", "build", true, true),
        ("build/", "build", false, false),
        ("build/", "x/build", true, true),
        ("/build", "build", true, true),
        ("/build", "src/build", true, false),
        ("src/gen", "src/gen", true, true),
        ("src/gen", "a/src/gen", true, false),
        ("src/*.cs", "src/a.cs", false, true),
        ("src/*.cs", "src/x/a.cs", false, false),
        ("src/**", "src/a/b/c.cs", false, true),
        ("src/**", "src/", true, true),
        ("**/node_modules", "a/b/node_modules", true, true),
        ("**/node_modules", "node_modules", true, false),
        ("a/**/b", "a/x/b", false, true),
        ("a/**/b", "a/b", false, false),
        ("a/**/b", "a/x/y/b", false, true),
        ("a?c", "abc", false, true),
        ("a?c", "ac", false, false),
        ("a?c", "a/c", false, false),
        ("a?c", "x/abc", false, true),
        ("**", "a/b", false, true),
        ("**/*.min.js", "a/b/c.min.js", false, true),
        ("**/*.min.js", "c.min.js", false, false),
        ("docs/", "docs", true, true),
        ("docs/", "a/docs", true, true),
        ("/docs/", "docs", true, true),
        ("/docs/", "a/docs", true, false),
        ("foo.bar", "fooxbar", false, false),
        ("foo.bar", "foo.bar", false, true),
        ("a+b", "a+b", false, true),
        ("a[1]", "a[1]", false, true),
        ("a[1]", "a1", false, false),
        ("(x)", "(x)", false, true),
        ("a b", "a b", false, true),
        ("  pad  ", "pad", false, true),
        ("*", "a", false, true),
        ("*", "a/b", false, true),
        ("/*", "a/b", false, false),
        ("/*", "a", false, true),
        ("a/*", "a/b", true, true),
        ("a/*", "a/b/c", false, false),
        ("é*", "éa", false, true),
        ("a\\b", "a\\b", false, true),
        ("ab**", "abxy/z", false, false),
        ("**/", "a/b", true, true),
        ("a//b", "a//b", false, true),
        ("/a/b/", "a/b", true, true),
        ("a**b", "a/b", false, false),
    ];

    public static TheoryData<int> Indexes()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < Cases.Length; i++) data.Add(i);
        return data;
    }

    [Theory]
    [MemberData(nameof(Indexes))]
    public void GitIgnoreKeepsRecordedAnswer(int i)
    {
        var (pattern, path, isDir, expected) = Cases[i];
        var diagnostics = new List<Diagnostic>();
        var ignore = GitIgnoreTestHelper.WithRule(pattern, diagnostics);
        Assert.Equal(expected, ignore.IsIgnored(path, path[(path.LastIndexOf('/') + 1)..], isDir));
        Assert.Empty(diagnostics);
    }

    [Theory]
    [MemberData(nameof(Indexes))]
    public void GlobMatcherGivesTheSameAnswer(int i)
    {
        var (pattern, path, isDir, expected) = Cases[i];
        // Trimming is ignore-file policy and stays in GitIgnore.
        Assert.True(GlobMatcher.TryCompile(pattern.Trim(), out var matcher, out var problem), problem);
        Assert.Equal(expected, matcher!.IsMatch(path, isDir));
    }
}

internal static class GitIgnoreTestHelper
{
    public static GitIgnore WithRule(string rule, List<Diagnostic> diagnostics)
    {
        var root = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var ignore = GitIgnore.Load(root, diagnostics);
            ignore.AddRule(rule, "test");
            return ignore;
        }
        finally { Directory.Delete(root, true); }
    }
}
