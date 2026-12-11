# Brief: process isolation of analyzers (ADR-003)

Goal:     A scan never hangs or crashes because of one hostile or broken source file. Each analyzer runs in a child process that the host can kill.
Type:     feature
Level:    L1 (edits, tests, local work; no commit unless asked; never push)
Delegation: orchestrator plus writer, reviewer subagents (model and effort set per call)
Owner choices (user, 2026-12-08): "Move on to process isolation" (after run 4 ended blocked on the linker node conflict; that defect stays open and is NOT in this run).

## Exit test (observable)
1. The proven hang repro (`class A{ void M(){ var y=a` + `<b>a`x100000 + `<b>(c);}}`, WebForms code-behind variant too) ends within the scan deadline plus 5 s. `scan` exits 0, writes a snapshot, and the snapshot has diagnostic `isolation.worker-timeout` for the analyzer. The other analyzers' facts are present.
2. A worker that crashes (non-zero exit, stack overflow, killed by signal) gives `isolation.worker-crashed` and the scan continues.
3. A worker that returns garbage or an oversized answer gives `isolation.worker-protocol` and the scan continues.
4. Ctrl+C or the cancel token kills the child process tree; exit code 130; no orphan process stays.
5. Isolated and in-process scans of `fixtures/csharp-mixed` and `fixtures/web-js` give the same snapshot IDs as the anchors (`ffdbc731…4ea4`, `38eb9a9e…3198`). The default mode is isolated.
6. `scan --in-process` keeps the old behaviour (debug and test seam). All 842 existing tests still pass; new tests are red first.

## Scope in
- New project `CodeAtlas.Isolation`: wire protocol (JSON), `ProcessAnalyzer : IAnalyzer`, worker entry, process-tree kill, limits.
- CLI: hidden worker subcommand, `--in-process`, `--deadline <seconds>` per analyzer worker run (default 300; the CONTRACT is authoritative), per-analyzer worker memory cap watch, diagnostics, texts in text classes.
- Tests (including a fake hostile analyzer worker), knowledge/decisions.md ADR-003 text.

## Scope out
- Partial results from a killed worker (progress protocol, retry without the hanging project). Recorded as follow-up.
- Linker conflict defect F1 and nits N1 to N5 (separate run).
- Sandboxing (file system, network), containers, Windows/Linux verification, pooled long-lived workers.

## Assumptions (recorded, reversible)
- One worker process per analyzer per scan. A killed worker loses that analyzer's output for this scan. Reason: C# project names and IDs depend on the whole work order, so splitting by project would change IDs.
- The worker is the same executable as the CLI (`Environment.ProcessPath`; when that is `dotnet`, use `dotnet <entry dll>`), with the hidden argument `__worker <analyzerId>`.
- Transport: the WorkOrder as one JSON document on the worker stdin; the answer as the canonical JSONL of the fragment on stdout, then a final status line. Stderr is ignored except for a capped tail kept for diagnostics.
- Analyzer versions and snapshot input keys do not change, so anchors stay the same.
