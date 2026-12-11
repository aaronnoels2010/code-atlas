using CodeAtlas.Scanner;

namespace CodeAtlas.Scanner.Tests;

public sealed class ScannerInvalidPathTests
{
    private static bool IsWindows => OperatingSystem.IsWindows();

    [Fact]
    public void File_with_backslash_in_name_is_skipped_with_SCAN011_and_no_span()
    {
        if (IsWindows) return; // a backslash is a separator on Windows, such a name cannot exist
        using var t = new Temp();
        t.Write("ok.cs", "class Ok{}");
        File.WriteAllText(Path.Combine(t.Root, "a\\b.js"), "var a;");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["ok.cs"], r.Files.Select(f => f.Path).ToArray());
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("SCAN011", d.Code);
        Assert.Null(d.Span);
        Assert.Contains("a\\b.js", d.Message);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public void File_with_drive_like_name_is_skipped_with_SCAN011_and_no_span()
    {
        if (IsWindows) return; // C: is a drive on Windows, such a name cannot exist
        using var t = new Temp();
        t.Write("ok.cs", "class Ok{}");
        File.WriteAllText(Path.Combine(t.Root, "C:x.js"), "var c;");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["ok.cs"], r.Files.Select(f => f.Path).ToArray());
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("SCAN011", d.Code);
        Assert.Null(d.Span);
        Assert.Contains("C:x.js", d.Message);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public void Directory_with_backslash_in_name_is_skipped_with_its_subtree_and_one_SCAN011()
    {
        if (IsWindows) return;
        using var t = new Temp();
        t.Write("ok.cs", "class Ok{}");
        Directory.CreateDirectory(Path.Combine(t.Root, "d\\e"));
        File.WriteAllText(Path.Combine(t.Root, "d\\e", "f.cs"), "class F{}");
        var r = RepositoryScanner.Scan(t.Root);
        Assert.Equal(["ok.cs"], r.Files.Select(f => f.Path).ToArray());
        var d = Assert.Single(r.Diagnostics);
        Assert.Equal("SCAN011", d.Code);
        Assert.Null(d.Span);
        Assert.Contains("d\\e", d.Message);
        Assert.DoesNotContain(t.Root, d.Message);
    }

    [Fact]
    public void Valid_but_odd_names_are_still_listed()
    {
        using var t = new Temp();
        string[] names =
        [
            "my file.cs",
            "a#b.cs",
            "p%20q.cs",
            "日本語.cs",
            new string('n', 200) + ".cs",
            "dir #1/inner file.cs",
        ];
        foreach (var n in names) t.Write(n, "class X{}");
        var r = RepositoryScanner.Scan(t.Root);
        var expected = names.Select(n => n.Replace('\\', '/')).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(expected, r.Files.Select(f => f.Path).ToArray());
        Assert.Empty(r.Diagnostics);
    }

    private sealed class Temp : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("atlas-invalid-path-").FullName;

        public void Write(string rel, string content)
        {
            var p = Path.Combine(Root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, content);
        }

        public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
