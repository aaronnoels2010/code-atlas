# Report: carddemo-pilot-fixes (F1 + F2) — done

Outcome: **done** on 2026-12-11. All five gates pass.

## What changed

- F1: `ExecFacts.Cics` returns a fact for a Word operand of every CICS kind (was: `program` only). Literal operands keep today's facts exactly (Exact confidence, verb facet only). Variable FILE/QUEUE/TRANSID operands give a `references` edge to the external file/queue/transid node named by the variable, with facets `cobol.cics=<verb>` and `cobol.cics.dynamic=true` and confidence Unresolved — the variable name is a data item, not the file value. PROGRAM dynamic handling is unchanged.
- F2: profile data (`DialectProfile.SystemIncludePrefixes`, `DialectProfiles.cs`): `DFH` and `CMQ` prefixes for `ibm-enterprise` and `microfocus`; `gnucobol` carries none (it parses no EXEC CICS, so a missing `DFH*` member there is a real defect — pinned by test). `SQLCA`/`SQLDA` stay exact system includes in all profiles. A member present in the repo still wins in both lookup paths (COPY in `SourcePreprocessor.cs`, EXEC SQL INCLUDE in `CobolParser.cs`). Empty prefixes match nothing (guard + test).
- Browse verbs (`READNEXT` etc.) stay outside the supported verb set — pinned by test in fix round 1.

Docs impact: `knowledge/cobol-dialects.md` (F1/F2 status, COPY lookup, profile table), `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,214).

## Evidence (orchestrator, own commands)

- Red first: 6 failures for the F1/F2 reasons (`evidence/red-w1.txt`, local).
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,214 pass, 0 fail (was 2,193; Cobol 704).
- CardDemo re-scan on the pinned clone (pilot config): snapshot `ca023efe...`, 8,112 nodes, 10,126 edges, 27 diagnostics. `cobol.copy-missing` 88 -> 26 (the 62 system members are silent now); `cobol.cics` facet edges 2 -> 38 (36 dynamic variable-operand edges + 2 literal). No new diagnostic codes.
- Fixture anchors unchanged: cobol-ibm `959d10a4...`, cobol-free `071fb793...`.

## Reviews

- Spec (fresh): ship-with-notes, all 7 exit tests pass; gnucobol no-prefix choice judged defensible; dynamic facet name judged a defensible interpretation.
- Quality (fresh): ship-with-notes — no regression (literal path, present-in-repo wins, SQLCA/SQLDA, case handling all verified). Minor test gaps (browse verbs, DATASET/QNAME variables, lowercase copy) and the empty-prefix nit closed in fix round 1 (+5 tests, 704 Cobol tests).

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–7; one writer slice |
| protection | pass | scope-in paths plus recorded A3 (SourcePreprocessor, CobolLinker/Emitter/Statements); no version bump |
| evidence | pass | red→green, build, 2,214 tests, CardDemo delta measured, anchors unchanged |
| second-opinion | pass | spec + quality ship-with-notes; quality minors closed in fix round 1 |
| report | pass | this file; journal: decisions.md +1 section, cobol-dialects.md F1/F2 status, adoption.md test count |

## Open (unchanged, other runs)

- F3: `cpy-bms` folders need a per-repo `copybookPaths` entry (config lesson, no code defect).
- F4: DB2 DCLGEN `.dcl` members unresolvable; diagnostic text says `COPY member` for `EXEC SQL INCLUDE`.
- F5: JCL (55 files in CardDemo) and BMS sources unread — JCL analyzer is the next run.
