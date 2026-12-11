# Report: react-angular-support — done

Outcome: **done** on 2026-12-11. All five gates pass.

## What changed

- React: `.jsx` is a built-in extension (language `typescript`, `RepositoryScanner.cs`, `RepoConfig.cs`). JSX usages with a capitalized or member tag in `.tsx`/`.jsx` files give a `calls` edge from the enclosing callable to the resolved component declaration, facet `react.jsx=true` (`walk.mjs` collects the usages, `analysis.mjs` resolves them through the checker). Unresolved and lowercase DOM tags give no edge.
- Angular: `.html` is a built-in extension (language `angular-template`). The frontend analyzer claims template files only when the same scan also holds a TypeScript or Vue file. `@Component` classes get facets `angular.component=true`, `angular.selector`, `angular.standalone`. A `templateUrl` gives a `depends_on` edge to the template file node (missing file: diagnostic `frontend.angular-template-missing`); inline templates parse with the same scanner. Standalone `imports` entries that resolve by imported name (named, aliased, or default) to a component class give `references` edges (`angular.imports=true`). Template custom-element tags matched by selector give `references` edges (exact; heuristic with `angular.candidates` for several). Event bindings `(event)="method()"` give `calls` edges to the component method (`angular.event=<event>`).
- Fixtures: `fixtures/react-tsx/` and `fixtures/angular-ts/` with README oracles (nothing installed; package names only in `package.json`).
- No analyzer version bump; existing anchors unchanged.

Docs impact: `knowledge/workspace.md` (frontend row), `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,182). Fixture READMEs are the per-fixture oracles.

## Evidence (orchestrator, own commands)

- Red first: 3 node tests + 2 C# tests failed for the right reasons (`evidence/red-w1.txt`, local).
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,182 pass, 0 fail (was 2,176; +3 Frontend E2E cases, +3 Scanner mapping asserts). Node tests: 166 pass, 0 fail.
- CLI fixture scans (isolated = `--in-process`): react-tsx `ac836058...` (9 nodes, 10 edges, 0 diagnostics), angular-ts `fd083fbb...` (10 nodes, 13 edges, 0 diagnostics), vue-ts `53d002be...7c87` unchanged. Decisive facts inspected in the snapshots: two `react.jsx=true` calls edges (App->Greeting, App->UserBadge), `depends_on` to `ext::npm:react`; Angular facets on both components, template `depends_on` edge, `references` to ChildComponent, `angular.event=click` calls to `onChildPicked` and `select`.
- Fix-round evidence: hostile 450 KB template CLI scan 0.92 s total wall (pre-fix regex probe: 12 s at 440 KB, 60 s at 990 KB); imports probes red in `evidence/red-w1-r1.txt`, default-import red in `evidence/red-w1-r2.txt` (local).

## Reviews

- Round 1: spec ship-with-notes (minor: scanner-map asserts added in fix round 1); quality BLOCK (quadratic template regex, deadline ignored for templates, imports edges ignoring the imported name).
- Fix round 1: linear template scanner, deadline gates, imported-name matching (named/aliased/default via `bindingDetails`), aliased `@Component`, comma-split selectors, backslash `templateUrl`, self-filter; +4 node tests, +3 scanner asserts.
- Confirmation 1: BLOCK on one defect — default imports never matched. Fix round 2: `isDefault` tracking for all three default-export forms. Confirmation 2: PASS (probes: all three forms edge correctly, non-component default gives no edge).

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–6; one writer slice |
| protection | pass | only scope-in paths plus recorded A4 (`request.mjs` allowlist) and A5 (`allowJs`); no new dependency; no version bump |
| evidence | pass | red→green, build, 2,182 tests, node 166, fixture IDs isolated = in-process, anchors unchanged |
| second-opinion | pass | spec ship-with-notes; quality BLOCK ×1 fixed; confirmation BLOCK ×1 fixed; confirmation 2 PASS |
| report | pass | this file; journal: decisions.md +1 section, workspace.md frontend row, adoption.md test count |

## Accepted risks (out of scope, unchanged)

- Angular routing, NgModules beyond standalone `imports`, template property/interpolation edges; React hooks semantics; JSX in plain `.js`.
- Older frontend risks stay open: heap exhaustion in the check phase can lose all frontend facts; no partial answer at the host kill.
- One `references` edge carries either `angular.imports=true` or `angular.template=true` when both facts hit the same target (single edge key); the edge itself is correct.
