using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Core.Tests;

public class HttpPathsTests
{
    [Theory]
    [InlineData("Api/Orders/{id:int}/", "/api/orders/{}")]
    [InlineData("/api/orders/${id}/items", "/api/orders/{}/items")]
    [InlineData("file-{name}.json", "/file-{}.json")]
    [InlineData("/API/Orders", "/api/orders")]
    [InlineData("/api/orders?x=1", "/api/orders")]
    [InlineData("/api/orders#frag", "/api/orders")]
    [InlineData("/api/orders?x=1#f", "/api/orders")]
    [InlineData("/api//orders///", "/api/orders")]
    [InlineData("api/orders/", "/api/orders")]
    [InlineData("  /api/x  ", "/api/x")]
    [InlineData("/a/{id?}", "/a/{}")]
    [InlineData("/a/{*rest}", "/a/{}")]
    [InlineData("/a/{id:int}", "/a/{}")]
    [InlineData("/a/${x}/b", "/a/{}/b")]
    [InlineData("/a/${ {b:1}.b }", "/a/{}")]
    [InlineData("/a/${ {b:{c:1}}.b }/z", "/a/{}/z")]
    [InlineData("/a/${x", "/a/${x")]
    [InlineData("/a/{x", "/a/{x")]
    [InlineData("/a/${X", "/a/${x")]
    [InlineData("/a/${ {b:1}", "/a/${ {}")]
    [InlineData("/", "/")]
    [InlineData("", "/")]
    [InlineData("?q=1", "/")]
    [InlineData("~/x", "/x")]
    [InlineData("~/X/Y/", "/x/y")]
    [InlineData("/a/{}", "/a/{}")]
    [InlineData("/a/{a}-{b}", "/a/{}-{}")]
    public void Normalize_applies_rules(string input, string expected) =>
        Assert.Equal(expected, HttpPaths.Normalize(input));

    [Theory]
    [InlineData("/api\\orders")]
    [InlineData("Api\\Orders/{id}")]
    public void Normalize_backslash_returns_input_unchanged(string input) =>
        Assert.Equal(input, HttpPaths.Normalize(input));

    [Fact]
    public void Normalize_unbalanced_beyond_depth_cap_stays_literal()
    {
        var input = "/a/${" + new string('{', 20) + new string('}', 20);
        var result = HttpPaths.Normalize(input);
        Assert.StartsWith("/a/${", result);
        Assert.NotEqual("/a/{}", result);
    }

    [Theory]
    [InlineData(null, "GET")]
    [InlineData("", "GET")]
    [InlineData("  ", "GET")]
    [InlineData("post", "POST")]
    [InlineData("Delete", "DELETE")]
    [InlineData("*", "*")]
    public void NormalizeMethod_upper_cases_and_defaults(string? input, string expected) =>
        Assert.Equal(expected, HttpPaths.NormalizeMethod(input));

    [Theory]
    [InlineData("/api/x", false)]
    [InlineData("~/x", false)]
    [InlineData("http://h/x", false)]
    [InlineData("https://h/${x}", false)]
    [InlineData("api/x", false)]
    [InlineData("1api/x", false)]
    [InlineData("api/${x}", true)]
    [InlineData("", true)]
    [InlineData("${x}/a", true)]
    [InlineData("{x}", true)]
    [InlineData("<dynamic>", true)]
    [InlineData(" /api", true)]
    public void IsDynamic_follows_rule(string input, bool expected) =>
        Assert.Equal(expected, HttpPaths.IsDynamic(input));

    [Theory]
    [InlineData("/api/orders", "/api/orders", PathMatch.Exact)]
    [InlineData("/", "/", PathMatch.Exact)]
    [InlineData("/api/orders/{}", "/api/orders/{}", PathMatch.Exact)]
    [InlineData("/api/orders/{}", "/api/orders/new", PathMatch.Heuristic)]
    [InlineData("/api/orders/new", "/api/orders/{}", PathMatch.Heuristic)]
    [InlineData("/api/{}/x", "/api/orders/{}", PathMatch.Heuristic)]
    [InlineData("/api/orders", "/api/missing", PathMatch.None)]
    [InlineData("/api/orders", "/api/orders/1", PathMatch.None)]
    [InlineData("/api/orders/1", "/api/orders", PathMatch.None)]
    [InlineData("/", "/a", PathMatch.None)]
    [InlineData("/a", "/", PathMatch.None)]
    [InlineData("/a/{}/b", "/a/x/c", PathMatch.None)]
    [InlineData("/a/{}/b", "/a/x/b", PathMatch.Heuristic)]
    [InlineData("/a/{}", "/a/{}x", PathMatch.Heuristic)]
    [InlineData("/a/{}x", "/a/{}y", PathMatch.None)]
    public void Match_classifies(string endpoint, string call, PathMatch expected) =>
        Assert.Equal(expected, HttpPaths.Match(endpoint, call));

    [Fact]
    public void Normalize_hostile_open_braces_is_fast()
    {
        var input = "/" + new string('{', 1_000_000);
        var sw = Stopwatch.StartNew();
        var result = HttpPaths.Normalize(input);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.Equal(input, result);
    }

    [Fact]
    public void Normalize_hostile_dollar_braces_is_fast()
    {
        var input = "/" + string.Concat(Enumerable.Repeat("${", 100_000));
        var sw = Stopwatch.StartNew();
        var result = HttpPaths.Normalize(input);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
        Assert.Equal(input, result);
    }

    [Fact]
    public void Normalize_hostile_spaced_unbalanced_is_fast()
    {
        var input = "/" + string.Concat(Enumerable.Repeat("{aaaaaaaaaaaaaaaa", 60_000));
        var sw = Stopwatch.StartNew();
        HttpPaths.Normalize(input);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"took {sw.Elapsed}");
    }
}
