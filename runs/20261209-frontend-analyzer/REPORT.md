# Report: run 20261209-frontend-analyzer

Status: **BLOCKED** (gate `second-opinion` failed three times). Nothing is committed or pushed.

## Goal
A real Vue and TypeScript analyzer (`frontend-ts`) for CodeAtlas. C# starts Node. Node runs the TypeScript compiler API and `@vue/compiler-sfc` and answers in JSON. C# maps the answer to UCG facts. It runs in the isolated worker of ADR-003.

## What exists and is proven
- Analyzer, Node folder, scanner support for `.vue`, `.mts`, `.cts`, fixture `fixtures/vue-ts` (README is the oracle) and E2E tests.
- 1,174 .NET tests and 108 Node tests pass, with no warnings.
- Anchors unchanged: csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198` (isolated and in-process). Fixture vue-ts ID `53d002be...7c87`, same in both modes and from a copy.
- Hostile repos through the real CLI give exit 0 with the other facts kept: control-character names, 600-character paths and names, a skipped `.vue` import, a dense repo (partial answer plus one diagnostic).
- A planted `bin/node` with a relative PATH never runs. After SIGKILL of the host no Node process stays.

## Why it is blocked
Three review rounds each gave `block`. Open defects after round 3:

| Id | Severity | Defect | Proven by |
| --- | --- | --- | --- |
| S-1 | block | `fetch(url, { method: "\ud800" })`: `method` is not made well formed; C# refuses the whole answer; all frontend facts of the scan are lost | orchestrator, CLI |
| B-1 | block | A parseable file deeper than the limit, imported by another file, still reaches `createProgram`; the checker fails for the repo (`frontend.checker-failed`) | spec reviewer, CLI |
| Q-F1 | block | `ts.exported=false` for `export default Comp` (identifier) in `.tsx` and `.ts` | orchestrator |
| Q-F2 | important | A decorator on a method gives a `calls` edge from the method to the decorator function | orchestrator |
| S-2 | important | `maxTotalBytes` 32 MiB is too high for the 3 GB heap: OOM exit 7 for 32 files of 1 MiB dense calls | security reviewer |
| S-3 | important | `hostPid` check fails when `CODEATLAS_NODE` is a non-exec wrapper (diagnostic, exit 5) | security reviewer |
| S-4 | nit | No host-side hard deadline in `NodeRunner` | security reviewer, read-only |
| Q-F3, Q-F4 | nit | Calls in class property arrows lose their edge; tsconfig `extends` ignored | quality reviewer |
| T | note | No test for a `method` surrogate; G-C3 test cannot fail on macOS; F-N6 slow test hits the 256-key cap first | spec reviewer |

Root cause of S-1: the design rule "repo text never breaks the answer" was fixed field by field. A missed field breaks the rule again. Better fix: make the whole Node answer well formed at one point (a `JSON.stringify` replacer), and make the C# mapper treat a bad string as a dropped element, not as a refused answer.

## Next step (needs a decision from you)
Start a new run `frontend-analyzer-fix` on the same files. Scope: S-1 (with the single-point fix), B-1, Q-F1, Q-F2, S-2 (cap about 8 MiB), S-3 (accept an ancestor pid), S-4, and the test gaps. Then one fresh review round. Q-F3 and Q-F4 stay follow-ups.

## Other follow-ups
Getters and setters, same-name static and instance members, anonymous default exports, namespaces, mixed `lang` in one `.vue`, a time check inside one checker call, `codeatlas diff` printing raw text. Earlier nits N1 to N5 of phase 2 and the Linux `HostWatcher` finding stay open. The repo has no commits.

Docs impact: `knowledge/decisions.md`, `knowledge/workspace.md`, `knowledge/adoption.md` updated.
