# Brief: fix linker node conflict (F1 of run 20261208-phase2-ucg-core)

Goal:        A node Id produced by a linker and by an analyzer with different content no longer aborts the scan. The scan keeps the first node, reports `scan.node-conflict`, writes a snapshot, exits 0.
Type:        bug
Level:       L1 (edits, tests, local work; no commit; never push)
Delegation:  orchestrator edits (small, local); fresh reviewers (spec: haiku/high, quality: sonnet/medium)
Owner choice (user, 2026-12-09): "Fix the linker defect F1". Nits N1 to N5 are NOT in this run.

## Cause (from the phase 2 R3 review, to re-prove)
`LinkerRunner.Run` (`src/CodeAtlas.Core/Linking.cs:23`) merges each linker fragment with strict `GraphBuilder.Build()`. A conflicting node Id throws `GraphConflictException`; `scan` exits 1 with no snapshot.

## Exit test
1. Red first: a CLI test with an aspx `Inherits="http GET /api/x"` and a JS `fetch('/api/x')` in one repo fails today (exit 1, `Node 'ext::http GET /api/x' was added twice`). After the fix: exit 0, snapshot written, one `scan.node-conflict` diagnostic for that Id.
2. Red first: a Core test on `LinkerRunner.Run` with a conflicting linker fragment returns the graph and the conflicted Id instead of throwing.
3. `dotnet test CodeAtlas.slnx` green, 0 warnings (905 before).
4. Anchors unchanged: csharp-mixed `ffdbc731…4ea4`, web-js `38eb9a9e…3198`.
5. Docs impact line: knowledge/decisions.md F1 marked closed.

## Scope in
`src/CodeAtlas.Core/Linking.cs`, `src/CodeAtlas.Cli/CliApp.cs` (merge conflicts), tests in `tests/CodeAtlas.Core.Tests` and `tests/CodeAtlas.Cli.Tests`, knowledge/decisions.md.

## Scope out
Nits N1 to N5, the Linux HostWatcher finding, any commit.

## Assumptions (recorded, reversible)
- Behavior on conflict is the same as for analyzers: the first node wins (the earlier producer), the Id is reported once.
- The change of the `LinkerRunner.Run` return type is allowed: its only caller is `CliApp.Scan`. The old Core test that expects `GraphConflictException` documents the defect and changes with it.
