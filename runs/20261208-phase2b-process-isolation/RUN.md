# Run: phase2b-process-isolation

Phase:   done (resumed 2026-12-09)
Level:   L1
Started: 2026-12-08

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| S1 | 1 | Isolation library, protocol, ProcessAnalyzer, WorkerHost, test worker, tests | src/CodeAtlas.Isolation, tests/CodeAtlas.Isolation.Tests, tests/CodeAtlas.Isolation.TestWorker, CodeAtlas.slnx | done | 41 tests pass (protocol 22, WorkerHost 5, ProcessAnalyzer 14), 0 warnings, no orphan process (orchestrator reran). Red-first by assertion shown. Note: WireJson duplicates Core Canonical (internal); byte-equality test guards drift. Nit: stderr tail capped in chars. |
| S2 | 2 | CLI wiring, flags, end-to-end tests, hang repro | src/CodeAtlas.Cli, tests/CodeAtlas.Cli.Tests | done | 898 tests pass (orchestrator ran; Mcp 31, Linkers 23, Core 181, Isolation 41, Scanner 64, Web 185, Cli 86, CSharp 287), 0 warnings; anchor web-js 38eb9a9e… isolated and --in-process (orchestrator ran); agent reports csharp-mixed ffdbc731…, hang repro 400,035 bytes: in-process >60 s, isolated --deadline 5 = 5.15 s exit 0 with isolation.worker-timeout; no orphan worker. Weak: cancel test red only because worker exited at once; --deadline with --in-process is silently ignored. |
| V1 | 3 | verify | - | done | see S2 (orchestrator ran full suite and anchors) |
| R | 4 | spec review (haiku/high) and quality review (sonnet/medium) | - | done | Spec: ship with notes (no exit test NOT MET). Quality: ship with notes; F1 important (host killed by SIGKILL or SIGTERM to its pid leaves the worker running forever; proven by experiment by both reviewers), F2 nit (grandchild keeps stdout open: valid answer lost), F3 nit (limits are silent; BRIEF said whole analysis, CONTRACT said per analyzer: BRIEF fixed), F4 nit (missing pipe tests). Spec notes: literals outside text classes, --deadline with --in-process ignored, WireJson copy of Canonical. |
| FX1 | 5 | fix F1, deadline+in-process, texts, pipe tests | src/CodeAtlas.Isolation, src/CodeAtlas.Cli, tests/CodeAtlas.Isolation.Tests, tests/CodeAtlas.Isolation.TestWorker, tests/CodeAtlas.Cli.Tests | done | 905 tests pass, 0 failed (orchestrator ran). Orchestrator experiment on the 400 KB hang repro: SIGKILL to the host pid leaves 0 workers after 2 s; SIGTERM to the host gives host exit 143 and 0 workers. Agent reports: HostWatcher polls 500 ms, 7 new tests, one flaky old test (Deadline_bounds_are_accepted) made load-proof. macOS only. |
| R2 | 6 | quality re-review (sonnet/medium) | - | stopped | Stopped by the user on 2026-12-08 16:24 before a verdict. No review result. |
| R2b | 7 | quality re-review rerun (sonnet/medium, fresh agent, resumed 2026-12-09) | - | done | Verdict: ship with notes. F1 fixed on macOS (SIGKILL test at ProcessAnalyzerTests.cs:200-227, SIGTERM test at IsolationCliTests.cs:155-164). 1 important finding, Linux only, read-only, not proven (HostWatcher.cs:32 exact StartTime compare); 6 nits. All recorded as follow-ups in knowledge/decisions.md. |
| V2 | 8 | verify after resume | - | done | Orchestrator ran: `dotnet test CodeAtlas.slnx` 905 pass, 0 failed (Mcp 31, Core 181, Web 185, Isolation 44, Scanner 64, Linkers 23, Cli 90, CSharp 287). Anchors csharp-mixed ffdbc731...4ea4 and web-js 38eb9a9e...3198 equal isolated and --in-process. Hang repro 400,035 bytes in a project: `--deadline 5` exit 0, 5.28 s, 1 isolation.worker-timeout, 0 workers after exit (second run). |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit test 1 to 6; CONTRACT.md; groups disjoint |
| protection | pass | L1, no push, no commit |
| evidence | pass | V2: 905 tests, anchors, hang repro, no orphan. Docs impact: knowledge/decisions.md (ADR-003 section, run 3 hang marked closed), knowledge/workspace.md (Isolation project, CLI flags, invariant). |
| second-opinion | pass | R (spec: ship with notes; quality: ship with notes) and R2b (quality: ship with notes). No block verdict. Reviewers were not the authors. |
| report | pass | REPORT.md written; curate added the ADR-003 section and 3 workspace.md edits; no scripts/check-run.mjs installed (adoption.md), so no checker ran. |

## Decisions
- One worker per analyzer per scan (IDs depend on the whole work order). Partial results after a kill are a follow-up.

## Stopped

- 2026-12-08 16:24: the user asked to stop. R2 agent stopped, no verdict. No report written; run not done and not blocked. State: S1, S2, V1, R, FX1 done (905 tests pass). Open: R2 re-review, REPORT.md, knowledge curation (ADR-003 text in decisions.md).

## Resumed

- 2026-12-09 09:25: resumed on the recorded state. Ran R2b, V2, curation, report. One transient `__worker` process was seen once during the first hang repro while the R2 agent ran its own tests; two later checks showed 0 workers. Not proven as an orphan of the scan.
