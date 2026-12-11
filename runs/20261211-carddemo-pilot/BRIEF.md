# Brief: pilot run on CardDemo (real COBOL application)

Goal:        Measure CodeAtlas recall and diagnostic quality on a real COBOL application. Produce ranked findings. Make no CodeAtlas code change in this run.
Type:        audit (explore + measure + triage; fixes become separate runs)
Level:       L1 (read the external clone, scan, write only this run folder and curation lines; local commit at the end; never push)
Delegation:  orchestrator; two reader slices (no writer paths); one fresh reviewer for the findings (reviewer is never an author)
Owner choice (user, 2026-12-11): "Ok do it as a factory run" (after the ad-hoc CardDemo scans of the same day).

## Test corpus (pinned, external, not in this repo)

- Repository: https://github.com/aws-samples/aws-mainframe-modernization-carddemo (Apache 2.0)
- Commit: `59cc6c2fd7ebd7ef7925cad552a01a4b8b6e4d5e`
- Clone path (local scratch): `/private/var/folders/3p/4t1q0wxx6j757lf75kgzcyd00000gn/T/opencode/carddemo-pilot-src`
- Pilot config added in the clone root (`.codeatlas.json`): `analyzers.cobol.copybookPaths` = `["app/cpy", "app/app-transaction-type-db2/cpy", "app/app-authorization-ims-db2-mq/cpy"]`. Nothing else.
- Prior ad-hoc numbers (same commit, same config, 2026-12-11): default scan 4,477 nodes / 6,125 edges / 201 diagnostics; configured scan 8,099 nodes / 10,090 edges / 89 diagnostics. This run re-runs both scans as its own evidence.

## Exit test (observable)

1. Both scans (default config, pilot config) run on the pinned clone. The record holds snapshot IDs, node/edge/diagnostic counts and wall time for each scan. No crash, no hang, no leftover CodeAtlas process.
2. Manual sample: at least 3 programs (one batch program from `app/cbl`, one CICS online program, one program from a variant folder). For each program the record lists source facts (paragraphs, COPY members, CALL/PERFORM targets, EXEC SQL/CICS facts) against graph facts. Each mismatch has a cause at path:line or a stated counting difference.
3. Diagnostic triage: every diagnostic of the configured scan falls into one bucket with a count: system copybook (CICS/MQ/DB2), config-fixable path, real missing member, or analyzer defect. Buckets sum to the diagnostic total.
4. Coverage count: files in the clone by kind (COBOL programs, copybooks, JCL, BMS, assembler, other) against files the scan reads. Ignored kinds are named with counts.
5. Ranked findings list (severity + evidence path) with candidate follow-up runs. No fix ships in this run.
6. Fresh review of the findings against the evidence (counts re-derived from the snapshot files). Reviewer is not an author.
7. Docs impact: one pilot section in `knowledge/decisions.md`. No other knowledge change without a finding.

## Scope in

- This run folder (`runs/20261211-carddemo-pilot/`)
- Temp clone + temp scan outputs outside the repo (scratch, never committed)
- `knowledge/decisions.md` (one pilot section at curation)

## Scope out

- Any change under `src/` or `tests/` (fixes get their own runs)
- Any change to the CardDemo clone content besides the one `.codeatlas.json` pilot config
- A C# side: CardDemo holds no C# code. Cross-language recall is not measurable here.
