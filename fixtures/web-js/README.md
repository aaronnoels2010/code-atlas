# Fixture web-js

Read-only fixture for phase 2 (see `runs/20261208-phase2-ucg-core/CONTRACT.md` sections 3, 4 and 8).
`Api/` is one ASP.NET-style project. `Api/Stubs.cs` holds local stand-ins for the MVC attributes, so the code compiles without NuGet packages. `web/app.js` holds the JavaScript call sites.

## Endpoints (from `Api/Controllers`)

| Action | Template composed | Endpoint Id |
| --- | --- | --- |
| `OrdersController.List` | `api/[controller]` -> `api/Orders` | `endpoint::GET /api/orders` |
| `OrdersController.Get` | `api/Orders/{id:int}` | `endpoint::GET /api/orders/{}` |
| `OrdersController.Create` | `api/Orders` | `endpoint::POST /api/orders` |
| `OrdersController.Delete` | `api/Orders/{id}` | `endpoint::DELETE /api/orders/{}` |
| `OrdersController.New` | `api/Orders/new` | `endpoint::GET /api/orders/new` |
| `HealthController.Check` | `health` | `endpoint::GET /health` |

`Api/Types/Overloads.cs` has `A.Foo`, `B.Foo` and two `Take` overloads (identity test: `Take(A.Foo)` and `Take(B.Foo)`).

## Call sites in `web/app.js`

Column is the 1-based start of the call expression (`fetch` or `axios`). All call sites are in `load`.

| Line:Col | Source | Call site Name | Expected linker result |
| --- | --- | --- | --- |
| 6:9 | `fetch("/api/orders")` | `GET /api/orders` | one `consumes` edge to `endpoint::GET /api/orders`, Exact |
| 7:9 | `` fetch(`/api/orders/${id}`) `` | `GET /api/orders/{}` | two candidates, `http.candidates=2`: Heuristic edges to `endpoint::GET /api/orders/{}` (equal text, but several candidates) and `endpoint::GET /api/orders/new` |
| 8:9 | `fetch("/api/orders", { method: "POST" })` | `POST /api/orders` | one `consumes` edge to `endpoint::POST /api/orders`, Exact |
| 9:9 | `axios.delete("/api/orders/" + id)` | `DELETE <dynamic>` | `http.dynamic=true`; Unresolved edge to `ext::http <dynamic>`, diagnostic `link.http-dynamic` |
| 10:9 | `fetch("/api/missing")` | `GET /api/missing` | Unresolved edge to `ext::http GET /api/missing`, diagnostic `link.http-no-endpoint` |
| 11:9 | `fetch("/api/orders/new")` | `GET /api/orders/new` | two candidates, `http.candidates=2`: Heuristic edges to `endpoint::GET /api/orders/new` and `endpoint::GET /api/orders/{}` |
| 12:9 | `fetch(url)` | `GET <dynamic>` | `http.dynamic=true`; Unresolved edge to `ext::http <dynamic>`, diagnostic `link.http-dynamic` |

Ignored (must give no call site): line 2 (call in a line comment) and line 3 (call text inside a string).

Totals: 7 call sites, 6 endpoints, 9 `consumes` edges (line 6 (1) + 7 (2) + 8 (1) + 9 (1) + 10 (1) + 11 (2) + 12 (1)), 2 diagnostics `link.http-dynamic`, 1 diagnostic `link.http-no-endpoint`. `endpoint::DELETE /api/orders/{}` and `endpoint::GET /health` have no consumer.
