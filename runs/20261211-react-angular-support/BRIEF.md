# Brief: React and Angular support in the frontend analyzer

Goal:        A user can scan a React repo (`.tsx` and `.jsx`) and an Angular repo (TypeScript components plus `.html` templates) and get framework facts in the graph: JSX component usages as edges, Angular components with selector/template/imports facts, template component usages and event-handler edges.
Type:        feature
Level:       L1 (edits, tests, local commit; never push)
Delegation:  orchestrator; one writer slice W1 (node lib + scanner + fixtures + tests are one coupled path set); fresh reviewers (spec + quality, never the author)
Owner choice (user, 2026-12-11): "do react and angular now so I can test it as fast as possible" — minimum viable framework facts, speed over completeness.

## Deliverable

1. React: `.jsx` is a built-in extension with language `typescript`. JSX element usages (capitalized tag or member tag) in `.tsx`/`.jsx` produce a `calls` edge from the enclosing callable to the resolved component declaration, facet `react.jsx=true`. Unresolved or lowercase DOM tags produce no edge (as today for unresolved calls).
2. Angular: `.html` is a built-in extension with language `angular-template`. The frontend analyzer claims template files only when the same scan also holds a TypeScript or Vue file (plain-`.html` repos stay untouched).
3. Angular components: a class with an `@Component` decorator gets facets `angular.component=true` and, when present in the decorator: `angular.selector`, `angular.standalone`. `templateUrl` gives a `depends_on` edge from the class node to the template `file::` node (missing file: diagnostic `frontend.angular-template-missing`). Inline `template` strings are parsed as templates too.
4. Angular templates (external `.html` and inline): custom-element tags that match a known component selector give a `references` edge from the owning component class to the target component class (exact for one candidate, heuristic with facet `angular.candidates` for several). Standalone `imports: [...]` entries that resolve to component classes give the same `references` edge with facet `angular.imports=true`. Event bindings `(event)="method()"` give a `calls` edge from the component class to the method callable, facet `angular.event=<event name>`.
5. Two new read-only oracle fixtures: `fixtures/react-tsx/` and `fixtures/angular-ts/`, each with a README that lists the expected graph facts (ids, edges, diagnostics). Package names appear in `package.json` only; nothing is installed.
6. No analyzer version bump. Existing fixture anchors must not change: `vue-ts` stays `53d002be...7c87`, `web-js` stays `38eb9a9e...3198`, `csharp-mixed` stays `ffdbc731...4ea4`, both COBOL fixtures stay unchanged.

## Exit test (observable)

1. Red first: new tests fail before the change (`.jsx` file not analyzed; no JSX usage edge; no Angular component facets, template edge or event edge).
2. React fixture scan (isolated and `--in-process`, same snapshot ID): the App callable in `App.tsx` has `calls` edges (`react.jsx=true`) to the `Greeting` callable (`Greeting.tsx`) and the `UserBadge` callable (`UserBadge.jsx`). `useState` import gives a depends-on edge to `ext::npm:react`.
3. Angular fixture scan (isolated and `--in-process`, same snapshot ID): `AppComponent` class node has facets `angular.component=true`, `angular.selector=app-root`; a `depends_on` edge to `file::src/app/app.component.html`; `references` edges to `ChildComponent`; a `calls` edge tagged `angular.event` to the `onChildPicked` method. `ChildComponent` (inline template) has a `calls` edge tagged `angular.event` to its `select` method.
4. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green (count grows only).
5. Existing anchors unchanged (deliverable 6), isolated and in-process where the fixture applies.
6. Docs impact line: `knowledge/workspace.md` frontend row updated in this run; `knowledge/decisions.md` section at curation.

## Scope in

- `src/CodeAtlas.Scanner/RepositoryScanner.cs` (`.jsx`, `.html` mapping), `src/CodeAtlas.Scanner/RepoConfig.cs` (built-in extension list)
- `src/CodeAtlas.Analyzers.Frontend/FrontendAnalyzer.cs` (template language, sent-file rule)
- `src/CodeAtlas.Analyzers.Frontend/node/lib/walk.mjs`, `analysis.mjs`, `graph.mjs` (only if a small accessor is needed), `compiler-host.mjs` (only if `.jsx` serving needs it)
- `fixtures/react-tsx/**`, `fixtures/angular-ts/**` (new)
- Tests: `tests/CodeAtlas.Analyzers.Frontend.Tests/**` (new E2E test file), `src/CodeAtlas.Analyzers.Frontend/node/test/**` (new test file), scanner tests only if a mapping assert fits an existing file
- `knowledge/workspace.md` (frontend row)

## Scope out

- Angular routing, NgModules beyond standalone `imports`, pipes/directives facts, template property/interpolation edges, `.component.html` suffix conventions beyond plain `.html`
- React hooks semantics, JSX runtime/fragment edges, `.js` JSX (only `.jsx` and `.tsx`)
- The accepted frontend risks (heap exhaustion loses all facts, no partial answer at host kill) — separate runs
- Any push; any dependency addition (node lib stays dependency-free beyond the pinned toolchain)
