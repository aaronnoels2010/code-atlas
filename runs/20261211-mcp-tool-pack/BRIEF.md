# Brief: MCP tool pack (impact, dependencies, diagnostics, diff, pagination)

Goal:        The MCP server answers the next four question classes: transitive blast radius, file/module dependencies, scan health (diagnostics), and snapshot diff — plus paging past the old hard cap of 50 items on the existing list tools.
Type:        feature
Level:       L1 (edits, tests, local commit; never push)
Delegation:  orchestrator; one writer slice W1; fresh reviewers (spec + quality, never the author)
Owner choice (user, 2026-12-11): "ok start now" — first item of the resolution order proposed in chat (MCP tool pack before linkers and fixes).

## Deliverable

1. Pagination on existing list tools: `search_symbols` accepts `limit` 1..200 (default 50) and `offset` (default 0). `get_callers` and `get_callees` gain the same `limit`/`offset` args (defaults keep today's behavior). Every paged result carries `count` (items in this page), `total` (full result size when known), `offset`, and `truncated` (more items exist beyond this page or the traversal hit a cap).
2. New tool `impact_analysis`: args `symbol` (required, ID or dotted name via `SymbolResolver`, ambiguous/not-found semantics as today), `direction` = `callers` (default) or `callees`, `maxDepth` (default 3, clamp 1..10), `limit`/`offset` as above. Breadth-first over `calls` edges only. Each item: the reached symbol (NodeJson), its shortest `depth` (1 = direct), and the discovery edge (kind, confidence, span). Deterministic order: by depth, then by symbol ID. Cycle-safe. Hard cap: stop expanding after 5,000 visited nodes and report `truncated=true`.
3. New tool `get_dependencies`: same traversal shape as `impact_analysis` but over one edge kind chosen by arg `kind` (default `depends_on`; any of the schema edge kinds accepted, unknown kind = argument error text), `direction` = `outgoing` (default, follows edges from the symbol) or `incoming`. This answers "what does this file/module rely on" (imports, COPY, templateUrl) transitively.
4. New tool `list_diagnostics`: args `code` (optional exact diagnostic code filter), `limit`/`offset`. Items: `code`, `message`, `span`, `extractor`. Deterministic order: code, then span file/line, then message. Requires the server to keep the loaded `Graph` (today only `IGraphQuery` + manifest are kept).
5. New tool `diff_snapshots`: args `otherSnapshot` (required, directory path of a second snapshot on this machine), `ignoreMoves` (boolean, default false), `limit`/`offset`. Loads the other snapshot, computes `SnapshotDiff.Compare(served, other)`, and returns per-category `counts` (all nine `DiffResult` lists; moved categories excluded from counts and items when `ignoreMoves=true`) plus one paged combined `items` list in fixed category order (addedNodes, removedNodes, changedNodes, movedNodes, addedEdges, removedEdges, movedEdges, addedDiagnostics, removedDiagnostics). Unreadable other snapshot = tool error in the existing `SnapshotUnavailable` shape. The served snapshot is `before`, the other is `after`.
6. Tool descriptions and argument texts in `McpTexts.cs` for every new/changed tool. Server version bumps to `0.2.0` (MCP server version does not enter snapshot IDs; update tests that assert it).
7. No change to CLI commands, snapshot format or analyzer behavior. Existing fixture anchors unchanged.

## Exit test (observable)

1. Red first: new tests in `tests/CodeAtlas.Mcp.Tests` fail before the change (unknown tool / no pagination fields).
2. `impact_analysis` on the existing test graph (or a fixture snapshot): for a chain A->B->C->D (C calls B, B calls A... per your test graph), depth-limited and paged results match hand-derived expectations, cycles terminate, depth 1 items equal `get_callers` items.
3. `get_dependencies` on a file node with kind `depends_on` returns the transitive file dependencies; unknown `kind` returns an error payload, not a crash.
4. `list_diagnostics` returns the snapshot diagnostics filtered by `code`, ordered, paged; total matches the manifest/graph diagnostic count.
5. `diff_snapshots` between two snapshots built in the test (before/after with one added node, one removed node, one moved node): counts and items match hand-derived expectations; `ignoreMoves=true` drops moved entries from counts and items; a bad `otherSnapshot` path returns a tool error (isError=true), no exception escape.
6. Pagination: `search_symbols` with `limit=2, offset=2` returns the 3rd/4th items and `total`/`truncated` agree; `get_callers` with `offset` beyond the end returns an empty page with the correct total.
7. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green (count grows only; update the few existing asserts that pinned the 50 cap or the server version, and list them in your Output).
8. Docs impact: `knowledge/workspace.md` MCP row (orchestrator curates `decisions.md` at the end).

## Scope in

- `src/CodeAtlas.Mcp/McpQueryServer.cs`, `src/CodeAtlas.Mcp/McpTexts.cs` (a new file in that folder for traversal/paging helpers is acceptable)
- `tests/CodeAtlas.Mcp.Tests/**` (new test file plus minimal updates to asserts that pinned cap 50 or server version 0.1.0)
- `knowledge/workspace.md` (MCP row, one line)

## Scope out

- Analyzer, scanner, linker and CLI changes
- Multi-snapshot serving in one process, HTTP transport, write/scan MCP tools
- Changing `IGraphQuery` in Core (work inside the Mcp project; if a Core change looks necessary, stop and report BLOCK in your Output instead)
