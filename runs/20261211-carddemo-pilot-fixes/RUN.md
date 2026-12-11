# Run: carddemo-pilot-fixes (F1 + F2)

Phase:   done (report written; commit follows)
Level:   L1 (local commit at end; never push)
Started: 2026-12-11
Basis:   runs/20261211-carddemo-pilot/REPORT.md findings F1/F2; owner instruction 2026-12-11 "do 1 and 4 now"

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | F1 dynamic facts for variable FILE/QUEUE/TRANSID operands in ExecFacts.Cics; F2 system-include prefixes DFH*/CMQ* per profile as data; tests; cobol-dialects F1/F2 status | src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs, Syntax/CobolParser.cs (system-include check), Syntax/CobolLinker.cs + CobolEmitter.cs + SyntaxStatements.cs (dynamic marker, A3), Source/SourcePreprocessor.cs (COPY diagnostic, A3), Dialect/DialectProfiles.cs, Dialect/DialectProfile.cs, tests/CodeAtlas.Analyzers.Cobol.Tests/** (new file), knowledge/cobol-dialects.md | done | Writer: red 6 fail (evidence/red-w1.txt); green Cobol 699, Cli 211, build 0 warnings. Dynamic non-program: references edge, facets cobol.cics=<verb> + cobol.cics.dynamic=true, confidence Unresolved; literal unchanged Exact. gnucobol carries no prefixes (no CICS exec blocks; a missing DFH* there is a real defect — pinned by test). CardDemo: diagnostics 89->27, copy-missing 88->26, cobol.cics edges 2->38, ID ca023efe... Fixture IDs unchanged. Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1-7; one writer slice |
| protection | pass | no protected path; no version bump; CardDemo clone stays external scratch |
| evidence | pass | see Evidence: red->green, build 0 warnings, suite 2,209, CardDemo re-scan ca023efe (27 diagnostics, 38 cics edges), fixture IDs unchanged |
| second-opinion | pass | spec ship-with-notes (7/7 exit tests, gnucobol choice defensible); quality ship-with-notes (no regression; test gaps + empty-prefix nit closed in fix round 1, +5 tests) |
| report | pass | REPORT.md written; journal: decisions.md +1 section, cobol-dialects.md F1/F2 status, adoption.md test count 2,214 |

## Assumptions
- A1: no `scripts/` in the repo; trace tool external (`/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`, verified ok on prior runs). No `check-run.mjs`; gates by hand.
- A2: F2 prefix rule is dialect data (profile tables), not a settings key — same pattern as `SystemIncludes` today (not settable from `.codeatlas.json`).

## Evidence
- Baseline: HEAD `c87390a` (MCP tool pack commit), tree clean at run start.
- Pilot baseline numbers (run 20261211-carddemo-pilot): configured scan 89 diagnostics (88 copy-missing = 62 system + 26 config), 2 `cobol.cics` edges, snapshot `af296024...`.
- A3 (scope clarification after W1 report): `Source/SourcePreprocessor.cs` (the COPY missing diagnostic lives there) and `Syntax/CobolLinker.cs`/`CobolEmitter.cs`/`SyntaxStatements.cs` (the dynamic marker treatment) are in scope for exit tests 2 and 4. No other path changed.
- Orchestrator (2026-12-11, own commands): build 0 warnings; full suite 2,209 pass, 0 fail (was 2,193; Cobol 699). CardDemo re-scan on the pinned clone: 8,112 nodes, 10,126 edges, 27 diagnostics, snapshot `ca023efe...` — identical to the writer measurement.
