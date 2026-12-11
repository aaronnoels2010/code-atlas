# Fixture react-tsx

Read-only oracle for React support in the `frontend-ts` analyzer (run 20261211-react-angular-support).
It is a small React app: TypeScript `.tsx` files plus one `.jsx` file. Nothing is installed:
`react` and `react-dom` are only listed in `package.json`. Paths are repo-relative.
Verified against a real scan (isolated and `--in-process` give the same snapshot).

## Files

| Path | Language | Analyzed |
| --- | --- | --- |
| `src/main.tsx` | typescript | yes |
| `src/App.tsx` | typescript | yes |
| `src/components/Greeting.tsx` | typescript | yes |
| `src/components/UserBadge.jsx` | typescript (`.jsx` is a built-in extension) | yes |
| `package.json` | config | not analyzed |

## Expected nodes of `frontend-ts`

File nodes (facet `core.language=typescript`): `file::src/main.tsx`, `file::src/App.tsx`,
`file::src/components/Greeting.tsx`, `file::src/components/UserBadge.jsx`.

Callables (kind `callable`, `ts.kind=function`):

| Id | Name |
| --- | --- |
| `ts::src/App.tsx#App` | `App` |
| `ts::src/components/Greeting.tsx#Greeting` | `Greeting` |
| `ts::src/components/UserBadge.jsx#UserBadge` | `UserBadge` |

Externals: `ext::npm:react`, `ext::npm:react-dom`.

## Expected edges of `frontend-ts`

`declares` (Exact): each file declares its callable (`main.tsx` declares none).

`depends_on` (Exact):

- `file::src/main.tsx` → `ext::npm:react-dom`, `file::src/App.tsx`
- `file::src/App.tsx` → `file::src/components/Greeting.tsx`, `file::src/components/UserBadge.jsx`
- `file::src/components/Greeting.tsx` → `ext::npm:react`

`calls` (Exact, facet `react.jsx=true`): JSX usages of capitalized components inside a callable.

- `ts::src/App.tsx#App` → `ts::src/components/Greeting.tsx#Greeting` (`<Greeting name="Ada" />`)
- `ts::src/App.tsx#App` → `ts::src/components/UserBadge.jsx#UserBadge` (`<UserBadge userId={7} />`)

No JSX edge: `<App />` in `main.tsx` (script top level, no enclosing callable), and the lowercase
DOM tags `main`, `p`, `strong`.

## Expected diagnostics

None from `frontend-ts`.
