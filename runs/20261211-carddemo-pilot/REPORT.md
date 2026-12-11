# Report: carddemo-pilot — done

Outcome: **done** on 2026-12-11. All five gates pass. No CodeAtlas code changed in this run.

## Corpus

AWS CardDemo (`aws-samples/aws-mainframe-modernization-carddemo`, Apache 2.0) at pinned commit `59cc6c2fd7ebd7ef7925cad552a01a4b8b6e4d5e`: 106 COBOL/copybook files, ~40,825 lines, three variants (VSAM base, DB2, IMS+DB2+MQ). Pilot config in the clone root: `copybookPaths` = the three `cpy` folders.

## Measurements

- Default scan: 330 files, 4,477 nodes, 6,125 edges, 201 diagnostics, ~0.94 s, snapshot `7b0b7312...`.
- Pilot-config scan: 8,099 nodes, 10,090 edges, 89 diagnostics, ~1.13 s, snapshot `af296024...`. In-process gives the same ID. Both IDs reproduce the ad-hoc scans of the same day (deterministic).
- Diagnostics of the configured scan, all classified: 62 system copybooks (`DFHAID`/`DFHBMSCA` 42 CICS + `CMQ*` 20 MQ), 26 config-fixable (21 in `cpy-bms/` folders + 5 DB2 `.dcl` stems), 1 true duplicate paragraph in the source, 0 real missing members. Sum: 89.
- Coverage: 106 of 330 files read (44 `.cbl` + 62 `.cpy`; matches the 106 `file::` nodes exactly). Ignored: 55 JCL, 21 BMS sources, 9 DDL/DCL, 2 assembler, 137 data/other.
- Manual sample: batch `CBACT01C` matches completely (0 mismatches). DB2 variant `COBTUPDT` matches paragraphs (9/9), PERFORM (13/13) and SQL tables (3/3). CICS `COACTUPC` matches paragraphs (85/85 in-file) and copy resolution except the findings below. 18 mismatches classified: 7 analyzer defect, 6 counting approximation (PERFORM THRU range expansion, endpoints match), 2 config, 3 system member.

## Findings (ranked, fixes are separate future runs)

- F1 (important defect): `EXEC CICS READ/WRITE/REWRITE/DELETE` with a variable `FILE(...)`/`DATASET(...)` operand gives no edge and no diagnostic. 36 occurrences in the clone; the whole graph holds 2 `cobol.cics` edges. Cause: `Syntax/ExecFacts.cs:185` returns a Word-operand fact only for kind `program`. Candidate fix: dynamic external fact for variable FILE/QUEUE operands.
- F2 (noise): system copybooks `DFH*` and `CMQ*` produce 62 `cobol.copy-missing` diagnostics. Profile system-include data holds `SQLCA`/`SQLDA` only. Candidate fix: extend system includes per profile.
- F3 (config lesson): 21 generated BMS copybooks in `cpy-bms/` folders need a per-repo `copybookPaths` entry. No code defect.
- F4: 5 DB2 DCLGEN `.dcl` members under `EXEC SQL INCLUDE` are unresolvable by the copybook lookup, and the diagnostic text says `COPY member` for those statements.
- F5 (coverage, by design): JCL (55 files) and BMS sources (21) stay unread; no JCL/BMS analyzer exists yet.

Docs impact: `knowledge/decisions.md` (one pilot section, added at curation). No other document changed behavior-relevant facts.

## Reviews

Fresh reviewer re-derived all counts from the clone and snapshots: PASS. Two citation corrections (ExecFacts line `:185`; verb-limited CICS count 36, unrestricted 58) applied to `RUN.md` before curation.

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–7; two reader slices |
| protection | pass | external clone in temp only; no `src/` or `tests/` change (reviewer confirmed empty diff) |
| evidence | pass | scan IDs/counts/times, R1 sample table, R2 buckets sum to 89, coverage reconciled |
| second-opinion | pass | fresh reviewer PASS with 2 text corrections applied |
| report | pass | this file; journal: decisions.md +1 pilot section |
