# Run: jcl-analyzer (first slice)

Phase:   done (report written; commit follows)
Level:   L1 (local commit at end; never push)
Started: 2026-12-11
Basis:   pilot finding F5 (55 unread JCL files in CardDemo); owner "do 1 and 4 now", item 4 after pilot-fixes commit a0d470b

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | JCL analyzer project (tolerant fixed-format parser, job/step/proc/DD facts), scanner .jcl mapping, CLI pipeline registration, JclLinker (program + proc name resolution), fixture jcl-basic, tests (analyzer + linker + scanner) | src/CodeAtlas.Scanner/RepositoryScanner.cs + RepoConfig.cs, src/CodeAtlas.Analyzers.Jcl/**, src/CodeAtlas.Linkers/JclLinker.cs (+LinkerTexts.cs), src/CodeAtlas.Cli/CliApp.cs + CodeAtlas.Cli.csproj, CodeAtlas.slnx, fixtures/jcl-basic/**, tests/CodeAtlas.Analyzers.Jcl.Tests/**, tests/CodeAtlas.Linkers.Tests/**, tests/CodeAtlas.Scanner.Tests/ScannerWebLanguageTests.cs, knowledge/workspace.md | done | Writer: red compile-level (types absent) + scanner mapping fails (evidence/red-w1.txt); green full suite 2,256 (Jcl.Tests 28, LinkerTests 34 total, Scanner 331), build 0 warnings. Fixture ID c6af26b0... isolated = in-process. CardDemo: 55 job nodes, 136 steps, 128 calls edges to 24 program externals, 11 linker references edges, 0 jcl diagnostics, ID 7b345cbd... Deviation: linker version enters the manifest only when the linker emits facts (keeps cobol anchors; http-routes rule differs). Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1-6; one writer slice (coupled paths) |
| protection | pass | new project only; no existing analyzer behavior change; no version bump elsewhere |
| evidence | pass | see Evidence: red then green, build 0 warnings, suite 2,256, fixture ID isolated = in-process, CardDemo measurements reproduced by orchestrator |
| second-opinion | pass | spec ship-with-notes (6/6 exit tests); quality BLOCK (B1 quadratic Unique, B2 comment corruption) fixed in round 1; fresh confirmation PASS (linear ratios, clean externals, anchor reproduced) |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md rows, adoption.md test count 2,263 |

## Assumptions
- A1: no `scripts/` in the repo; trace tool external (`/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`). No `check-run.mjs`; gates by hand.
- A2: JCL identity is upper-case (real JCL is upper-case by convention). Names sanitize to `[A-Z0-9_]` in ids.
- A3: the linker uses `references` edges (same shape as the HTTP linker's `consumes` role but a distinct kind is cleaner in queries; step->program is a reference, not a call by the program). State final choice in code comment — if you choose differently, justify in Output.

## Evidence
- Baseline: HEAD `a0d470b` (pilot fixes commit), tree clean at run start.
- CardDemo baseline (pilot-fixes scan): 330 files, 106 read by COBOL, 55 `.jcl` ignored, snapshot `ca023efe...` with 27 diagnostics.
- Orchestrator (2026-12-11, own commands): build 0 warnings; full suite 2,256 pass, 0 fail (was 2,214). Fixture scan `c6af26b0...` isolated = `--in-process`. CardDemo re-scan: 8,507 nodes, 10,711 edges, 27 diagnostics, snapshot `7b345cbd...`; own count from the snapshot: 55 job nodes, 136 step nodes, 55 jcl file nodes, 24 `ext::jcl:program:*` externals, 11 linker `jcl.program` edges, diagnostics only the pre-existing COBOL codes (26 copy-missing + 1 duplicate-paragraph). Wall time 1.6 s including `dotnet run` startup.

## Second-opinion round 1 (2026-12-11)
- Spec reviewer (fresh): ship-with-notes. All 6 exit tests pass. Notes: compile-level red proof accepted for new types; linker version gating (`CliApp.cs:272-279`) judged anchor-protecting; an extra JCLLIB fact beyond the brief list (inside new-project paths, codified by test).
- Quality reviewer (fresh): BLOCK (gate failure 1). B1: duplicate-id `Unique` suffix scan is quadratic (16,000 duplicate lines 4.93 s, 32,000 lines 20.13 s). B2: a trailing comment field corrupts the last parameter value (`PGM=COBPROG__RUN_THE_PROGRAM` probes). N1: linker follows `calls` edges from any source node, not only steps.
- Fix round 1 (W1): per-base-id suffix counter in `Unique` (linear, ids unchanged); `CutComment` cuts params at the first top-level blank outside quotes/parens; linker follows only edges from `jcl.kind=step` nodes. +6 analyzer tests (scale guard 4,000 duplicates, comment cases incl. COND parens and quoted space) and +1 linker test (non-step source). Red records: `evidence/red-w1-r1.txt` (comment + non-step tests fail pre-fix; scale test green-only at 4,000 lines because pre-fix cost there is sub-second).
- Orchestrator probes (own commands): 16,000 duplicate-step scan finishes in 2.06 s total wall including `dotnet run` startup (pre-fix analyzer alone: 4.93 s at this size, 20.13 s at 32,000). Trailing-comment probe gives clean externals `ext::jcl:program:COBPROG` and `ext::jcl:dataset:MY.DATA`. Full suite after the fix: 2,263 pass (Jcl.Tests 34, LinkerTests 35).
