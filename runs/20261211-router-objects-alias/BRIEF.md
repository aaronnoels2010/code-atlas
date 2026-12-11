# Brief: tsconfig references for path aliases, and object-literal routes

Goal:        A scan of a repo with a solution-style root tsconfig resolves its path aliases. React data-router, Vue Router, and Angular route objects become endpoint nodes, so `list_entry_points` on a real app lists routes instead of heuristic noise.
Type:        feature
Deliverable: src/CodeAtlas.Analyzers.Frontend/node/lib/tsconfig.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/compiler-host.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/walk.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/analysis.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/edges.test.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/react-angular.test.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/hermetic.test.mjs, tests/CodeAtlas.Analyzers.Frontend.Tests/ReactAngularE2ETests.cs, fixtures/router-objects/README.md, fixtures/router-objects/package.json, fixtures/router-objects/src/main.tsx, fixtures/router-objects/src/router.ts, fixtures/router-objects/src/shared/constants/routes.ts, fixtures/router-objects/src/pages/Home.tsx, fixtures/router-objects/src/pages/UserPage.tsx, knowledge/workspace.md, knowledge/decisions.md, knowledge/adoption.md, runs/20261211-router-objects-alias/BRIEF.md, runs/20261211-router-objects-alias/RUN.md, runs/20261211-router-objects-alias/REPORT.md, runs/20261211-router-objects-alias/trace/run.jsonl
Exit test:   dotnet test CodeAtlas.slnx
Level:       L1
Delegation:  readers+writers
Tier:        T2 standard
Budget:      2 slices (G1 tsconfig references, G2 object-literal routes), 2 retries per gate, block on the third failure
Constraints: Local commit only, never push. Hermetic host rule stays: config content only from inside the repo, never through symlinks out of the repo, never from node_modules. One reference level only (a referenced config's own references are ignored). Existing anchors stay unchanged.

## Slice G1: tsconfig references (node only)

1. `loadPathOptions`: after the root config, follow its `references` (array of `{path}` objects or strings) one level. A reference without `.json` names a folder: append `tsconfig.json`.
2. Merge: root `paths`/`baseUrl` win. Referenced keys fill gaps in reference order. A referenced `baseUrl` resolves against the referenced file folder.
3. Caps from the current code apply to the merged result. A bad referenced config gives `frontend.tsconfig-invalid` for that file and the defaults for its keys.
4. `compiler-host.mjs`: config content is readable for any `tsconfig*.json`/`jsconfig*.json` basename inside the repo (realpath inside, size cap, no node_modules segment). Nothing else changes.
5. A referenced path that resolves outside the repo is skipped. A reference loop cannot occur: one level only.

Exit tests: node tests. (a) Solution root + referenced app config with `~/*` resolves an alias import. (b) Root key wins over referenced key. (c) Invalid referenced config gives one diagnostic and defaults. (d) Reference outside the repo is skipped with no diagnostics.

## Slice G2: object-literal routes (node analyzer)

1. `walk.mjs`: an object literal with a `path` or `index: true` property and a `Component`, `component`, or `element` property is a route item, when the file imports from `react-router`, `react-router-dom`, `vue-router`, or `@angular/router`. The framework facet names the matched package family (`react-router`, `vue-router`, `angular-router`).
2. Path forms: string literal (parse-phase node), or an expression the checker resolves to a constant string (checker-phase node, for example `ROUTES.X.PATH`). An index route yields path `""` with facet `ui.route=""`.
3. Component forms: identifier, or JSX element in `element`. Other forms (arrow, call, conditional) keep the route node without the edge.
4. `analysis.mjs`: same emission pattern as JSX routes. Literal paths emit in the parse phase. Constant paths emit in the checker phase after resolution. The `references` edge to the resolved component is Exact with facet `ui.route`.
5. Nested `children` arrays need no special code: the walk already visits every object literal.
6. JSX `<Route>` handling stays as-is (import gate now shares the router-import helper).

New fixture `fixtures/router-objects`: React data-router form. `src/router.ts` calls `createBrowserRouter` with a layout route object and a children array spread; paths come from `src/shared/constants/routes.ts`. README is the oracle.

Exit tests: node tests (React object routes with constant paths; Angular-shaped array with `component`; Vue-shaped `createRouter` routes; index route; local object with path/component but no router import gives nothing). C# E2E over the new fixture. Hand scan of /Users/aaron.noels/DEV/cart-coll-portal: unresolved-import diagnostics drop sharply; entry points list route endpoints and root components without the generated-hook flood.

## Out of scope

- Path joining for nested routes (parent path + child path). Facets hold literal or constant-resolved leaf paths.
- `extends` merging of path options (today: ignored).
- Angular `loadComponent`/`loadChildren` lazy routes.
