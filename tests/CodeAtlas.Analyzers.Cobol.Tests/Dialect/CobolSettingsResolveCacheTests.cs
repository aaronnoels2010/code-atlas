using System.Text.RegularExpressions;
using CodeAtlas.Analyzers.Cobol.Dialect;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.Cobol.Tests.Dialect;

public sealed class CobolSettingsResolveCacheTests
{
    private static CobolSettings Ok(string json)
    {
        Assert.True(CobolSettings.TryParse(json, out var s, out var problems), string.Join("; ", problems));
        return s!;
    }

    private static string Json(IReadOnlyList<string[]> overrides) =>
        "{\"tabStop\":9,\"overrides\":[" + string.Join(",", overrides.Select((p, i) =>
            "{\"paths\":[" + string.Join(",", p.Select(x => "\"" + x + "\"")) + "],\"tabStop\":" + (i + 1) + "}")) + "]}";

    // The OLD semantics, copied as a local reference: first override whose pattern matches the file or any ancestor directory.
    private static int Reference(IReadOnlyList<GlobMatcher[]> matchers, string path)
    {
        for (var i = 0; i < matchers.Count; i++)
            foreach (var m in matchers[i])
            {
                if (m.IsMatch(path, false)) return i;
                for (var slash = path.LastIndexOf('/'); slash > 0; slash = path.LastIndexOf('/', slash - 1))
                    if (m.IsMatch(path[..slash], true)) return i;
            }
        return -1;
    }

    [Fact]
    public void ResolveEqualsTheNaiveReferenceOverGeneratedPaths()
    {
        string[] pool = ["legacy/", "legacy", "legacy/**", "**/legacy/**", "*.cbl", "a/b", "/x", "**"];
        string[] segs = ["legacy", "a", "b", "x", "src", "legacy2", "x.cbl", "m.cpy", "b.cbl"];
        var rnd = new Random(12345);
        for (var set = 0; set < 12; set++)
        {
            var count = 1 + rnd.Next(8);
            var overrides = Enumerable.Range(0, count)
                .Select(_ => Enumerable.Range(0, 1 + rnd.Next(3)).Select(_ => pool[rnd.Next(pool.Length)]).Distinct().ToArray()).ToList();
            var s = Ok(Json(overrides));
            var matchers = overrides.Select(p => p.Select(x => { Assert.True(GlobMatcher.TryCompile(x, out var m, out _)); return m!; }).ToArray()).ToList();
            for (var n = 0; n < 250; n++)
            {
                var path = string.Join("/", Enumerable.Range(0, rnd.Next(13)).Select(_ => segs[rnd.Next(segs.Length)]));
                if (rnd.Next(10) == 0) path = "/" + path;
                var expected = Reference(matchers, path);
                var actual = s.Resolve(path);
                Assert.True(expected < 0 ? actual.TabStop == 9 : actual.TabStop == expected + 1, $"set {set} path '{path}': expected override {expected}, tabStop {actual.TabStop}");
                Assert.Same(actual, s.Resolve(path));
            }
        }
    }

    [Fact]
    public void ResolvingTheSamePathAThousandTimesCallsTheMatcherOnlyOncePerPatternAndPath()
    {
        var s = Ok("""{"overrides":[{"paths":["zz/**","yy"],"tabStop":2},{"paths":["xx"],"tabStop":3}]}""");
        var calls = 0;
        s.MatchForTest = (m, p, d) => { calls++; return false; };
        s.Resolve("a/b/c/d/x.cbl");
        var first = calls;
        Assert.True(first <= 3 * 5, $"first call used {first} tests");
        for (var i = 0; i < 1000; i++) s.Resolve("a/b/c/d/x.cbl");
        Assert.Equal(first, calls);
    }

    [Fact]
    public void FilesInOneDirectoryEvaluateTheDirectoryPartOnce()
    {
        var s = Ok("""{"overrides":[{"paths":["zz/**","yy"],"tabStop":2},{"paths":["xx"],"tabStop":3}]}""");
        int dirCalls = 0, fileCalls = 0;
        s.MatchForTest = (m, p, d) => { if (d) dirCalls++; else fileCalls++; return false; };
        s.Resolve("a/b/c/f0.cbl");
        var dirsOfOne = dirCalls;
        Assert.Equal(3 * 3, dirsOfOne);      // 3 directories x 3 patterns
        for (var i = 1; i < 100; i++) s.Resolve($"a/b/c/f{i}.cbl");
        Assert.Equal(dirsOfOne, dirCalls);
        Assert.Equal(100 * 3, fileCalls);
    }

    [Fact]
    public void ATimeoutIsReportedOnceEvenWhenFiftyFilesResolveThroughIt()
    {
        var s = Ok("""{"overrides":[{"paths":["a/**"],"tabStop":2},{"paths":["b/**"],"tabStop":3}]}""");
        s.MatchForTest = (m, p, d) => p.StartsWith('a') ? throw new RegexMatchTimeoutException() : false;
        for (var i = 0; i < 50; i++) Assert.Equal(9 - 1, s.Resolve($"a/d/f{i}.cbl").TabStop);   // no match: the global value
        Assert.Equal([0, 1], s.TimedOutOverrides);   // one entry per override index, no duplicates
    }
}
