# Report: cobol-exec-names-fix (B1) — done

Outcome: **done** on 2026-12-11. All five gates pass.

## What changed

- `src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs`: `Lex` now uses the main-scanner word rule (clarification C1 of run 20261210-cobol-name-fix) for EXEC SQL and EXEC CICS names. A hard stray is part of the name at the start, in the middle and at the end. A SOFT run between two name characters is part of the name (cleaned); a SOFT run at the edge of a word is white space. `ReadTable` accepts a hard stray as first character of a table name.
- `src/CodeAtlas.Analyzers.Cobol/Syntax/CobolScanner.cs`: `IsSoft` and `IsStray` are internal now (shared with `ExecFacts`), no behavior change.
- Tests: +9 cases in `NameCleaningTests` (EXEC SQL/CICS middle, start and end strays; SOFT between characters; SOFT at the edge with `END-EXEC<FF>.`; 200,000-SOFT linear-time case with one `cobol.element-dropped`) and EXEC cases in `CobolE2EHostileSourceTests`.
- Docs: `knowledge/cobol-dialects.md` word rule and F1/B1 status updated; one Known-limitations bullet for glued EXEC keywords. Curation: `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,176, VCS line).

Docs impact: `knowledge/cobol-dialects.md`, `knowledge/decisions.md`, `knowledge/adoption.md` (listed above).

## Evidence (orchestrator, own commands)

- Baseline before this run: commit `c67c602` "feat: initial CodeAtlas MVP with C# and COBOL analyzers" (410 files; owner decision 2026-12-11).
- Red first: 5 unit tests + 1 E2E test failed for the B1 reason (`evidence/red-w1.txt`, local).
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors.
- `dotnet test CodeAtlas.slnx`: 2,176 pass, 0 fail (Cobol 683; was 2,167 / Cobol 674 before this run).
- Real CLI repro: `EXEC SQL SELECT A FROM TAB<U+0001>LE END-EXEC.` gives `ext::sql:table:TAB<U+FFFD>LE~8d89ba23`; `EXEC CICS LINK PROGRAM(PRO<U+0001>GRAM) END-EXEC.` gives `ext::cobol:program:PRO<U+FFFD>GRAM~fe07ea10` and the calls edge; snapshot `2a0f7bd4...`. No cut names.
- Fixtures and anchors, isolated and `--in-process`: cobol-ibm `959d10a4...` (73/86/1), cobol-free `071fb793...` (23/25/0), csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87` — all unchanged.
- Mutation proof: with the `ReadTable` gate removed, the new SQL start-stray test fails (`evidence/mutation-gate.txt`, local); gate restored unchanged.

## Reviews

- Round 1 spec (fresh): ship-with-notes. Round 1 quality (fresh): ship-with-notes. Shared Important: the `ReadTable` gate had no SQL test; no EXEC end-stray test.
- Fix round 1 (tests + docs only): +3 tests, +1 docs bullet. Confirmation review (fresh): pass, no remaining defect in the delta.

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–7; one writer slice |
| protection | pass | only scope-in paths touched; `evidence/` stays local |
| evidence | pass | red→green, build, 2,176 tests, CLI repro, anchors unchanged |
| second-opinion | pass | round 1 ship-with-notes ×2, fix round 1, confirmation pass |
| report | pass | this file; journal lines: decisions.md +1 section, cobol-dialects.md B1 status + word rule + 1 limitation bullet, adoption.md test count + VCS |

## Accepted risks (unchanged, out of scope)

- Over-long EXTERNAL names give one merged span-less `cobol.element-dropped` in the snapshot.
- A SOFT run or stray glued to an EXEC keyword loses EXEC facts; a lone stray token after `FROM` invents a one-character table name.
- Other silent cuts stay (valid surrogate pair, U+00A0/U+3000 and similar symbols, SOFT trimmed by `SourceFormatter`).
