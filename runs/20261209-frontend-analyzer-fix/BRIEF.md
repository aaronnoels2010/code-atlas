# Brief: fix the blocked frontend analyzer (run 20261209-frontend-analyzer ended BLOCKED)

Goal:        close the open defects of `runs/20261209-frontend-analyzer/REPORT.md` so one fresh review round can ship the analyzer
Type:        bug (several, one cause class)
Level:       L1 (edits, tests, local work; no commit unless asked; never push)
Delegation:  orchestrator; writers sonnet/medium; fresh reviewers (spec haiku/high, quality sonnet/medium, security delta sonnet/medium)
Owner choice (user, 2026-12-09): "start it" (the new run with the scope of the report). Authority for the design: `runs/20261209-frontend-analyzer/CONTRACT.md` sections 1 to 10 plus `CONTRACT.md` of this run.

## Exit test (observable)
1. S-1: `fetch("/x", { method: "\ud800" })`, and a lone surrogate in ANY string of the Node answer (path, name, facet, message, specifier, method), never refuses the answer or removes other facts: CLI scan exit 0, the unrelated `ts::a.ts#ok` node present, no `frontend.node-protocol`. Node makes the WHOLE answer well formed at ONE point (the output serializer), so no field can be missed; C# reads strings tolerantly and drops only the single bad element when a string is still invalid.
2. B-1: a parseable file deeper than the limit that another file imports does not stop the checker: its `calls` edge in the other file stays; no `frontend.checker-failed` for it. (CLI repro: `a.ts` with `f`, `g(){return f()}` and `import "./deep"`; `deep.ts` with 50,000 chained `.b()` calls.)
3. Q-F1: `export default Comp` and `export default Svc` (identifier of a local const, function or class) give `ts.exported=true`; `export =` and non-identifier expressions unchanged. Test in `.ts` and `.tsx`.
4. Q-F2: a decorator on a method, property or parameter gives no `calls` edge from that member (same as a class decorator today).
5. S-2: default `maxTotalBytes` 8 MiB (8388608) in Node and in C# (`FrontendOptions`); 32 files of 1 MiB of dense calls no longer give worker OOM (exit 7): `frontend.too-much-source` and a normal answer for the files that fit. Report the peak RSS.
6. S-3: `hostPid` is sent only when C# starts the Node binary itself; when `CODEATLAS_NODE` or a wrapper is used (any case where the Node parent may differ) C# sends no `hostPid`. A non-exec bash wrapper as `CODEATLAS_NODE` gives a normal answer.
7. S-4: host-side hard deadline in `NodeRunner`: after `NodeDeadlineMs` + 30,000 ms the host kills the whole process tree and returns a diagnostic `frontend.node-timeout` (never a hang). Test with a fake node that sleeps (use a small configurable grace for the test).
8. Test gaps: a Node test with `method` lone surrogate (red before the fix); a test where the deep file IS imported; the F-N6 slow test must really exercise the resolution cache (below the 256-key cap); the Windows-only G-C3 test stays but is not counted as proof.
9. No regression: `dotnet test CodeAtlas.slnx` green with 0 warnings (1,174 before), `npm test` green (108 before), anchors `ffdbc731…4ea4` and `38eb9a9e…3198` and fixture `vue-ts` ID `53d002be…7c87` unchanged (isolated and `--in-process`), no orphan process.
10. Docs impact: `knowledge/decisions.md` (frontend section), `knowledge/workspace.md` if invariants change; REPORT.md of this run.

## Scope in
`src/CodeAtlas.Analyzers.Frontend` (C# and `node/`), `tests/CodeAtlas.Analyzers.Frontend.Tests`, new E2E test file(s) in `tests/CodeAtlas.Cli.Tests`, the contract text of the old run (amendment section 11).

## Scope out
Q-F3 (calls in class property arrows), Q-F4 (tsconfig `extends`), getters and setters, namespaces, anonymous default exports, mixed `lang`, a time check inside one checker call, `codeatlas diff` raw printing, plain `.js` migration, anything in Scanner or Cli code.

## Assumptions (recorded)
- Retry rule: a failed review of THIS run counts from zero; a third failure of this run blocks it again.
- The single serialization point in Node: the answer is written by one function; it applies a well-formed pass (replacer or walk) to every string value and key before `JSON.stringify`.
