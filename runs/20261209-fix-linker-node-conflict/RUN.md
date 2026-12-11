# Run: fix-linker-node-conflict

Phase:   done
Level:   L1
Started: 2026-12-09

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| D | 1 | diagnose (cause) | - | done | Cause at src/CodeAtlas.Core/Linking.cs:23 (strict `builder.Build()`), proven by the red CLI repro: aspx `Inherits="http GET /api/x"` plus JS `fetch('/api/x')` gave `Scan failed: Node 'ext::http GET /api/x' was added twice with different content.` (orchestrator ran). |
| B1 | 2 | fix: LinkerRunner.Run uses BuildLenient and returns (Graph, ConflictedIds); CliApp.Scan merges conflicts | src/CodeAtlas.Core/Linking.cs, src/CodeAtlas.Cli/CliApp.cs, tests/CodeAtlas.Core.Tests/LinkerRunnerTests.cs, tests/CodeAtlas.Cli.Tests/LinkerConflictTests.cs | done | Red first: 3 new CLI tests failed with the abort message; Core test red by compile error (new tuple API). Green: 909 pass, 0 failed, 0 warnings (905 before: +1 Core net, +3 Cli). One of my own Core assertions was wrong (record equality on facets dictionary by reference); fixed to compare `Canonical.Line`. |
| V1 | 3 | verify | - | done | Orchestrator: full suite 909 pass. Anchors csharp-mixed ffdbc731...4ea4 and web-js 38eb9a9e...3198 unchanged. Real CLI on the F1 repro: exit 0 isolated and `--in-process`, one `scan.node-conflict` for `ext::http GET /api/x`, stderr `Repaired 1 element(s)`. |
| R | 4 | spec review (haiku/high) and quality review (sonnet/medium), fresh, parallel | - | done | Spec: ship with notes (exit test 1 and 2 MET, 3 and 4 accepted from orchestrator, no vacuous test, only caller is CliApp.cs:248). Quality: ship with notes (no path that aborts or loses data; 4 nits: duplicate `_conflict`/`_conflicted` in Graph.cs, no test for edges of the losing fragment, stale doc comment, harness duplication). |
| FX1 | 5 | nits 2 and 3 (edge guard test, doc comment) | tests/CodeAtlas.Core.Tests/LinkerRunnerTests.cs, src/CodeAtlas.Cli/CliApp.cs | done | Orchestrator: 910 pass, 0 failed, 0 warnings. The new test is a guard (green at once, not red first). Nits 1 and 4 left as follow-ups. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit test 1 to 5; one writer per path |
| protection | pass | L1, no push, no commit; no protected paths |
| evidence | pass | V1 and FX1: 910 tests, anchors, real CLI repro. Docs impact: knowledge/decisions.md (F1 closed), knowledge/workspace.md (conflict invariant), runs/20261208-phase2-ucg-core/RUN.md (pointer line). |
| second-opinion | pass | R: spec and quality both ship with notes; no block. Reviewers were not the author. |
| report | pass | REPORT.md written; curate: decisions.md and workspace.md updated. No scripts/check-run.mjs installed, so no checker ran. |

## Decisions
- On a linker conflict the earlier producer wins (same rule as analyzers). `LinkerRunner.Run` return type changed; its only caller is `CliApp.Scan`.
