# Report: tsconfig references and object-literal routes — done

Outcome: **done** on 2026-12-11. All five gates pass.
Slices: 3/3 -> done

## What changed

- G1 tsconfig references (node only):
  - `tsconfig.mjs` follows one level of `references` from the root config. Root `paths`/`baseUrl` win; referenced keys fill gaps in order. Referenced substitutions rewrite against the merged base (a referenced config without `baseUrl` contributes folder-relative substitutions, per the `tsc` rule). Folder-form references (`./app`) resolve to `./app/tsconfig.json`. Caps apply to the merged map. A bad referenced config loses only its own keys: the first invalid reference is reported and the merged root result stays in use.
  - `compiler-host.mjs` serves config content for any `tsconfig*.json`/`jsconfig*.json` basename inside the repo (realpath inside the repo, no node_modules segment on the real path, 1 MiB cap). References outside the repo are skipped.
- G2 object-literal routes (node analyzer):
  - `walk.mjs`: an object literal with `path` or `index: true` plus `Component`/`component`/`element` or a redirect property, in a file that imports `react-router`, `react-router-dom`, `vue-router`, or `@angular/router`, is a route item. A path-only object (navigation item) gives nothing. JSX `<Route>` handling is unchanged with its named-import gate.
  - `analysis.mjs`: literal paths emit the `endpoint` node in the parse phase. Constant paths (member access into a const object, template literals over const strings; only `const` declarations count) resolve in the checker phase. Index and pathless layout routes carry facet `ui.route=""`, names `(index)`/`(layout)`, and occurrence-suffixed ids, so two layouts in one file stay distinct. The `references` edge to the resolved component is Exact; a `.vue` default import resolves by import-specifier fallback (relative, `@/` alias, extensionless).
- New fixture `fixtures/router-objects` (README oracle, anchor `30bb0dd3...`): React data-router form with a layout route, an index route, a constant path, and a star route.

## Evidence (orchestrator, own commands, 2026-12-11)

- Red first per slice: G1 node tests (solution root, root-wins, invalid reference, subfolder base), G2 node tests (data-router objects, Angular/Vue shapes, template constants, navigation exclusion).
- `dotnet test CodeAtlas.slnx` -> exit 0: 2,282 passed, 0 failed (Frontend 171).
- `npm test --prefix src/CodeAtlas.Analyzers.Frontend/node` -> 180 pass, 0 fail.
- Anchors unchanged: react-tsx `ac836058...`, angular-ts `fd083fbb...`, react-router `9d24e12c...`, web-js `38eb9a9e...`.
- Real-world rescan of /Users/aaron.noels/DEV/cart-coll-portal: unresolved imports 199 -> 7; diagnostics 205 -> 11; route endpoint nodes 0 -> 19. The two layout routes in `src/router.ts` (public `Root`, protected `Protected`) are distinct nodes `route::(layout)#1@src/router.ts` and `#2`. Remaining entry-point noise: 27 generated API hooks and other unused exports still qualify as root candidates (known root-rule limit, next slice candidate).

## Reviews

- Fresh reviewer (session `ses_d9ae0e50effektTPWwyP4MFbal`, never the author): ship with notes. Mediums: invalid reference discarded root keys; merged paths kept the wrong base for subfolder configs; empty-path routes collided per file.
- Fix round 1: bad reference loses only its keys; substitution rewrite against the merged base; occurrence ordinals for empty-path ids; const-only constant resolution; host rejects config realpaths inside node_modules; wider Vue fallback.
- Confirmation 1: block on one residual medium (subfolder config without `baseUrl` merged folder-relative substitutions unchanged).
- Fix round 2: effective ref base falls back to the config folder; rewrite against the merged base (repo root when the merged result has no baseUrl). New node test for the subfolder-without-baseUrl case.
- Confirmation 2: pass, with file and line evidence.

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests per slice; G1 then G2 in order |
| protection | pass | node analyzer, tests, one new fixture; host stays hermetic; old anchors unchanged |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2282 pass; node tests 180 pass; portal rescan counts in this report; trace/run.jsonl seq 5-6 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9ae0e50effektTPWwyP4MFbal, verdict: ship with notes; confirmation pass after two fix rounds |
| report | pass | this file; journal: decisions.md +1 section, workspace.md frontend fact, adoption.md test count; trace/run.jsonl seq 8 |

## Docs impact

`knowledge/decisions.md` (new section), `knowledge/workspace.md` (frontend analyzer row), `knowledge/adoption.md` (test counts). `scripts/` stays untracked and outside this commit, as before.

## Open (next runs)

- Root-rule tightening: exclude generated folders and test files from root candidacy; confirm roots from bootstrap files.
- Nested route path joining (parent path + child path); facets hold leaf paths today.
- Angular lazy routes (`loadComponent`, `loadChildren`) give a node without an edge today.
- A referenced config that itself references a third config: ignored (one level by design).
