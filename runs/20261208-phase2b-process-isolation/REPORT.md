# Report: phase2b-process-isolation

Outcome: DONE (level L1). Nothing committed, nothing pushed.

## Exit test
| # | Test | Result | Evidence |
| --- | --- | --- | --- |
| 1 | Hang repro ends at deadline + 5 s, exit 0, `isolation.worker-timeout`, other facts present | pass | Orchestrator: 400,035-byte repro, `--deadline 5`, 5.28 s, exit 0, 1 timeout diagnostic. WebForms code-behind variant: agent test only. |
| 2 | Crash gives `isolation.worker-crashed` | pass | ProcessAnalyzer tests (14) with test worker: crash-exit-7, stack-overflow. |
| 3 | Garbage or oversize gives `isolation.worker-protocol` | pass | Protocol tests (22) and ProcessAnalyzer tests (garbage, flood). |
| 4 | Cancel kills the tree, exit 130, no orphan | pass | Cli tests; FX1 experiment: SIGTERM gives 143, SIGKILL of host leaves 0 workers after 2 s. |
| 5 | Same IDs isolated and in-process; default isolated | pass | Orchestrator ran both fixtures in both modes: ffdbc731...4ea4 and 38eb9a9e...3198. |
| 6 | `--in-process` kept; old tests pass; new tests red first | pass | 905 pass, 0 failed (842 before). Red-first by assertion in S1 and S2 evidence. |

## Gates
plan pass, protection pass, evidence pass, second-opinion pass, report pass. See RUN.md.

## Review
Spec review: ship with notes. Quality review: ship with notes, F1 important (host killed leaves worker), fixed in FX1. Quality re-review R2b: ship with notes.

## Open follow-ups (in knowledge/decisions.md, ADR-003)
- Linux: possible exact `StartTime` compare failure in `HostWatcher.cs:32` (important, unproven). Verified on macOS only.
- Six nits: HostWatcher exception handling, grandchild without watcher, memory cap counts worker pid only, dispose order in ProcessAnalyzer, `ExitHostGone` visibility, stderr tail in chars.
- Not built: partial results from a killed worker.

## Still open outside this run
- Defect F1 and nits N1 to N5 of run 20261208-phase2-ucg-core (linker node conflict at `Linking.cs:23`). This run did not touch them. That run stays BLOCKED.

## Docs impact
knowledge/decisions.md (ADR-003 section; run 3 hang marked closed), knowledge/workspace.md (Isolation row, CLI flags, invariant, open list).
