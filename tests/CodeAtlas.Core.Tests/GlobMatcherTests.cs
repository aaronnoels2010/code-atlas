using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public class GlobMatcherTests
{
    private static GlobMatcher Compile(string pattern)
    {
        Assert.True(GlobMatcher.TryCompile(pattern, out var m, out var problem), problem);
        Assert.Null(problem);
        return m!;
    }

    [Theory]
    [InlineData("*.log", "a.log", true)]
    [InlineData("*.log", "a/b.log", true)]
    [InlineData("src/*.cs", "src/a.cs", true)]
    [InlineData("src/*.cs", "src/x/a.cs", false)]
    [InlineData("src/**", "src/a/b/c.cs", true)]
    [InlineData("a/**/b", "a/x/y/b", true)]
    [InlineData("a/**/b", "a/b", false)]
    [InlineData("a?c", "abc", true)]
    [InlineData("a?c", "ac", false)]
    [InlineData("a?c", "a/c", false)]
    public void SyntaxElements(string pattern, string path, bool expected) =>
        Assert.Equal(expected, Compile(pattern).IsMatch(path));

    [Fact]
    public void NameOnlyPatternMatchesLastSegmentAtAnyDepth()
    {
        var m = Compile("build");
        Assert.True(m.IsMatch("build"));
        Assert.True(m.IsMatch("a/b/build"));
        Assert.False(m.IsMatch("build/x"));
    }

    [Fact]
    public void PatternWithInnerSlashIsAnchoredAtRoot()
    {
        var m = Compile("src/gen");
        Assert.True(m.IsMatch("src/gen"));
        Assert.False(m.IsMatch("a/src/gen"));
    }

    [Fact]
    public void LeadingSlashAnchors()
    {
        var m = Compile("/build");
        Assert.True(m.IsMatch("build"));
        Assert.False(m.IsMatch("src/build"));
    }

    [Fact]
    public void TrailingSlashMatchesDirectoriesOnly()
    {
        var m = Compile("build/");
        Assert.True(m.IsMatch("build", isDirectory: true));
        Assert.False(m.IsMatch("build", isDirectory: false));
        Assert.True(m.IsMatch("x/build", isDirectory: true));
    }

    [Fact]
    public void MatchingIsCaseSensitive() => Assert.False(Compile("*.log").IsMatch("A.LOG"));

    [Fact]
    public void RegexMetacharactersAreLiteral()
    {
        Assert.True(Compile("a+b").IsMatch("a+b"));
        Assert.True(Compile("a[1]").IsMatch("a[1]"));
        Assert.False(Compile("a[1]").IsMatch("a1"));
        Assert.False(Compile("foo.bar").IsMatch("fooxbar"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/")]
    [InlineData("//")]
    public void EmptyPatternGivesProblem(string pattern)
    {
        Assert.False(GlobMatcher.TryCompile(pattern, out var m, out var problem));
        Assert.Null(m);
        Assert.Equal(CoreTexts.GlobPatternEmpty, problem);
    }

    [Fact]
    public void HostilePatternStaysLinear()
    {
        var pattern = string.Concat(Enumerable.Repeat("*a", 30)) + "b";
        var m = Compile(pattern);
        var path = new string('a', 5000);
        var sw = Stopwatch.StartNew();
        Assert.False(m.IsMatch(path));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public void PatternTooLargeForTheEngineGivesProblemInsteadOfThrowing()
    {
        var pattern = string.Concat(Enumerable.Repeat("*a", 2000)) + "b";
        Assert.False(GlobMatcher.TryCompile(pattern, out var m, out var problem));
        Assert.Null(m);
        Assert.Equal(CoreTexts.GlobPatternInvalid, problem);
    }

    [Fact]
    public void SameInputGivesSameAnswer()
    {
        var a = Compile("src/**/*.cs");
        var b = Compile("src/**/*.cs");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(a.IsMatch("src/x/y.cs"), b.IsMatch("src/x/y.cs"));
            Assert.True(a.IsMatch("src/x/y.cs"));
        }
    }
}
