# Report: phase1-hardening

Goal:   Scanning hostile repositories ends with diagnostics in bounded time, never a crash, and a scan can be cancelled.
Type:   bug
Level:  L1
Phase reached: review (third quality review). Run ended **blocked**.

## Result

Crashes are closed. The time guarantee is not. One proven defect remains: a Roslyn bind call that never checks the cancellation token is not stopped by the per-project bind budget.

## Slices

| # | Slice | Result |
| --- | --- | --- |
| 1 | Core `IAnalyzer` token, analyzer caps, large-stack thread | done |
| 2 | Scanner: csproj and packages.config caps, `.gitignore` rule cap | done |
| 3 | CLI passes the token | done |
| 4 | Spec review and quality review | quality: block (interpolation hole) |
| 5 | Fix round 1 | done |
| 6 | Re-review | block (`$$"{{` desync, quadratic `#if`, `#elif`, raw string) |
| 7 | Fix round 2: context-free backstop, sweep, parse budget, directive and raw-line caps | done |
| 8 | Re-review 3 | block (bind hang that ignores the token) |

## Evidence

- `dotnet test CodeAtlas.slnx`: 333 passed (Core 35, Mcp 31, Cli 30, Scanner 58, Analyzers.CSharp 179), 0 warnings. I ran it myself.
- Anchor `scan fixtures/csharp-mixed` prints `84581ae8537aadc9f76befe69b4b7cd5e88a034cdc6a0c556c6b7eafa7bc368f`. Unchanged.
- Exit-test experiments through the real CLI: (a) 50,000 parentheses 0.2 s with `csharp.source-too-deep`; (b) csproj 200,000 deep 0.1 s with SCAN001; (c) `.gitignore` 25,000 rules 1.1 s with SCAN010; cancelled scan exits 130 within 0.3 s.
- Every shape from reviews 1 and 2 ends in 0.1 to 0.8 s with a diagnostic. A sweep of 1,152 generated combinations all exit 0 (slowest 130 ms).
- Review 3 (about 100 scans): no crash. Held: parse and recursion shapes at 3,990 and 100,000 depth, watchdog and 8-worker cap, realistic generated code, WebForms 5,000 controls, 300 projects (7.4 s), snapshot ID of a `parse-timeout` file stable over 5 runs.
- Docs impact: knowledge/decisions.md and adoption.md updated.

## Blocked

Gate second-opinion failed three times. The third verdict is `block` for one important finding, proven by the reviewer and reproduced by me:

- Input: `class A{ void M(){ var y=a` + `<b>a` x 100,000 + `<b>(c);}}` in a 400,035-byte file with a `.csproj`.
- Result: the CLI runs until killed. I stopped it at 100 s with no snapshot. The reviewer measured 222 s standalone. At x50,000 the scan took 59.5 s and ended with exit 0 and no `bind-timeout`.
- Second shape: 60,000 local functions. `bind-timeout` fired, but the scan ended at 116 s (56 s late). 100,000 local functions ran over 6 minutes.
- Cause: `CSharpAnalyzer.ForEachProject` (`CSharpAnalyzer.cs:143-170`) and `RoslynGuard.RunOnLargeStack` (`RoslynGuard.cs:429-461`). The bind budget works only by token, and one Roslyn call that never checks the token cannot be interrupted. The WebForms path has the same weakness.

**What would unblock:** a new run that runs bind in a child process with a hard kill (ADR-003). A cheaper partial fix is an abandonable bind worker plus a scan-level `ScanOptions.Deadline`. Bind shares mutable state, so the worker route is weaker than isolation.

## Assumptions

- Review standard agreed before the work: `block` only for an important finding proven by experiment or traced scenario.
- Analyzer version strings stayed `0.1.0` so the anchor holds. Hostile input now gives new diagnostics under the same version.
- A time budget makes the snapshot ID machine-dependent for borderline hostile input (a bind cut at the budget keeps what it emitted).

## Shipped

Nothing was committed or pushed (L1; no commit requested). Changes are in the working tree: Core, Scanner, Analyzers.CSharp, Cli, tests.

## Cost

About 14 agents (3 writers, reviewers per round, spec review). 2 gate retries.

## Curated

- knowledge/decisions.md: phase 1 section rewritten with the backstops, budgets, accepted false positives, residual risks and the blocked outcome.
- knowledge/adoption.md: test count 333.

## Not verified

- Linux, musl and Windows.
- SIGINT during an uninterruptible bind through the CLI cancellation path (read from code only).
- Cancellation racing the budget.
- Memory use on 200 large files (12.3 GB RSS seen in review 1; no cumulative budget exists).
- Reviewer nits 3 to 6 (see decisions.md).
