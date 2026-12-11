# Fixture router-objects

Read-only oracle for object-literal route facts in the `frontend-ts` analyzer
(run 20261211-router-objects-alias). It uses the React Router data-router form:
`createBrowserRouter` with route objects, path constants, and a spread children array.
Nothing is installed: `react`, `react-dom`, and `react-router` are only listed in
`package.json`. Paths are repo-relative.
Verified against a real scan (isolated and `--in-process` give the same snapshot
`30bb0dd3de56f8fdc97a3747a0f1c221786bcaebbfb6537e73c403cf113ed0e3`).

## Files

| Path | Language | Analyzed |
| --- | --- | --- |
| `src/main.tsx` | typescript | yes |
| `src/router.ts` | typescript | yes |
| `src/shared/constants/routes.ts` | typescript | yes |
| `src/pages/Home.tsx` | typescript | yes |
| `src/pages/UserPage.tsx` | typescript | yes |
| `package.json` | config | not analyzed |

## Expected route nodes of `frontend-ts`

Kind `endpoint`, facets `ui.route`, `ui.framework=react-router`, `core.language=typescript`:

| Id | Name | Facet `ui.route` | Target |
| --- | --- | --- | --- |
| `route::(layout)#1@src/router.ts` | `(layout)` | `""` | `ts::src/router.ts#Root` |
| `route::(index)#1@src/router.ts` | `(index)` | `""` | `ts::src/pages/Home.tsx#Home` |
| `route::/users/:id@src/router.ts` | `/users/:id` | `/users/:id` | `ts::src/pages/UserPage.tsx#UserPage` |
| `route::*@src/router.ts` | `*` | `*` | `ts::src/router.ts#NotFound` |

The layout route has a `Component` but no `path`. The index route has `index: true`.
The `/users/:id` path is a constant member (`ROUTES.USER.PATH`), resolved by the checker.

## Expected edges of `frontend-ts`

`references` (Exact, facet `ui.route=<path>`): route node → target component, per the table.

Other facts: file nodes for all five sources, `declares` per file, `depends_on` for
imports (`react-router`, `react-dom`, local files), callables `Root`, `NotFound`, `Home`,
`UserPage`. No `calls` edges: `main.tsx` renders at top level.

## Expected diagnostics

None from `frontend-ts`.

## Flow consequence

`list_entry_points` returns the four route nodes (and no root component: `Root` and `Home`
have incoming `references` from their route nodes). `trace_flow` from
`route::(layout)#1@src/router.ts` reaches `Root` at depth 1.
