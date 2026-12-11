# Fixture vue-ts

Read-only oracle for the frontend analyzer (`frontend-ts`). See `runs/20261209-frontend-analyzer/CONTRACT.md` sections 3 and 7.
It is a small Vue 3 + TypeScript app (`src/`) and an ASP.NET project (`Api/`). Nothing is installed: `vue` and `axios` are only listed in `package.json`.
IDs below follow CONTRACT section 3. Paths are repo-relative (the repo root is this folder, so the paths start at `src/`).

## 1. Files

| Path | Language | Analyzed |
| --- | --- | --- |
| `src/main.ts` | typescript | yes |
| `src/types.ts` | typescript | yes |
| `src/types.d.ts` | typescript | NO (declaration file, skipped) |
| `src/util/format.ts` | typescript | yes |
| `src/api/orders.ts` | typescript | yes |
| `src/App.vue` | vue (`<script setup>`) | yes |
| `src/components/OrderList.vue` | vue (`<script setup>`) | yes |
| `src/components/OrderRow.vue` | vue (options API, plain `<script>`) | yes |
| `src/components/OrderDetail.vue` | vue (`<script setup>`) | yes |
| `Api/**/*.cs` | csharp (copy of `fixtures/web-js/Api`, `diff -r` clean) | by the C# analyzer |
| `package.json`, `tsconfig.json` | config | not analyzed (`tsconfig.json` gives `baseUrl` and `paths` only) |

Total: 8 file nodes from `frontend-ts` (`file::src/...`).

## 2. Expected nodes of `frontend-ts` (without callsites)

File nodes: `file::src/main.ts`, `file::src/types.ts`, `file::src/util/format.ts`, `file::src/api/orders.ts`, `file::src/App.vue`, `file::src/components/OrderList.vue`, `file::src/components/OrderRow.vue`, `file::src/components/OrderDetail.vue`. Name = base name. Facet `core.language` = `typescript` (`.ts`) or `vue` (`.vue`).

Components (kind `type`, facets `vue.component=true`, `core.language=vue`):

| Id | Name | `vue.setup` |
| --- | --- | --- |
| `vue::src/App.vue` | `App` | true |
| `vue::src/components/OrderList.vue` | `OrderList` | true |
| `vue::src/components/OrderRow.vue` | `OrderRowItem` (from `defineComponent({ name })`) | false |
| `vue::src/components/OrderDetail.vue` | `OrderDetail` | true |

TypeScript declarations (all `ts.exported=true`, unless noted):

| Id | Kind | Name | Facets |
| --- | --- | --- | --- |
| `ts::src/types.ts#Order` | type | `Order` | `ts.kind=interface` |
| `ts::src/types.ts#Order.id` | field | `id` | `ts.kind=property` |
| `ts::src/types.ts#Order.total` | field | `total` | `ts.kind=property` |
| `ts::src/types.ts#OrderId` | type | `OrderId` | `ts.kind=type` |
| `ts::src/types.ts#Status` | type | `Status` | `ts.kind=enum` (enum members are not nodes) |
| `ts::src/util/format.ts#formatOrder` | callable | `formatOrder` | `ts.kind=function`, `ts.async=false` |
| `ts::src/util/format.ts#formatTotal` | callable | `formatTotal` | `ts.kind=function` (arrow function in a `const`), `ts.async=false` |
| `ts::src/api/orders.ts#IOrdersApi` | type | `IOrdersApi` | `ts.kind=interface` |
| `ts::src/api/orders.ts#IOrdersApi.list` | callable | `list` | `ts.kind=signature`, `ts.static=false`, `ts.async=false` |
| `ts::src/api/orders.ts#IOrdersApi.get` | callable | `get` | `ts.kind=signature`, `ts.static=false`, `ts.async=false` |
| `ts::src/api/orders.ts#OrdersApi` | type | `OrdersApi` | `ts.kind=class` |
| `ts::src/api/orders.ts#OrdersApi.list` | callable | `list` | `ts.kind=method`, `ts.static=false`, `ts.async=true` |
| `ts::src/api/orders.ts#OrdersApi.get` | callable | `get` | `ts.kind=method`, `ts.static=false`, `ts.async=true` |
| `ts::src/api/orders.ts#OrdersApi.create` | callable | `create` | `ts.kind=method`, `ts.static=false`, `ts.async=true` |
| `ts::src/api/orders.ts#OrdersApi.remove` | callable | `remove` | `ts.kind=method`, `ts.static=false`, `ts.async=true` |
| `ts::src/api/orders.ts#OrdersApi.base` | callable | `base` | `ts.kind=method`, `ts.static=true`, `ts.async=true` |
| `ts::src/api/orders.ts#listOrders` | callable | `listOrders` | `ts.kind=function`, `ts.async=true` |
| `ts::src/components/OrderList.vue#reload` | callable | `reload` | `ts.kind=function`, `ts.exported=false`, `ts.async=false` |
| `ts::src/components/OrderDetail.vue#load` | callable | `load` | `ts.kind=function`, `ts.exported=false`, `ts.async=false` |

Not nodes: `note` and `api` (consts that are not functions), the object-literal method `label` in `OrderRow.vue`, anything in `src/types.d.ts` (`legacy`, module `legacy-lib`), `src/main.ts` declarations (it has none).

Externals: `ext::npm:vue` (name `vue`), `ext::npm:axios` (name `axios`). No `ext::module:` node.

## 3. Expected edges of `frontend-ts` (without `contains` to callsites)

`declares` (Exact):
- file → each top-level type and callable of its file: `src/types.ts` → `Order`, `OrderId`, `Status`; `src/util/format.ts` → `formatOrder`, `formatTotal`; `src/api/orders.ts` → `IOrdersApi`, `OrdersApi`, `listOrders`.
- file → component for each of the four `.vue` files.
- type → member: `Order` → `Order.id`, `Order.total`; `IOrdersApi` → `.list`, `.get`; `OrdersApi` → `.list`, `.get`, `.create`, `.remove`, `.base`.
- component → top-level callable: `vue::src/components/OrderList.vue` → `...OrderList.vue#reload`; `vue::src/components/OrderDetail.vue` → `...OrderDetail.vue#load`.
- Resolved by the orchestrator: for a `.vue` file only the component declares the script callables. `file::src/components/OrderList.vue` does NOT declare `#reload`; tests assert this absence.

`depends_on` (Exact):

| From | To |
| --- | --- |
| `file::src/main.ts` | `ext::npm:vue` |
| `file::src/main.ts` | `file::src/App.vue` |
| `file::src/App.vue` | `file::src/components/OrderList.vue` |
| `file::src/App.vue` | `file::src/components/OrderDetail.vue` |
| `file::src/components/OrderList.vue` | `file::src/api/orders.ts` |
| `file::src/components/OrderList.vue` | `file::src/components/OrderRow.vue` |
| `file::src/components/OrderRow.vue` | `ext::npm:vue` |
| `file::src/components/OrderRow.vue` | `file::src/util/format.ts` |
| `file::src/components/OrderDetail.vue` | `file::src/api/orders.ts` |
| `file::src/api/orders.ts` | `ext::npm:axios` |
| `file::src/util/format.ts` | `file::src/types.ts` (`import type`) |

`@/types`, `@/api/orders`, `@/components/...` and `@/util/format` resolve through `paths` `@/*` → `src/*`. `src/types.ts` imports nothing. No Unresolved `depends_on`.

`calls` (callable → callable, Exact):

| From | To |
| --- | --- |
| `ts::src/api/orders.ts#listOrders` | `ts::src/api/orders.ts#OrdersApi.list` |
| `ts::src/components/OrderList.vue#reload` | `ts::src/api/orders.ts#listOrders` |
| `ts::src/components/OrderDetail.vue#load` | `ts::src/api/orders.ts#OrdersApi.get` |

No other `calls` edge. `fetch` and `axios.delete` do not resolve to an emitted node (no lib, no `node_modules`). `formatOrder(...)` in `OrderRow.vue` sits in an object-literal method, which is not an emitted callable, so it gives no edge. `createApp(App).mount(...)` and `new OrdersApi()` in `OrderDetail.vue` are at top level: no `from`, no edge.

`references` (Exact):
- callable → type for `new X()`: `ts::src/api/orders.ts#listOrders` → `ts::src/api/orders.ts#OrdersApi`. The `new OrdersApi()` in `OrderDetail.vue` is at script top level: no edge.
- component tree (all Exact, tag resolves through an import in the script):

| From | To | Tag |
| --- | --- | --- |
| `vue::src/App.vue` | `vue::src/components/OrderList.vue` | `<OrderList />` |
| `vue::src/App.vue` | `vue::src/components/OrderDetail.vue` | `<order-detail />` (matches identifier `OrderDetail`) |
| `vue::src/components/OrderList.vue` | `vue::src/components/OrderRow.vue` | `<OrderRow />` |

NO edge and NO diagnostic: `<RouterView />` (library component, no import, no `.vue` file of that name), `<el-button>` (same), and the HTML tags `div`, `ul`, `li`, `section`. `OrderRow.vue` and `OrderDetail.vue` use no component tags.
The component name `OrderRowItem` does not matter for resolution: `OrderList` finds `OrderRow` through the import identifier. No Heuristic `references` edge exists in this fixture.

`implements` (Exact): `ts::src/api/orders.ts#OrdersApi` → `ts::src/api/orders.ts#IOrdersApi`. No `inherits` edge.

## 4. Call sites in `src/api/orders.ts`

Same seven calls as `fixtures/web-js/web/app.js` (the same as the web-js fixture). Column is the 1-based start of the call expression (`fetch` or `axios`). Language `typescript`. Id `callsite::src/api/orders.ts#<line>:<col>`. Each call is in one method:
`OrdersApi.list` (line 12), `.get` (15), `.create` (18), `.remove` (21), and `OrdersApi.base` (24, 25, 26).

| Line:Col | Source | Call site Name | Expected linker result |
| --- | --- | --- | --- |
| 12:12 | `fetch("/api/orders")` | `GET /api/orders` | one `consumes` edge to `endpoint::GET /api/orders`, Exact |
| 15:12 | `` fetch(`/api/orders/${id}`) `` | `GET /api/orders/{}` | two candidates, `http.candidates=2`: Heuristic edges to `endpoint::GET /api/orders/{}` and `endpoint::GET /api/orders/new` |
| 18:12 | `fetch("/api/orders", { method: "POST" })` | `POST /api/orders` | one `consumes` edge to `endpoint::POST /api/orders`, Exact |
| 21:12 | `axios.delete("/api/orders/" + id)` | `DELETE <dynamic>` | `http.dynamic=true`; Unresolved edge to `ext::http <dynamic>`, diagnostic `link.http-dynamic` |
| 24:11 | `fetch("/api/missing")` | `GET /api/missing` | Unresolved edge to `ext::http GET /api/missing`, diagnostic `link.http-no-endpoint` |
| 25:11 | `fetch("/api/orders/new")` | `GET /api/orders/new` | two candidates, `http.candidates=2`: Heuristic edges to `endpoint::GET /api/orders/new` and `endpoint::GET /api/orders/{}` |
| 26:11 | `fetch(url)` | `GET <dynamic>` | `http.dynamic=true`; Unresolved edge to `ext::http <dynamic>`, diagnostic `link.http-dynamic` |

Node raw values: 15 gives `rawPath` `/api/orders/{}`, 21 and 26 give `rawPath` null, 18 gives `method` `POST`, 21 gives `method` `DELETE`.
Ignored (no call site): line 2 (call in a line comment) and line 3 (call text inside a string).
Each call site has a `contains` edge from `file::src/api/orders.ts`.

Endpoints (6, same as `fixtures/web-js/README.md`): `GET /api/orders`, `GET /api/orders/{}`, `POST /api/orders`, `DELETE /api/orders/{}`, `GET /api/orders/new`, `GET /health`.
Totals: 7 call sites, 9 `consumes` edges (1 + 2 + 1 + 1 + 1 + 2 + 1), 2 diagnostics `link.http-dynamic`, 1 diagnostic `link.http-no-endpoint`. `endpoint::DELETE /api/orders/{}` and `endpoint::GET /health` have no consumer.

## 5. Expected diagnostics

- From `frontend-ts`: none. No syntax errors, no unresolved imports, no `frontend.vue-no-script`, no `frontend.tsconfig-invalid`.
- From the linker: only those listed in section 4.
- UNSURE: with `noLib` the checker may report semantic errors (for example `Response`, `Promise`). The contract says no semantic errors are reported, so none are expected.

## 6. Notes

- `src/types.d.ts` is a declaration file: no file node, no diagnostic. Its module `legacy-lib` is imported by no file.
- `package.json` lists `vue` and `axios`, but they are never installed. `vue` and `axios` are therefore externals (`ext::npm:`).
- Plain `.js` files: none in this fixture.
