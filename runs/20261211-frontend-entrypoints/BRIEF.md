# Brief: frontend entry points — root components and React routes

Goal:        `list_entry_points` also returns frontend root components. A React `<Route>` becomes an endpoint node, so a flow trace can start at a frontend route. This closes the gap found on 2026-12-11: both tools returned 0 entry points on fixtures/react-tsx and fixtures/angular-ts.
Type:        feature
Deliverable: src/CodeAtlas.Core/FlowQueries.cs, src/CodeAtlas.Analyzers.Frontend/FrontendMapper.cs, src/CodeAtlas.Analyzers.Frontend/node/lib/walk.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/analysis.mjs, tests/CodeAtlas.Core.Tests/FlowQueriesTests.cs, tests/CodeAtlas.Analyzers.Frontend.Tests/ReactAngularE2ETests.cs, src/CodeAtlas.Analyzers.Frontend/node/test/react-angular.test.mjs, fixtures/react-router/README.md, fixtures/react-router/package.json, fixtures/react-router/src/main.tsx, fixtures/react-router/src/App.tsx, fixtures/react-router/src/pages/Home.tsx, fixtures/react-router/src/components/Layout.tsx, knowledge/workspace.md, knowledge/decisions.md, knowledge/adoption.md, runs/20261211-frontend-entrypoints/BRIEF.md, runs/20261211-frontend-entrypoints/RUN.md, runs/20261211-frontend-entrypoints/REPORT.md, runs/20261211-frontend-entrypoints/trace/run.jsonl
Exit test:   dotnet test CodeAtlas.slnx
Level:       L1
Delegation:  readers+writers
Tier:        T2 standard
Budget:      2 slices (G1 root rule, G2 React routes), 2 retries per gate, block on the third failure
Constraints: Local commit only, never push. No HTTP route or linker change. Anchors for fixtures/react-tsx, fixtures/angular-ts, fixtures/web-js, fixtures/jcl-basic stay unchanged. Angular and Vue router object literals are out of scope and recorded as a follow-up run.

## Slice G1: root components in FlowQueries.EntryPoints (Core only)

Rule: a node with extractor `frontend-ts`, kind `callable` or `type`, no incoming `calls` edge, no incoming `references` edge, and at least one outgoing `calls`, `references`, or `depends_on` edge.

Exit tests: synthetic graph (root callable qualifies; used child with incoming calls does not; leaf with no outgoing flow edge does not; plain callable does not); real scans: fixtures/react-tsx gives exactly `ts::src/App.tsx#App`; fixtures/angular-ts gives exactly `AppComponent`.

## Slice G2: React `<Route>` endpoint nodes (frontend analyzer)

1. `walk.mjs`: a JSX element with tag `Route` collects `path` (string literal attribute) and `element` (the component identifier inside the element attribute). A Route without a string path gives no item.
2. `analysis.mjs`: resolve the element component with the checker, like JSX usage. Emit one `endpoint` node per route: id `route::<path>@<file>`, name = path, facets `ui.route=<path>`, `ui.framework=react-router`, `core.language=typescript`, span = the Route element. Emit one Exact `references` edge from the route node to the component. An unresolved component still emits the route node, without the edge.
3. `FrontendMapper.cs`: allow kind `endpoint` from the frontend analyzer.
4. New fixture `fixtures/react-router` (README is the oracle): main renders App; App renders Routes with two Route elements (Home page, Layout wrapper with a nested Orders page or a second top-level route). Keep the fixture small: two routes, two page components, one layout.
5. `trace_flow` from a route node reaches its page component at depth 1 through `references`. No Core change needs this: `references` is already a traversal kind and `endpoint` is already an entry point.

Exit tests: node test (route node facets, edge to resolved component, unresolved component keeps the node without edge, Route without path gives nothing); C# E2E test over the new fixture; hand MCP calls on the new fixture snapshot.

## Out of scope

- Angular `Routes` arrays and Vue Router `createRouter` routes. Next run.
- Nested route path joining (parent path + child path). The facet holds the literal path attribute only.
- Analyzer version bump. Precedent: run 20261211-react-angular-support added facts with no bump. Existing fixture anchors prove old facts unchanged.
