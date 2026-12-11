# Fixture react-router

Read-only oracle for React Router route facts in the `frontend-ts` analyzer
(run 20261211-frontend-entrypoints). Nothing is installed: `react`, `react-dom`, and
`react-router` are only listed in `package.json`. Paths are repo-relative.
Verified against a real scan (isolated and `--in-process` give the same snapshot
`9d24e12ce95a25ce4664880e58e9b79e16ccdc6a60889313b69d0f55e5dfb051`).

## Files

| Path | Language | Analyzed |
| --- | --- | --- |
| `src/main.tsx` | typescript | yes |
| `src/App.tsx` | typescript | yes |
| `src/pages/Home.tsx` | typescript | yes |
| `src/components/Layout.tsx` | typescript | yes |
| `package.json` | config | not analyzed |

## Expected nodes of `frontend-ts`

File nodes (facet `core.language=typescript`): `file::src/main.tsx`, `file::src/App.tsx`,
`file::src/pages/Home.tsx`, `file::src/components/Layout.tsx`.

Callables (kind `callable`): `ts::src/App.tsx#App`, `ts::src/pages/Home.tsx#Home`,
`ts::src/components/Layout.tsx#Layout`.

Route endpoints (kind `endpoint`, facets `ui.route`, `ui.framework=react-router`,
`core.language=typescript`):

| Id | Name (`ui.route`) | Target component |
| --- | --- | --- |
| `route::/@src/App.tsx` | `/` | `ts::src/pages/Home.tsx#Home` |
| `route::/app@src/App.tsx` | `/app` | `ts::src/components/Layout.tsx#Layout` |

Externals: `ext::npm:react-dom`, `ext::npm:react-router`.

## Expected edges of `frontend-ts`

`declares` (Exact): each file declares its callable (except `main.tsx`).

`depends_on` (Exact): `main.tsx` → `ext::npm:react-dom`, `src/App.tsx`;
`App.tsx` → `ext::npm:react-router`, `src/pages/Home.tsx`, `src/components/Layout.tsx`.

`references` (Exact, facet `ui.route=<path>`): route node → page component.

- `route::/@src/App.tsx` → `ts::src/pages/Home.tsx#Home`
- `route::/app@src/App.tsx` → `ts::src/components/Layout.tsx#Layout`

`calls` (Exact, facet `react.jsx=true`): `App` → `Home` and `App` → `Layout`, from the
JSX tags inside the `element` attributes.

## Expected diagnostics

None from `frontend-ts`.

## Flow consequence

`list_entry_points` returns both route nodes and the root component `App`.
`trace_flow` from `route::/@src/App.tsx` reaches `Home` at depth 1 through `references`.
