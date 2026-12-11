using System.Diagnostics;
using CodeAtlas.Core;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>
/// Entry point for child-process experiments. A crash of the analysis (stack overflow) kills only this child, so the
/// parent test sees a non-zero exit code.
/// `dotnet TestAssembly.dll hostile NAME` analyses one shape; `dotnet TestAssembly.dll sweep START COUNT` analyses COUNT
/// sweep combinations from START, one RESULT line each, printed before the next case starts so a crash names its case.
/// </summary>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "hostile") return RunCases([(args[1], HostileShapes.FileText(args[1]))]);
        if (args.Length == 2 && args[0] == "raw") return RunRaw(args[1]);
        if (args.Length == 3 && args[0] == "sweep")
        {
            var cases = HostileShapes.Sweep.Skip(int.Parse(args[1])).Take(int.Parse(args[2]));
            return RunCases(cases.Select(c => (c.Name, c.Text())));
        }
        return 0;
    }

    /// <summary>Parses and binds a shape with Roslyn alone on the analyzer's large-stack thread: no pre-parse check, no budget.</summary>
    private static int RunRaw(string name)
    {
        var text = HostileShapes.FileText(name);
        var watch = Stopwatch.StartNew();
        Console.WriteLine("BEGIN " + name);
        Console.Out.Flush();
        var diagnostics = RoslynGuard.RunOnLargeStack(() =>
        {
            var tree = Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(text);
            // concurrentBuild off: like the analyzer, bind on this thread (the 256 MiB one), not on pool threads with small stacks.
            var options = new Microsoft.CodeAnalysis.CSharp.CSharpCompilationOptions(Microsoft.CodeAnalysis.OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false);
            var compilation = Microsoft.CodeAnalysis.CSharp.CSharpCompilation.Create("x", [tree], CSharpAnalyzer.CoreReferences.Value, options);
            var model = compilation.GetSemanticModel(tree);
            var count = model.GetDiagnostics().Length;
            foreach (var call in tree.GetRoot().DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.InvocationExpressionSyntax>()) Microsoft.CodeAnalysis.CSharp.CSharpExtensions.GetSymbolInfo(model, call);
            return count;
        }, CancellationToken.None);
        Console.WriteLine($"RESULT name={name} ms={watch.ElapsedMilliseconds} cs=[diagnostics={diagnostics}] wf=[]");
        return 0;
    }

    private static int RunCases(IEnumerable<(string Name, string Text)> cases)
    {
        foreach (var (name, text) in cases)
        {
            Console.WriteLine("BEGIN " + name);
            Console.Out.Flush();
            var exit = RunCase(name, text);
            if (exit != 0) return exit;
        }
        return 0;
    }

    private static int RunCase(string name, string text)
    {
        using var repo = new TempRepo()
            .Write("P/Page.aspx", "<%@ Page CodeBehind=\"Page.aspx.cs\" Inherits=\"P.Page\" %>\n<asp:Button runat=\"server\" ID=\"B\" OnClick=\"Go\" />")
            .Write("P/Page.aspx.cs", text)
            .Project("P/P.csproj", "P", ["P/Page.aspx.cs"]);
        var order = repo.Order();
        var watch = Stopwatch.StartNew();
        try
        {
            var cs = new CSharpAnalyzer().Analyze(order);
            var wf = new WebFormsAnalyzer().Analyze(order);
            Console.WriteLine($"RESULT name={name} ms={watch.ElapsedMilliseconds} cs=[{Codes(cs)}] wf=[{Codes(wf)}]");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"RESULT name={name} ms={watch.ElapsedMilliseconds} EXCEPTION {ex.GetType().Name}");
            return 3;
        }
    }

    private static string Codes(GraphFragment f) => string.Join(",", f.Diagnostics.Select(d => d.Code).Distinct().Order());
}
