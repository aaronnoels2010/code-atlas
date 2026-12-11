# Run: carddemo-pilot

Phase:   done (report written; commit follows)
Level:   L1 (local commit at end; never push)
Started: 2026-12-11
Basis:   ad-hoc CardDemo scans 2026-12-11 (chat); corpus pinned in BRIEF.md at commit 59cc6c2

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| R1 | 1 | reader: manual sample audit (1 batch + 1 CICS + 1 variant program): source facts vs graph facts per program | none (returns Output block; own trace/s1.jsonl) | done | Batch CBACT01C: 0 mismatches. CICS COACTUPC: paragraphs 85/85, COPY 53/56 (2 system + 1 config), PERFORM endpoints match (48 extra edges = THRU range expansion by design), 7 CICS file ops with variable operand give no edge/no diagnostic (defect). Variant COBTUPDT: paragraphs 9/9, PERFORM 13/13, SQL tables 3/3; INCLUDE SQLCA system (silent, correct), INCLUDE DCLTRTYP config (dcl folder). 18 classified mismatches total (7 defect, 6 counting, 2 config, 3 system). |
| R2 | 1 | reader: diagnostic triage of the configured scan + coverage counts by file kind | none (returns Output block; own trace/s2.jsonl) | done | 89 diagnostics = 62 system copybooks (DFH* 42, CMQ* 20) + 26 config-fixable (21 in cpy-bms folders, 5 .dcl stems) + 1 true duplicate paragraph in source + 0 real missing. Coverage: 330 files, 106 read (44 .cbl + 62 .cpy, matches file:: nodes exactly), 224 ignored (55 JCL, 21 BMS, 9 DDL/DCL, rest data/other). |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md has exit tests 1-7; two reader slices, no writer paths, no overlap |
| protection | pass | clone is external scratch in the temp folder; repo writes only in runs/20261211-carddemo-pilot/ and the curation section |
| evidence | pass | scans with IDs and counts above; R1 sample table (18 classified mismatches); R2 buckets sum to 89; coverage reconciles 106 read of 330 files |
| second-opinion | pass | fresh reviewer PASS: all counts re-derived (buckets 62+26+1=89, CICS 36/58, coverage 106/330); 2 citation corrections applied (ExecFacts.cs:185, verb limit); empty src/tests diff confirmed |
| report | pass | REPORT.md written; journal: decisions.md +1 pilot section (F1-F5, scans, sample) |

## Assumptions
- A1: no `scripts/` in the repo; trace tool external (`/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`, verified ok on the previous run). No `check-run.mjs`; gates by hand.
- A2: the pilot measures COBOL recall only. CardDemo holds no C# code (BRIEF scope out).
- A3: paragraph counts from fixed-format source headers are an approximation; the manual sample (exit test 2) carries the precise comparison.

## Evidence
- Corpus clone at commit `59cc6c2fd7ebd7ef7925cad552a01a4b8b6e4d5e` in the temp folder; pilot `.codeatlas.json` added in the clone root only.
- Orchestrator scans on the pinned clone (2026-12-11, own commands): default config 330 files, 4,477 nodes, 6,125 edges, 201 diagnostics, snapshot `7b0b7312...`, 0.94 s. Pilot config (3 copybookPaths): 8,099 nodes, 10,090 edges, 89 diagnostics, snapshot `af296024...`, 1.13 s. `--in-process` gives the same ID `af296024...`. Both IDs reproduce the ad-hoc scans of the same day exactly (deterministic).
- Orchestrator CICS count on the clone (own script): EXEC CICS READ/WRITE/REWRITE/DELETE with FILE/DATASET and a variable operand: 36 occurrences (27 DATASET + 9 FILE). The configured graph holds 2 edges with a `cobol.cics` facet (the 2 QUEUE-literal statements). PROGRAM variable operands: 31 (dynamic calls edges by design).

## Findings (ranked)

- F1 (important, analyzer defect): `EXEC CICS READ/WRITE/REWRITE/DELETE` with `FILE(...)`/`DATASET(...)` on a data item gives no edge and no diagnostic. Cause: `ExecFacts.Cics` returns a fact for a Word operand only for kind `program` (`Syntax/ExecFacts.cs:185`; file-kind verb mapping at `:169`); other kinds fall to `return null` at `:186`. Clone-wide 36 occurrences for verbs READ/WRITE/REWRITE/DELETE (unrestricted verb count 58 incl. browse verbs outside the supported set); sample program COACTUPC alone has 7 (`app/cbl/COACTUPC.cbl:3654,3703,3753,3894,3921,4065,4085`). Candidate fix run: emit a dynamic external fact for variable FILE/QUEUE operands, as PROGRAM already does.
- F2 (noise, 62 diagnostics): system copybooks `DFHAID`/`DFHBMSCA` (CICS, 42) and `CMQ*` (MQ, 20) give `cobol.copy-missing` in every program. The profile system-include data holds `SQLCA`/`SQLDA` only (`DialectProfiles.cs:23`). Candidate fix run: extend system includes (data) for DFH*/CMQ* or per-profile tables.
- F3 (config, 21 diagnostics): generated BMS copybooks live in `cpy-bms/` folders, outside default and pilot `copybookPaths`. A repo config addition fixes a repo; no code change needed. Pilot config lesson, not a defect.
- F4 (5 diagnostics + wrong text): `EXEC SQL INCLUDE` of DB2 DCLGEN members (`AUTHFRDS`, `DCLTRCAT`, `DCLTRTYP`) resolves only as `.dcl` files in `dcl/` folders; the diagnostic text says `COPY member` for an EXEC SQL INCLUDE statement. Candidate fix run: support `.dcl` in the copybook lookup or mark DCLGEN names generated; fix the diagnostic wording.
- F5 (coverage, by design): 55 JCL files and 21 BMS sources stay unread (no JCL/BMS analyzer). Largest ignored kind is JCL. Candidate later run: JCL analyzer (phase 6 remainder).
- Non-findings: the one `cobol.duplicate-paragraph` is a true source defect (`app/cbl/COACTVWC.cbl:408` and `:411`); PERFORM THRU range expansion (48 extra edges in COACTUPC) is by design (`CobolLinker.cs` range expansion, endpoints match); batch and DB2 sample programs match the source completely in the requested categories.
