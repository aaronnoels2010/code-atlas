# Report: run 20261209-cobol-analyzer

Status: **BLOCKED** on 2026-12-10 (third failed second-opinion round). Level L1. Nothing is committed or pushed.

## Goal
A COBOL analyzer `cobol` for CodeAtlas: own tolerant C# parser, with the dialect as data that a repo changes through `.codeatlas.json` `analyzers.cobol`. Tests use generic IBM Enterprise COBOL fixtures and a free-format fixture.

## Built and proven (the orchestrator re-ran each through the real CLI)
- Generic analyzer settings in `.codeatlas.json` (`analyzers.<id>`, CFG007, CFG008), analyzer `CobolAnalyzer` in `src/CodeAtlas.Analyzers.Cobol`, three dialect profiles as data, `GlobMatcher` moved into Core.
- Both fixtures equal their README oracles on the real pipeline: `cobol-ibm` 73 nodes, 86 edges, 1 diagnostic; `cobol-free` (main config) 23 / 25 / 0. IDs are equal isolated, in-process, on repeat and from a copy.
- Anchors unchanged, isolated and in-process: csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87`.
- Evidence at the end (2026-12-10 09:10): clean build 0 warnings; `dotnet test CodeAtlas.slnx` 2,104 pass, 0 fail, 0 skip (Cobol 606, Cli 211).
- Round 1 blockers fixed (`extensions` ignored by the CLI; nested `REPLACING` growth that killed the worker; quadratic `COPY`).
- Round 2 security blockers fixed (fix round 3, slices FD and FE) and re-tested by a fresh reviewer against new variants: quadratic `REPLACING` cost (16.4 s to 0.48 s; reviewer: linear to 480,000 matches) and the uncached `CobolSettings.Resolve` (9.9 s to 1.55 s; 300,000 paths flat at 24 MB).

## Why it is blocked
Gate `second-opinion` failed three times: round 1 (spec and security BLOCK), round 2 (security BLOCK), round 3 (spec BLOCK). The run rules end a run at the third failure.

| Id | Severity | Defect | Proven by |
| --- | --- | --- | --- |
| F1 | block | A name with a control character, U+2028, U+2029, a lone surrogate or a very long name is cut or dropped with no `cobol.*` diagnostic. `PROGRAM-ID. PRO<U+0001>GRAM.` gives program `PRO`; a paragraph with such a name is dropped; a 3,000-character name becomes 512 characters. Brief exit test 3 and contract section 6 ask for `cobol.element-dropped`. Cause: `Syntax/CobolScanner.cs:88` (`IsWordChar`) cuts the word before the sanitizer in `Support/CobolText.cs:36-46` sees it. | spec reviewer; orchestrator reproduced the program-id case through the CLI |
| F2 | important | `tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs:42, 70-71` has the inputs but asserts only that the program node exists; the comment says 'cleaned'. | spec reviewer |

Exit tests 1, 2, 4, 5, 6 are met. Exit test 3 is met for budgets and structure, not for names.

## Open findings that do not block (all in `knowledge/cobol-dialects.md`, Known limitations)
- S1 (important): expansion costs about 100 bytes per character; one root file can peak at 1.72 GB RSS, above the 1.5 GiB heap budget, below the worker cap of 4 GiB. No cross-root growth. `cobol.heap-exceeded` never reached.
- S2: copybook lookup has up to 100 x 100 searches per `COPY` and no cache; bounded by the wall clock only.
- S3: after `cobol.deadline-exceeded` the snapshot ID depends on timing. S4: one unreproduced 0-node first scan.
- Test gap: the resource check in the `REPLACING` match loop (`SourcePreprocessor.cs:227`) has no test. Dead condition `matches.Count > text.Length` (`:222`). Misleading message for the match-count cut (`SourceTexts.cs:25`). No test fills the 100,000-entry caches.
- F3: CFG007 does not name a bad analyzer id. F5 and F4 (doc wording, stale counts): fixed during curation.
- Round 2 nits still open: 32-bit dirty-id suffix, `ToUpperInvariant` copybook fold, hostile `extensions` claiming `.cs`, `.js`, `.json`.
- Not checked by any reviewer: worker crash and memory cap through the CLI, 100,000 real files, other codepages, real customer COBOL, compiled fixtures (no `cobc`).

## Process notes
- Slices FD and FE lost their agent reports (session ended). Rows were read as failed, then verified by the orchestrator (build, tests, two repros, anchors). Their red-first order is unproven; the quality reviewer proved by reversion that the new tests fail without the fixes, except the match-loop resource check and the cache size cap.
- `scripts/check-run.mjs` does not exist in this repo (adoption installed no checker); the gate rows were checked by hand.
- Docs impact: `knowledge/cobol-dialects.md` (new), `workspace.md`, `decisions.md`, `adoption.md`, `MAP.md`, `flows/scan.md`, plan row of phase 6.

## Next step (needs a decision from you)
A fix run for F1 and F2 is small: in the scanner, collect a rejected word character as part of the word, then sanitize the whole name and emit one `cobol.element-dropped` (capped) when a name is cut, dropped or over the caps; extend the E2E test to assert the diagnostic. S1 to S3 and the test gap can go in the same run or stay accepted risks, as the user did for the frontend analyzer. Review round 4 would need a decision, because the run rule stops at three failures.
