using System.Diagnostics;
using System.Text.RegularExpressions;

namespace CodeAtlas.Analyzers.CSharp.Tests;

/// <summary>Runs this test assembly as a child process (see <see cref="Program"/>), so a crash is a failed assertion and not a dead test host.</summary>
internal static class ChildProcess
{
    /// <summary>One `RESULT` line printed by a child case.</summary>
    public sealed record CaseResult(string Name, long Milliseconds, string CSharpCodes, string WebFormsCodes);

    public sealed record Outcome(int ExitCode, bool TimedOut, IReadOnlyList<CaseResult> Results, string LastBegin, string Text);

    public static Outcome Run(int timeoutMs, params string[] args)
    {
        var psi = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
        psi.ArgumentList.Add(typeof(ChildProcess).Assembly.Location);
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            process.Kill(true);
            return new Outcome(-1, true, [], "", "");
        }
        process.WaitForExit();
        var text = stdout.Result;
        var results = Regex.Matches(text, @"RESULT name=(?<name>.*) ms=(?<ms>\d+) cs=\[(?<cs>[^\]]*)\] wf=\[(?<wf>[^\]]*)\]")
            .Select(m => new CaseResult(m.Groups["name"].Value, long.Parse(m.Groups["ms"].Value), m.Groups["cs"].Value, m.Groups["wf"].Value))
            .ToList();
        var lastBegin = text.Split('\n').LastOrDefault(l => l.StartsWith("BEGIN ", StringComparison.Ordinal))?.Trim() ?? "";
        var err = stderr.Result;
        return new Outcome(process.ExitCode, false, results, lastBegin, text.Trim() + " | stderr: " + (err.Length <= 300 ? err : err[..300]));
    }
}
