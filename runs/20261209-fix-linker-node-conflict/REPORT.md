# Report: fix-linker-node-conflict

Outcome: DONE (level L1, type bug). Nothing committed, nothing pushed.

## Cause
`LinkerRunner.Run` merged each linker fragment with strict `GraphBuilder.Build()` (`src/CodeAtlas.Core/Linking.cs:23`). A node Id made by an analyzer and by a linker with different content threw `GraphConflictException`; `scan` exited 1 with no snapshot. Proven by the red repro (aspx `Inherits="http GET /api/x"` plus JS `fetch('/api/x')`).

## Fix
- `LinkerRunner.Run` uses `BuildLenient` and returns `(Graph, ConflictedIds)`. The first producer wins.
- `CliApp.Scan` merges analyzer and linker conflicts (sorted, once per Id) into the existing `scan.node-conflict` diagnostics. Exit 0, snapshot written.
- Changed files: `src/CodeAtlas.Core/Linking.cs`, `src/CodeAtlas.Cli/CliApp.cs`, `tests/CodeAtlas.Core.Tests/LinkerRunnerTests.cs`, `tests/CodeAtlas.Cli.Tests/LinkerConflictTests.cs` (new).

## Exit test
| # | Result | Evidence |
| --- | --- | --- |
| 1 CLI repro: exit 0, one `scan.node-conflict` | pass | Red: 3 new CLI tests failed with the abort message. Green after the fix. Real binary: exit 0 isolated and `--in-process`. |
| 2 Core: conflict returns Id, no throw | pass | Red by compile error (new tuple API); green after the fix; edge guard test added after review. |
| 3 Full suite, 0 warnings | pass | 910 tests (905 before). |
| 4 Anchors unchanged | pass | `ffdbc731...4ea4`, `38eb9a9e...3198` (orchestrator ran). |
| 5 Docs impact | pass | decisions.md, workspace.md, phase 2 RUN.md pointer line. |

## Review
Spec (haiku/high): ship with notes. Quality (sonnet/medium): ship with notes, no path that aborts or loses data.

## Open follow-ups
- `GraphBuilder` keeps `_conflict` and `_conflicted` for one fact (nit, `Graph.cs:49-58`).
- `CliHarness` has no pipeline overload; two new tests build their own writers (nit).
- Nits N1 to N5 of run 20261208-phase2-ucg-core, the Linux `HostWatcher` finding (ADR-003): not touched.
- Run 20261208-phase2-ucg-core keeps its recorded status BLOCKED. A person must decide if it is now accepted.

## Docs impact
knowledge/decisions.md, knowledge/workspace.md, runs/20261208-phase2-ucg-core/RUN.md (one appended line).
