# Run 20261208-phase1-hardening

Phase:   blocked (report written)
Started: 2026-12-08 08:40
Level:   L1

## Slices

| # | Group | Role | Slice | Files | Check | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | G1 | writer | Core IAnalyzer ct + analyzers: caps, big-stack thread, cancellation | src/CodeAtlas.Core/**, tests/CodeAtlas.Core.Tests/**, src/CodeAtlas.Analyzers.CSharp/**, tests/CodeAtlas.Analyzers.CSharp.Tests/** | `dotnet test` Core.Tests and Analyzers.CSharp.Tests | done | orchestrator re-ran: Core 35, Analyzers 61 passed. Hostile shapes before/after in a child process (parens 50k and generics 50k crashed exit 134; member chain threw; blocks/lambdas silent). Added generic-looking counter and syntax-depth cap 5000 beyond the brief (extra shapes crashed or went quadratic). Seam tests partly written after code (red shown by mutation) |
| 2 | G1 | writer | Scanner: csproj/packages.config caps, .gitignore rule cap | src/CodeAtlas.Scanner/**, tests/CodeAtlas.Scanner.Tests/** | `dotnet test tests/CodeAtlas.Scanner.Tests` | done | orchestrator re-ran: Scanner 56 passed (was 46). Real time-guard reds: csproj 200k deep, packages.config 200k deep, 25k-rule gitignore. Optional ScanOptions.Deadline not added |
| 3 | G2 | writer | CLI: pass ct to Analyze (orchestrator, 1 line) | src/CodeAtlas.Cli/CliApp.cs | `dotnet test CodeAtlas.slnx` | done | 213 tests passed (Core 35, Mcp 31, Cli 30, Scanner 56, Analyzers 61), 0 warnings; anchor 84581ae8...368f unchanged (also from a copy); exact experiments via CLI: (a) 0.2 s csharp.source-too-deep, (b) 0.1 s SCAN001, (c) 1.1 s SCAN010 |
| 4 | G3 | reader | spec review (haiku) and quality review (sonnet), fresh | none | verdicts | done | spec: ship with notes (213 tests; 3d packages.config kind stays ClassLibrary by design; depth-pass guard test wanted; decisions.md not yet updated). quality: BLOCK: 1 important proven (2.0 MB .cs with 1,000,000 parentheses in a `$"{...}"` hole: pre-check skips the string, Roslyn lexes the hole as code, stack overflow exit 134; 50,000 in a hole = 75 s), 4 nits proven (cost at nesting cap, no memory budget, generic counter false positives, untested abandoned worker) |
| 5 | G4 | writer | fix: interpolation holes in pre-check, hole length cap, generic counter reset and message, depth-pass guard tests | src/CodeAtlas.Analyzers.CSharp/**, tests/CodeAtlas.Analyzers.CSharp.Tests/**, tests/CodeAtlas.Scanner.Tests/** | `dotnet test` Analyzers.CSharp.Tests and Scanner.Tests | done | orchestrator re-ran: Analyzers 80 (was 61), Scanner 58 (was 56), 0 warnings. Real reds: interp-1m crash exit 134, 5 shapes hung 30 s, hole-length and generic-counter false positives. Orchestrator experiments with real files (first attempt invalid: shell arg limit gave a 0-byte file, redone via Python): exact 2,000,030-byte file 0.2 s diagnostic; 12 variants none crashed, all <= 1.0 s. Anchor unchanged |
| 6 | G5 | reader | re-review (fresh quality reviewer, narrow) | none | verdict | done | BLOCK (round 2): 3 important proven. (1) `$$"{{` + 1M parens, 2,000,067 B: pre-check treats `$$"` as `$"`, skips `{{` as an escape, stack overflow rc=-6; same with `$$@"{{` and `[`; (2) same root cause, 100k parens `$$"{{` hangs > 120 s; (3) quadratic Roslyn cost with no brackets: `#if` nest 1.3 MB, `#elif` ladder 800 KB, unindented raw string 1.8 MB, all > 120 s. 3 nits (12 s for 50k `a<b,c>(d)`, 5 s 200k base list, slow tiny members). 25+ other shapes held; realistic code and a 1.58 MB generated file clean; anchor held |
| 7 | G6 | writer | fix r2: context-free depth backstop, systematic sweep test, per-file parse time budget, directive and raw-string line caps | src/CodeAtlas.Analyzers.CSharp/**, tests/CodeAtlas.Analyzers.CSharp.Tests/** | `dotnet test tests/CodeAtlas.Analyzers.CSharp.Tests` | done | orchestrator re-ran: Analyzers 179 (was 80), Scanner 58, Core 35, Mcp 31, Cli 30 = 333 passed, 0 warnings. Real reds in child process (exit 134 stack overflow for `$$\"{{` 1M, 30 s hang guard for 100k, #if nest, #elif, raw lines, 200k bases). Sweep: 1,152 generated combinations all exit 0, slowest 130 ms; sweep found a<x100k desync, fixed. Orchestrator ran the reviewer's exact inputs with Python-written files: all 0.2-0.8 s, diagnostics, no crash; 50k generic calls 2.8 s analysed. Anchor unchanged. Several new tests never red naturally (proved by mutation) |
| 8 | G7 | reader | re-review 3 (fresh quality reviewer). A third gate failure marks the run blocked | none | verdict | done | BLOCK (round 3): 1 important proven, 5 nits. A bind call that ignores the token is not stopped by the per-project budget. Reviewer: 400 KB `a<b>a<b>...(c)` x100k ran 222 s standalone; x50k 66 s; 60k local functions: `bind-timeout` fired 56 s late. Orchestrator reproduced with Python-written files through the real CLI: x50k 59.5 s exit 0, no `bind-timeout`; x100k killed by `timeout 100`, no snapshot written. About 100 other scans held (parse and recursion shapes at 3,990 and 100,000 depth, watchdog, false positives, WebForms, 300 projects 7.4 s, determinism of parse-timeout). Reviewer: in-process hardening cannot give a never-hang guarantee |

Role: `writer` edits files; `reader` explores, reviews or audits and edits nothing.

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | exit test in BRIEF.md; groups disjoint |
| protection | pass | no protected paths; no push, no commit |
| evidence | pass | orchestrator: 333 tests passed, 0 warnings; anchor unchanged; reviewer inputs held except the bind shapes |
| second-opinion | fail | quality review: block three times (interpolation hole; `$$"{{` desync plus quadratic line shapes; bind hang that ignores the token). Third failure: run blocked |
| report | pass | REPORT.md written; knowledge/decisions.md and adoption.md curated |

## Decisions and assumptions

- Type bug: the three defects are proven by experiment | reversible: yes
- Large-stack thread plus pre-checks instead of a child process | because process isolation needs a transport (ADR-003) and is out of scope; the pre-check removes the known crash and the thread plus catch is the safety net | reversible: yes
- Analyzer versions stay `0.1.0` | because the regression anchor needs it; output for normal input is identical | reversible: yes
- Root-cause decision for round 2: the string-aware pre-check is a heuristic and reviews keep finding desyncs. Add two independent backstops: a context-free bracket-depth counter that ignores string and comment rules (stops crashes even if the state machine is wrong), and a per-file parse time budget with abandoned-worker cap (stops hangs). Add a systematic sweep test over prefixes, quote counts, brace counts and bracket kinds, not point fixes. Process isolation (ADR-003) stays the only complete defence and is out of scope in the brief; if this round is blocked, recommend it as the next run | reversible: yes
- Deferred from the quality review (nits): cost at the nesting cap (30 s for a 2 MB file at 1000 nesting; consider cap 200-300 or a default scan deadline), no cumulative source/memory budget (200 files x 1.6 MB = 12.3 GB RSS), per-directory .gitignore multiplication untested, abandoned-worker memory untested. Recorded in knowledge/decisions.md | reversible: yes
- packages.config breach keeps the csproj-derived kind (not Unknown); brief reworded | because the csproj itself is valid | reversible: yes
- Review standard agreed before the review: `block` only for an important finding proven by experiment or a concrete traced scenario | reversible: no

## Blocked

- 2026-12-08: gate second-opinion failed a third time. Open defect: a Roslyn bind call that never checks the cancellation token is not stopped by the 60 s per-project budget (400 KB `a<b>` shape, 222 s; 60k local functions, 116 s). Unblock: a new run that moves bind onto an abandonable worker or onto a child process with a hard kill (ADR-003), plus a scan-level deadline. Not done here because the brief put process isolation out of scope.

## Retries

- gate second-opinion | attempt 1 | quality verdict block; fix slice 5 and re-review slice 6
- gate second-opinion | attempt 2 | quality verdict block; fix slice 7 and re-review slice 8. Third failure marks the run blocked

## Cost

- agents started: about 14 (3 writers for fix rounds, 2 reviewers per round, spec review, re-reviews)
- retries: 2 (gate second-opinion)
