using System.Text;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Hostile C# bodies, each placed inside a method. Generated on demand so no giant strings live in the source.</summary>
internal static class HostileShapes
{
    /// <summary>Shapes run by the test suite.</summary>
    public static readonly string[] Names =
        ["parens", "blocks", "lambdas", "generics", "plus-chain", "member-chain",
            "generics-max", "member-chain-max", "call-chain", "call-chain-max",
            "interp-1m", "interp-50k", "interp-verbatim", "interp-verbatim-rev", "interp-raw", "interp-raw-double"];

    /// <summary>Extra experiments, run by hand (each takes 3 to 12 s): `dotnet TestAssembly.dll hostile NAME`.</summary>
    public static readonly string[] Experiments =
        ["lambdas-max", "plus-chain-max", "unary-max", "ternary-max", "assign-max", "nullable-max", "pointer-max", "cast-max", "await-max"];

    /// <summary>
    /// Whole-file shapes of the third review (round 3): context desync, quadratic directive and raw-string lexing, slow binding.
    /// Each ends in a diagnostic or a normal result inside 5 s and never kills the process.
    /// </summary>
    public static readonly string[] FileShapeNames =
        ["dollar2-1m", "dollar2-verbatim-1m", "dollar2-brackets-1m", "dollar2-100k", "dollar3-braces-1m",
            "if-nest-100k", "elif-ladder-100k", "raw-unindented-900k", "generic-calls-50k", "generic-plus-50k", "bases-200k"];

    /// <summary>Nesting just under the context-free cap (4000): Roslyn itself must survive these on the analyzer stack. Run with `raw NAME`, bypassing the checks.</summary>
    public static readonly string[] NearCapShapeNames = ["near-cap-hole", "near-cap-parens", "near-cap-blocks", "near-cap-brackets"];

    /// <summary>Whole-file text of a shape: a file shape, or a method-body shape wrapped in the usual page class.</summary>
    public static string FileText(string shape) => shape switch
    {
        "near-cap-hole" => "class C { string x = $$\"{{" + new string('(', 3990) + "1" + new string(')', 3990) + "}}\"; }",
        "near-cap-parens" => Source("return " + new string('(', 3990) + "1" + new string(')', 3990) + ";"),
        "near-cap-blocks" => Source(new string('{', 3990) + "int z = 1;" + new string('}', 3990)),
        "near-cap-brackets" => Source("var a = " + Repeat("new int[] {", 1995) + "1" + new string('}', 1995) + ";"),
        "dollar2-1m" => "class C { string x = $$\"{{" + new string('(', 1_000_000) + "1" + new string(')', 1_000_000) + "}}\"; }",
        "dollar2-verbatim-1m" => "class C { string x = $$@\"{{" + new string('(', 1_000_000) + "1" + new string(')', 1_000_000) + "}}\"; }",
        "dollar2-brackets-1m" => "class C { string x = $$\"{{" + new string('[', 1_000_000) + "1" + new string(']', 1_000_000) + "}}\"; }",
        "dollar2-100k" => "class C { string x = $$\"{{" + new string('(', 100_000) + "1" + new string(')', 100_000) + "}}\"; }",
        "dollar3-braces-1m" => "class C { string x = $$$\"{{{" + new string('{', 1_000_000) + "1" + new string('}', 1_000_000) + "}}}\"; }",
        "if-nest-100k" => Repeat("#if A\n", 100_000) + "class C{}\n" + Repeat("#endif\n", 100_000),
        "elif-ladder-100k" => "#if A\n" + Repeat("#elif B\n", 100_000) + "#endif\nclass C{}",
        "raw-unindented-900k" => "class C { string x = \"\"\"" + Repeat("a\n", 900_000) + "\"\"\"; }",
        "generic-calls-50k" => Source(Repeat("a<b, c>(d);", 50_000)),
        "generic-plus-50k" => Source("var x = " + Repeat("a<b, c>(d)+", 50_000) + "1;"),
        "bases-200k" => "class C : " + string.Join(",", Enumerable.Range(0, 200_000).Select(i => "I" + i)) + " { }",
        _ => Source(Body(shape)),
    };

    public static string Body(string shape) => shape switch
    {
        "parens" => "return " + new string('(', 50000) + "1" + new string(')', 50000) + ";",
        "blocks" => new StringBuilder().Insert(0, "{", 50000).Append("int z = 1;").Insert(0, "").Append('}', 50000).ToString(),
        "lambdas" => "var f = " + Repeat("x=>", 50000) + "x; f(1);",
        "generics" => Repeat("System.Collections.Generic.List<", 50000) + "int" + new string('>', 50000) + " v = null;",
        "plus-chain" => "int r = " + Repeat("1+", 200000) + "1; Go(null, null);",
        "member-chain" => "a" + Repeat(".b", 100000) + "();",
        "lambdas-max" => "var f = " + Repeat("x=>", 500000) + "x;",
        "generics-max" => Repeat("A<", 600000) + "int" + new string('>', 600000) + " v = null;",
        "plus-chain-max" => "int r = " + Repeat("1+", 1_000_000) + "1; Go(null, null);",
        "member-chain-max" => "a" + Repeat(".b", 900000) + "();",
        "call-chain" => "a" + Repeat(".b()", 20000) + ";",
        "call-chain-max" => "a" + Repeat(".b()", 300000) + ";",
        "unary-max" => "bool r = " + Repeat("!", 1_900_000) + "true;",
        "ternary-max" => "int r = " + Repeat("a?b:", 500_000) + "1;",
        "assign-max" => "int x; " + Repeat("x=", 900_000) + "1;",
        "nullable-max" => "int" + Repeat("?", 1_900_000) + " v = null;",
        "pointer-max" => "int" + Repeat("*", 1_900_000) + " v = null;",
        "cast-max" => "int r = " + Repeat("(int)", 20_000) + "1;",
        "await-max" => "var r = " + Repeat("await ", 300_000) + "x;",
        "interp-1m" => Interp("$\"{", "}\"", 1_000_000),
        "interp-50k" => Interp("$\"{", "}\"", 50_000),
        "interp-verbatim" => Interp("$@\"{", "}\"", 50_000),
        "interp-verbatim-rev" => Interp("@$\"{", "}\"", 50_000),
        "interp-raw" => Interp("$\"\"\"{", "}\"\"\"", 50_000),
        "interp-raw-double" => Interp("$$\"\"\"{{", "}}\"\"\"", 50_000),
        _ => throw new ArgumentException(shape),
    };

    private static string Interp(string open, string close, int n) =>
        "var s = " + open + new string('(', n) + "1" + new string(')', n) + close + ";";

    // ---------- systematic sweep ----------

    private static readonly string[] SweepPrefixes = ["$", "$$", "$$$", "$@", "@$", "$$@", "@$$", ""];
    private static readonly string[] SweepQuotes = ["\"", "\"\"\"", "\"\"\"\""];
    private static readonly (char Open, char Close)[] SweepBrackets = [('(', ')'), ('[', ']'), ('{', '}'), ('<', '>')];
    private static readonly int[] SweepSizes = [100_000, 1_000_000];

    /// <summary>
    /// Every combination of string prefix, quote count, hole brace count, bracket kind, nest size and nest mode
    /// (a bare run of one bracket, or a bracket and a 1 repeated so no run of equal characters shows).
    /// </summary>
    public static readonly IReadOnlyList<SweepCase> Sweep = BuildSweep();

    public sealed record SweepCase(string Prefix, string Quote, int Braces, char Open, char Close, int Size, bool Alternating)
    {
        /// <summary>Length of <see cref="Text"/>, computed without building it.</summary>
        public long Length => 21 + Prefix.Length + 2 * Quote.Length + 2 * Braces + (Alternating ? 3L : 2L) * Size + 1 + 3;

        public string Name => $"{Prefix}|{Quote}|{Braces}|{Open}|{Size}|{(Alternating ? "alt" : "run")}";

        public string Text()
        {
            var open = new string('{', Braces);
            var close = new string('}', Braces);
            var nest = Alternating
                ? Repeat(Open == '<' ? "a<" : Open + "1", Size) + "1" + new string(Close, Size)
                : new string(Open, Size) + "1" + new string(Close, Size);
            return "class C { string x = " + Prefix + Quote + open + nest + close + Quote + "; }";
        }
    }

    private static List<SweepCase> BuildSweep()
    {
        var cases = new List<SweepCase>();
        foreach (var prefix in SweepPrefixes)
            foreach (var quote in SweepQuotes)
                for (var k = 1; k <= 4; k++)
                    foreach (var (open, close) in SweepBrackets)
                        foreach (var size in SweepSizes)
                            foreach (var alternating in new[] { false, true })
                            {
                                var sweepCase = new SweepCase(prefix, quote, k, open, close, size, alternating);
                                if (sweepCase.Length < 2 * 1024 * 1024) cases.Add(sweepCase);
                            }
        return cases;
    }

    public static string Source(string body) =>
        "namespace P { public partial class Page { protected void Go(object s, System.EventArgs e) { " + body + " } } }";

    private static string Repeat(string unit, int count) => new StringBuilder(unit.Length * count).Insert(0, unit, count).ToString();
}
