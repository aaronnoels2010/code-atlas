# Brief: CardDemo pilot fixes F1 (CICS variable operands) and F2 (system copybooks)

Goal:        Close pilot findings F1 and F2 from run 20261211-carddemo-pilot. EXEC CICS file/queue/transid statements with a variable operand give a dynamic external fact instead of silence. IBM-supplied CICS (`DFH*`) and MQ (`CMQ*`) copybooks no longer raise `cobol.copy-missing`.
Type:        bug
Level:       L1 (edits, tests, local commit; never push)
Delegation:  orchestrator; one writer slice W1; fresh reviewers (spec + quality, never the author)
Owner choice (user, 2026-12-11): "do 1 and 4 now" — item 1 of the proposed order, then item 4 (JCL analyzer) as the next run.

## Defects (cause at path:line)

- F1: `src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs:185` returns a Word-operand fact only for kind `program`; FILE/QUEUE/TRANSID kinds with a variable operand fall to `return null` at `:186` — no edge, no diagnostic. CardDemo clone-wide: 36 READ/WRITE/REWRITE/DELETE statements with variable `FILE(...)`/`DATASET(...)`; the whole graph holds 2 `cobol.cics` edges.
- F2: `src/CodeAtlas.Analyzers.Cobol/Dialect/DialectProfiles.cs:23` system-include data holds `SQLCA`/`SQLDA` only. CardDemo: 62 diagnostics for `DFHAID`/`DFHBMSCA` (CICS) and `CMQ*` (MQ) members that no repo can hold.

## Exit test (observable)

1. Red first: a unit test with `EXEC CICS READ FILE (WS-FILE)` on a data item fails before the fix (no external node, no edge).
2. After the fix, that statement gives: one external node for the file target, one `references` edge from the owning paragraph, and the dynamic marker the pipeline uses for variable PROGRAM operands (facet/confidence parity: look at how PROGRAM dynamic facts flow through `CobolParser.cs:593` into the emitter and mirror it). Same behavior for QUEUE and TRANSID kinds with a variable operand. Literal operands keep today's facts exactly.
3. Red first: a unit test with `COPY DFHBMSCA.` and `COPY CMQODV.` in an `ibm-enterprise` program gives `cobol.copy-missing` before the fix.
4. After the fix: `DFH*` and `CMQ*` members (any suffix) give no diagnostic and no edge in profiles that parse CICS (`ibm-enterprise`, `microfocus`); a member that IS present in the repo still resolves with a `depends_on` edge (same rule as SQLCA/SQLDA today). `gnucobol` profile behavior: decide by the profile's own exec-block data — state the choice in code comments and tests (the COPY statement exists in every dialect; only EXEC CICS parsing differs).
5. CardDemo re-scan (pinned commit `59cc6c2`, pilot config as in the pilot run): `cobol.copy-missing` count drops from 88 to 26 (21 `cpy-bms` config items + 5 `.dcl` stems); the 36 variable FILE/DATASET statements now carry edges (report the measured edge delta); total diagnostics 89 -> 27 expected (26 copy-missing + 1 duplicate-paragraph). No new diagnostic codes.
6. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green (count grows only). Existing anchors unchanged: cobol-ibm `959d10a4...`, cobol-free `071fb793...`, csharp-mixed, web-js, vue-ts `53d002be...`.
7. Docs impact: `knowledge/cobol-dialects.md` F1/F2 status lines (PARTLY fixed -> fixed for F1/F2; F4/F5 text untouched except cross-reference wording if needed).

## Scope in

- `src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs`
- `src/CodeAtlas.Analyzers.Cobol/Dialect/DialectProfiles.cs`, `Dialect/DialectProfile.cs`
- `src/CodeAtlas.Analyzers.Cobol/Syntax/CobolParser.cs` (system-include check only)
- Tests: `tests/CodeAtlas.Analyzers.Cobol.Tests/**` (new test file preferred)
- `knowledge/cobol-dialects.md`

## Scope out

- F3/F4/F5 from the pilot (cpy-bms config lesson, .dcl handling and diagnostic wording, JCL/BMS coverage) — F4 wording and JCL go to other runs
- Browse verbs (`READNEXT` etc.) stay outside the supported CICS verb set
- Any push; any analyzer version bump (anchors must stay unchanged)
