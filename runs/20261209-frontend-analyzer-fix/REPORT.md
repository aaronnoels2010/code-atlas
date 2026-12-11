# Report: run 20261209-frontend-analyzer-fix

Status: **BLOCKED** (second review round of this run gave `block`). Nothing is committed or pushed.

## Goal
Close the defects of the blocked run `20261209-frontend-analyzer` so one review round can ship the `frontend-ts` analyzer.

## Fixed and proven (orchestrator re-ran each through the real CLI)
- S-1: a lone surrogate in any string (even in `fetch` `method`) no longer removes frontend facts. One output point in Node (`writeAnswer`) and one safe string reader in C#.
- B-1: a deep file that another file imports keeps its `calls` edge.
- Q-F1 and Q-F2: `export default <identifier>` is exported; method decorators give no `calls` edge.
- S-2: source cap 8 MiB; 32 files of 1 MB: no OOM (peak 1.37 GB).
- S-3 and S-4: `hostPid` only for a non-script PATH binary; host-side kill after deadline + 30 s with `frontend.node-timeout`.
- Round B (the CLASS fix): `analyze()` runs in phases, each in its own try/catch with `frontend.phase-failed`; tsconfig and jsconfig never throw and have caps; a BOM is removed; the Worker has a 256 MB stack (a 12,000-file import chain keeps its calls edge).
- Evidence at the end: 1,215 .NET tests and 158 Node tests pass, 0 warnings; anchors `ffdbc731...4ea4` and `38eb9a9e...3198` and vue-ts `53d002be...7c87` unchanged in both modes; a BOM file gives a graph byte-equal to the same file without a BOM; scans are byte-identical from two directories.

## Why it is blocked
| Id | Severity | Defect | Proven by |
| --- | --- | --- | --- |
| M-1 | block | One file of about 830 KB (30,000 call statements over a mapped type of 100 literals) uses all heap in the `check` phase: worker OOM (exit 7), 10.9 s, 3.47 GB, 0 nodes for the whole scan. The check loop tests time only, never heap. | orchestrator, CLI (reviewer script `scratchpad/genmem.mjs`) |
| T-1 | block (kind d) | The `CODEATLAS_NODE` and `NodePath` clauses of the `hostPid` rule have no red test (the script rule alone passes); the per-import deadline check has no test | spec reviewer, scratch copy |
| D-1 | important (design) | No worker-side hard stop: one checker item that outlives deadline + 30 s makes the host kill the tree and ALL facts are lost. Not triggered by any experiment. | security reviewer, code reading |

Root cause: the Node answer is posted once, at the very end. Any resource limit that the worker cannot catch (heap, one slow item) loses everything. The phase fix closed the exception class, not the resource class.

## Next step (needs a decision from you)
Start a third run `frontend-analyzer-fix3`. Proposed scope:
1. M-1 and D-1 together: the `check` loop reads `v8.getHeapStatistics()`; above about 60 percent of the heap cap it adds `frontend.memory-limit` and stops, so the answer is partial. The main thread asks for a partial answer shortly before the host kill, or the check phase works in chunks and posts partial results. Count diagnostics in the answer budget.
2. T-1: the two missing tests (a non-script binary as `CODEATLAS_NODE` and as `NodePath`; a deadline test with many unresolved imports and `deadlineMs` 1).
3. Cheap notes: decode UTF-16 BOM files; document the line-terminator convention (TypeScript counts `\r`, U+2028 and U+2029; the Web stub counts `\n` only); keep U+2028 in `blankOutsideRanges`.
Then one fresh review round. Accepted limit: a resource hunt never ends; the owner may ship with M-1 recorded as a known risk instead.

## Other follow-ups
Vue built-in tags giving heuristic edges, empty `<script setup>`, `typeof import()`, calls in object-literal methods, Pinia actions and class property arrows (no owner by contract), tsconfig `extends`, getters and setters, namespaces, anonymous default exports, wrapper that leaves a background child, `codeatlas diff` raw printing. The repo has no commits.

Docs impact: `knowledge/decisions.md` and `knowledge/workspace.md` updated.
