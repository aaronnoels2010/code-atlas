# Report: frontend entry points — root components and React routes — done

Outcome: **done** on 2026-12-11. All five gates pass.
Slices: 3/3 -> done

## What changed

- G1 root rule (`src/CodeAtlas.Core/FlowQueries.cs`): `EntryPoints` also returns a `frontend-ts` callable or type with no incoming `calls`/`references` edge and at least one outgoing `calls`/`references`/`depends_on` edge. Heuristic by design: an exported utility with outgoing calls and no caller also qualifies. Entry points are root candidates, not a reachability proof.
- G2 React routes (frontend analyzer):
  - `node/lib/walk.mjs`: a JSX `Route` element gives a route item only when the file imports `Route` (named, unaliased) from `react-router` or `react-router-dom`, and the `path` attribute is a string literal (plain or in braces). `element` resolves to a direct JSX element or identifier; a complex form keeps the item with a null element.
  - `node/lib/analysis.mjs`: the route `endpoint` node (`route::<path>@<file>`, facets `ui.route`, `ui.framework=react-router`, `core.language=typescript`) is emitted in the parse phase, so a checker failure cannot delete it. The checker phase adds only the Exact `references` edge to the resolved page component.
  - `FrontendMapper.cs` allows kind `endpoint` from the frontend analyzer.
- New fixture `fixtures/react-router` (README is the oracle): two routes (`/`, `/app`), two page components, scan ID `9d24e12c...`.
- MCP `list_entry_points` description updated (routes and roots).
- Tests: +2 Core root tests (+2 in fix round), +1 node route test (+2 in fix round), +1 C# E2E test. One mapper bad-kind case changed from `endpoint` to `repository`, because `endpoint` is now legal from this analyzer.

## Evidence (orchestrator, own commands, 2026-12-11)

- Red first per slice: Core root tests failed before the rule; node React Router test failed before the walk change.
- `dotnet test CodeAtlas.slnx` -> exit 0: 2,281 passed, 0 failed (Core 226, Frontend 170, Mcp 43, Cobol 704).
- `npm test --prefix src/CodeAtlas.Analyzers.Frontend/node` -> 169 pass, 0 fail.
- Anchors unchanged: react-tsx `ac836058...`, angular-ts `fd083fbb...`, web-js `38eb9a9e...`, jcl-basic `c6af26b0...`. New fixture react-router `9d24e12c...`, isolated and in-process equal (hand scans).
- Hand MCP calls on the react-router snapshot: `list_entry_points` returns 3 items (both route endpoints plus `ts::src/App.tsx#App`). `trace_flow` from `route::/@src/App.tsx` reaches `Home` at depth 1 through `references`.
- Real fixture checks for G1: react-tsx entry points = exactly `App`; angular-ts = exactly `AppComponent`.

## Reviews

- Fresh reviewer (session `ses_d9aedb10effeXWaAGJnLU6p4BM`, never the author): ship with notes. Medium: unverified `Route` identity (any local component named `Route` got Exact facts); route nodes lost on checker failure. Low: complex `element` forms drop the whole route; duplicate path merge; G1 test gaps.
- Fix round: react-router import gate in the walk; node emission in the parse phase; path-only route items for complex element forms; +2 node tests (local Route, conditional element), +2 Core tests (incoming references, depends_on-only root). Duplicate-path merge accepted (defined id scheme, recorded in BRIEF A3). Alias and namespace imports give no route facts yet.
- Confirmation (same session): pass. Both medium findings fixed with file and line evidence.

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests per slice; G1 then G2 in order |
| protection | pass | one writer per group in order; no HTTP linker or schema change; old anchors unchanged |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2281 pass; node tests 169 pass; anchors reproduced; trace/run.jsonl seq 5-6 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9aedb10effeXWaAGJnLU6p4BM, verdict: ship with notes; confirmation pass after fix round |
| report | pass | this file; journal: decisions.md +1 section, workspace.md frontend/MCP facts, adoption.md test count; trace/run.jsonl seq 8 |

## Docs impact

`knowledge/decisions.md` (new section), `knowledge/workspace.md` (frontend analyzer row), `knowledge/adoption.md` (test count). `scripts/` stays untracked and outside this commit, as before.

## Open (next runs)

- Angular `Routes` arrays and Vue Router `createRouter` object-literal routes.
- Root confirmation from bootstrap files (`main.tsx` render call, Angular bootstrap) to replace or confirm the heuristic root rule.
- Nested React route path joining (parent path + child path).
- Hand-scan ergonomics: a CLI scan needs `CODEATLAS_NODE` and `CODEATLAS_NODE_MODULES` when the CLI bin directory holds no toolchain copy. Packaging owns the permanent fix.
