# Brief: phase1-hardening

Goal:        A CodeAtlas developer scans a repository with hostile content (deep nesting, huge ignore file, deep project XML) and the scan ends with diagnostics inside a bounded time, never a crash, and any scan can be cancelled.
Type:        bug
Deliverable: repo change in src/ and tests/ of CodeAtlas.slnx; knowledge/decisions.md updated (entry criteria closed)
Exit test:   1) `dotnet test CodeAtlas.slnx` green, 0 warnings. 2) Each proven defect has a red-then-green test that reproduces the exact experiment: (a) a .cs file with `return ` + 50000 `(` + `1` + 50000 `)` scans without process death and gives a diagnostic; (b) a csproj with `<a>` nested 200000 deep (1.2 MB) scans in under 5 s with SCAN001; (c) a .gitignore with 25000 rules plus 3000 files scans in under 10 s with a diagnostic. 3) A cancelled token stops `IAnalyzer.Analyze` promptly (test). 4) Regression anchor: `dotnet run --project src/CodeAtlas.Cli -- scan fixtures/csharp-mixed --out <dir>` still prints 84581ae8537aadc9f76befe69b4b7cd5e88a034cdc6a0c556c6b7eafa7bc368f on this machine (runtime 10.0.8), so normal input gives identical output. 5) Fresh quality review: no important defect proven by experiment.
Level:       L1
Delegation:  readers+writers
Constraints: No push, no commit. One writer per path. Analyzer version strings stay `0.1.0` so the anchor holds (behaviour changes only on hostile input; record this). Follow runs/20261207-phase0-csharp-skeleton/CONTRACT.md. No new public breaking change except the agreed IAnalyzer parameter.

## Scope

In:
1. `IAnalyzer.Analyze(WorkOrder order, CancellationToken cancellationToken = default)` in Core; both analyzers check the token between projects, files and members; the CLI passes its token (orchestrator edit).
2. Uncatchable stack overflow in Roslyn parsing: per-file size cap (2 MiB) and a cheap linear bracket-depth pre-check (cap 1000) before parsing, a diagnostic and the file skipped; parse and compile on a dedicated thread with a large stack (256 MiB); catch `InsufficientExecutionStackException` into a diagnostic. Applies to CSharpAnalyzer.ParseSources and WebFormsAnalyzer.CompileOf. Also try hostile shapes: 50000 nested `{`, nested lambdas, nested generics, a 200000-term `+` chain, a 100000-link member-access chain. None may kill the process.
3. csproj and packages.config: file size cap 1 MiB, `MaxCharactersInDocument`, depth cap 100 through a streaming pre-pass; over a cap gives SCAN001 or SCAN002 and kind Unknown, in bounded time.
4. `.gitignore`: rule cap 1000 (extra rules ignored, one diagnostic), so the cost stays bounded; optional scan-wide deadline in `ScanOptions` (default none).

Out: process isolation of analyzers, Linux/Windows runs, `.gitignore` semantics (`**`, classes, negation), WebForms handler recall, schema bump, new language analyzers, performance work on large repos beyond the caps.

## Source

- knowledge/decisions.md section "Phase 1 entry criteria"
- Third re-review of run 20261207-phase0-csharp-skeleton (experiments with exact inputs)
