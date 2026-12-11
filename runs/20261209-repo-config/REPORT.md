# Report: repo-config

Outcome: DONE (level L1, type feature). Nothing committed, nothing pushed.

## What exists now
An optional `.codeatlas.json` in the repo root with two keys:
- `ignore`: extra rules (directory name, name glob, anchored glob).
- `languages`: new extension to language name, for example `".vue": "vue"`.
A bad file stops `scan` with exit 2, a code CFG001 to CFG006 and no snapshot.

## Exit test
| # | Result | Evidence |
| --- | --- | --- |
| 1 Anchors unchanged without the file | pass | `ffdbc731...4ea4`, `38eb9a9e...3198`, isolated and `--in-process` (orchestrator ran, twice). |
| 2 ignore and languages work | pass | Scanner tests (146 to 152 total); CLI: `ignore web` gives 8 files and ID `2ca17581...`. |
| 3 `{}` equals no file; order and format do not matter; other rules change the ID | pass | Real CLI: `{}` gives 38eb9a9e; `["web","web"]` with an empty `languages` gives 2ca17581, the same as `["web"]`. |
| 4 Bad file gives exit 2, CFG code, no snapshot | pass | Real CLI: duplicate key, bad JSON, `.cs` remap, three lone-surrogate files; each exit 2 and no `--out` directory. |
| 5 Suite green, 0 warnings | pass | 1,008 tests (910 before: Scanner +88, Cli +10). |
| 6 Docs impact | pass | decisions.md, workspace.md. |

## Review
Spec (haiku/high): ship with notes. Quality (sonnet/medium): ship with notes, one important defect: a lone surrogate escape in a JSON string made `scan` print `Scan failed` instead of CFG003. I reproduced it, fixed it with a red test first, and re-proved it through the real CLI. FX1 has no new review.

## Limits you should know
- No analyzer reads `.vue` or `.java` yet. `languages` only labels the file today.
- The config changes the snapshot ID when it is not empty, by design.
- Verified on macOS only.

## Open follow-ups
- Analyzer registry and an analyzer list in the config: needs an owner decision on the design.
- Nits: rule-timeout text for config rules says `.gitignore`; rule `/` is a no-op; the config tests assert the isolated anchor only in the existing Cli suite.
- Earlier open items stay: nits N1 to N5, Linux `HostWatcher`, `GraphBuilder` double field.

## Docs impact
knowledge/decisions.md (new section), knowledge/workspace.md (Scanner row, invariant).
