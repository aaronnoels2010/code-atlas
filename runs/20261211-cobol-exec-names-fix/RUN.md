# Run: cobol-exec-names-fix (B1)

Phase:   done (report written; commit follows)
Level:   L1 (local commits allowed; owner authorization 2026-12-11)
Started: 2026-12-11
Basis:   runs/20261210-cobol-name-fix/RUN.md (BLOCKED on B1 only); baseline commit c67c602

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | B1: ExecFacts.Lex keeps the whole name (hard stray at any position, SOFT run between name characters); shared word-rule helpers from CobolScanner (internal, no behavior change); unit tests in NameCleaningTests + E2E cases in CobolE2EHostileSourceTests | src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs, Syntax/CobolScanner.cs (visibility only), tests/CodeAtlas.Analyzers.Cobol.Tests/Syntax/NameCleaningTests.cs, tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs | done | Writer (general): red 5 unit + 1 E2E fail for the B1 reason (evidence/red-w1.txt); green Cobol 680, build 0 warnings. Lex reuses CobolScanner.IsSoft/IsStray (now internal); SOFT run scanned once; dot before hard stray continues. ReadTable start gate extended for a hard stray (deviation, same file). Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md has an exit test; one writer slice; no path overlap |
| protection | pass | baseline c67c602 committed by owner decision; no protected path in adoption.md |
| evidence | pass | see Evidence: red then green, build 0 warnings, suite 2,176, CLI repro, fixtures and anchors unchanged isolated and in-process |
| second-opinion | pass | round 1 spec + quality ship-with-notes (shared Important: gate test gap); fix round 1 (+3 tests, +1 docs bullet); confirmation review pass; mutation proof in Evidence |
| report | pass | REPORT.md written; knowledge curated (decisions.md +1 section, cobol-dialects.md B1 status + word rule + 1 limitation bullet, adoption.md count 2,176 + VCS line) |

## Assumptions
- A1: no `scripts/` in the repo; trace tool is `/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs` (verified `trace verify: ok` on the previous run 2026-12-11). No `check-run.mjs`; gates checked by hand.
- A2: clarification C1 of the previous run carries over to EXEC names (SOFT at a word edge = white space; SOFT between name characters = part of the name; hard stray = part of the name at start, middle and end).
- A3: run records (BRIEF/RUN/REPORT/trace) go into git with the fix; `evidence/` stays local (`.gitignore` + `.git/info/exclude`).

## Evidence
- Baseline: commit `c67c602` "feat: initial CodeAtlas MVP with C# and COBOL analyzers" (410 files; bin/obj/node_modules excluded via new `.gitignore`).
- Orchestrator (2026-12-11, own commands): `dotnet build CodeAtlas.slnx` 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx --no-build`: 2,173 pass, 0 fail (2167 before + 6 new Cobol cases; Cobol 680).
- Real CLI repro (free format, one file): `EXEC SQL SELECT A FROM TAB<U+0001>LE` gives `ext::sql:table:TAB<U+FFFD>LE~8d89ba23`; `EXEC CICS LINK PROGRAM(PRO<U+0001>GRAM)` gives `ext::cobol:program:PRO<U+FFFD>GRAM~fe07ea10`; snapshot `2a0f7bd4...`. No cut names.
- Fixtures and anchors, isolated and `--in-process`: cobol-ibm `959d10a4...` (73/86/1), cobol-free `071fb793...` (23/25/0), csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198` unchanged; vue-ts `53d002be...7c87` isolated with `CODEATLAS_NODE_MODULES` set to the source toolchain.

## Second-opinion round 1: ship-with-notes (2026-12-11)
- Spec reviewer (fresh): ship-with-notes. Important: no SQL start-stray test (ReadTable gate untested); no EXEC end-stray test. Minor: E2E SOFT file has no positive assert (unit covers it).
- Quality reviewer (fresh): ship-with-notes. Same Important gate test gap. Minor: stray/SOFT glued to an EXEC keyword loses facts; a lone stray token after FROM invents a 1-char table. No hang, no quadratic path, no silent cut on normal names (timing probes recorded by the reviewer).
- Fix round 1 (W1, tests + docs only): +3 tests (SQL start stray, SQL end stray, CICS end stray) in NameCleaningTests; +1 Known-limitations bullet in cobol-dialects.md. Cobol tests 680 -> 683.
- Mutation proof (orchestrator): with the ReadTable gate (`ExecFacts.cs:147`) removed, `AnExecSqlTableWithAHardStrayAtTheStartKeepsTheWholeCleanedName` FAILS (`evidence/mutation-gate.txt`); gate restored unchanged. Full suite after restore: build 0 warnings, 2,176 pass, 0 fail (Cobol 683).
