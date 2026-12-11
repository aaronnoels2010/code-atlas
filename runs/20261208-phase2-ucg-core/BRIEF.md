# Brief: phase2-ucg-core

Goal:        A developer or an agent can rely on a versioned Universal Code Graph schema (`ucg/1`). Every snapshot validates against it. Symbol IDs are fully qualified and never collide. Two snapshots can be diffed down to the changed symbols. A linker framework adds cross-language edges, proven by one linker: JavaScript HTTP call to ASP.NET route.
Type:        feature
Deliverable: repo change in src/ and tests/ of CodeAtlas.slnx; new fixture `fixtures/web-js/`; CLI command `diff`; knowledge/decisions.md (ADR-002 decided, schema v1 rules) and workspace.md updated
Exit test:   1) `dotnet test CodeAtlas.slnx` green, 0 warnings.
             2) Schema: `SchemaValidator` accepts every fragment and snapshot produced from `fixtures/csharp-mixed` and `fixtures/web-js`. Each invalid case gives its own error code, with a red-then-green test: dangling edge endpoint, duplicate node ID, unknown node or edge kind, unknown confidence, absolute or non-NFC path, invalid span, facet key without a namespace prefix.
             3) Identity (ADR-002): parameter types in callable IDs are fully qualified. A fixture pair `A.Foo` and `B.Foo` used as overloaded parameter types gives two distinct IDs and no `csharp.id-collision`. The new regression anchor for `scan fixtures/csharp-mixed` is recorded in decisions.md with its reason.
             4) Diff: `codeatlas diff <snapshotA> <snapshotB>` lists added, removed and changed nodes and edges by ID, and lists span-only changes apart as `moved`. On a copy of the fixture: (a) changing one call inside one method lists only that callable and its changed edges; (b) inserting a blank line at the top of a file lists only `moved` entries, and `--ignore-moves` prints an empty diff with exit 0. Exit code: 0 no difference, 1 difference found, 2 usage error.
             5) Linker: on `fixtures/web-js`, the linker creates `endpoint` nodes from ASP.NET attribute routes, an `exposes` edge from each action to its endpoint, and a `consumes` edge from each JavaScript call site to the matching endpoint. Match is on HTTP method and normalised path template. A call with no match gives an `Unresolved` edge to an `ext:http` node and a diagnostic. Two candidate endpoints give `Heuristic` edges to both. Output is deterministic (scan twice, same snapshot ID; scan from a copy in another directory, same ID).
             6) Reader: `SnapshotReader` accepts `ucg/1` only and gives a clear error for `ucg/0`. The MCP server and the existing CLI commands work on a `ucg/1` snapshot (existing tests adapted, no new MCP tool).
             7) Fresh spec review and fresh quality review: no important defect proven by experiment.
Level:       L1
Delegation:  readers+writers
Constraints: Exact rules are in CONTRACT.md of this run (it extends the phase 0 contract). New projects: `CodeAtlas.Analyzers.Web` (JavaScript call-site stub) and `CodeAtlas.Linkers` (with test projects). No push, no commit. One writer per path. Follow TDD (red then green, show the failing assertion). Do not start before run 20261208-phase1-hardening is closed, because both runs write to Core and the C# analyzer. Keep user-visible strings in the per-project text classes. The review rule from run 3 stays: `block` only for an important finding proven by an experiment or a traced scenario. No extra hostile-input work: the hardening caps stay as they are, and new parsing code (route attributes, JavaScript call sites) must be linear-time and size-capped from the start.

## Scope

In:
1. Schema `ucg/1`. Node kinds add `endpoint` and `callsite`. Edge kinds add `exposes` and `consumes`. Facet keys must carry a namespace prefix (for example `dotnet.partial`). `SchemaValidator` in Core with stable error codes. `ucg/0` snapshots are rejected (assumption: no customer data exists yet).
2. ADR-002: fully qualified parameter types in callable IDs, nested and generic types included. IDs stay deterministic across machines. Existing tests and the contract addenda are updated by the owning slice.
3. Snapshot diff in Core (`SnapshotDiff`) and CLI command `diff`. Moves (span-only changes) are a separate category.
4. Linker framework in Core: `ILinker { string Id; string Version; GraphFragment Link(Graph graph); }`. Linkers run after all analyzers, read the merged graph, and add fragments. The linker ID and version enter the manifest next to the analyzer versions.
5. One linker, `HttpRouteLinker`, plus its inputs:
   - C# side (in `CodeAtlas.Analyzers.CSharp`): endpoint facts from `[HttpGet|HttpPost|HttpPut|HttpDelete|HttpPatch("template")]`, `[Route("template")]` on class and action, with `[controller]` and `[action]` tokens.
   - JavaScript side: a minimal call-site extractor, `fetch("literal")` and `fetch(\`template ${x}\`)` with an optional `{ method: "POST" }` option, plus `axios.get|post|put|delete|patch("literal")`. This is a stub to feed the linker. The real frontend analyzer is phase 5 and replaces it. The scanner marks `.js`, `.mjs` and `.ts` files as language `javascript` or `typescript`; only `.js` and `.mjs` are read.
   - Extractor and linker are linear time, with a 1 MiB file cap and a diagnostic on overflow.
6. Fixture `fixtures/web-js/`: one ASP.NET Core project with a controller (token routes, two actions with the same path but different methods, one action with a route parameter), one JavaScript folder with matched calls, an unmatched call and an ambiguous call. Read-only after the scaffold slice.

Out: SCIP import, incremental scan and its equality test, storage engine (ADR-004), other linkers (SQL and tables, messaging, COBOL, JCL), a real JavaScript or TypeScript analyzer, OpenAPI input, new MCP tools (`diff_snapshots` stays planned), L2 semantic overlay, process isolation of analyzers (ADR-003), phase 3 .NET depth.

## Assumptions (recorded, reversible)

- `ucg/0` is not supported after this run. No external snapshot exists.
- The JavaScript extractor is a stub with a fixed, small pattern set. Dynamic URLs (variables, concatenation) give an `Unresolved` call-site edge, never a guess.
- Linker edges are `Exact` only when method and normalised path match one endpoint. Several matching endpoints give `Heuristic` edges. A route parameter on one side and a literal segment on the other counts as a match with `Heuristic`.
- Path normalisation: lower-case scheme and host are not used (paths only), a leading `/` is added, a trailing `/` is removed, every `{name}`, `{name:constraint}` and `${expr}` segment becomes `{}`, and case of literal segments is kept (ASP.NET routing is case-insensitive, so matching compares lower-case; the display keeps the original).
- The regression anchor changes once, because IDs change. The run records the old and the new value and the reason.

## Source

- runs/20261207-architecture-plan/ARCHITECTURE-PLAN.md sections 4 and 5, phase table row 2, ADR-002
- runs/20261207-phase0-csharp-skeleton/CONTRACT.md (the contract to extend)
- knowledge/decisions.md (open items, deferred list)
