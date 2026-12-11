# Report: mcp-tool-pack — done

Outcome: **done** on 2026-12-11. All five gates pass.

## What changed

- Pagination: `search_symbols`, `get_callers` and `get_callees` accept `limit` (1..200, default 50) and `offset` (0..100000, default 0). Results carry `count`, `total` (null when a probe or a cap cut the result), `offset` and `truncated`.
- `impact_analysis`: transitive breadth-first walk over `calls` edges. Args: `symbol` (required), `direction` (`callers` default / `callees`), `maxDepth` (default 3, clamp 1..10), `limit`/`offset`. Items carry symbol, shortest depth and the discovery edge. Deterministic order (depth, then ID). Hard cap: 5,000 reached nodes; at the cap `total` is null and `truncated` is true.
- `get_dependencies`: the same walk over one named edge kind (arg `kind`, default `depends_on`, validated against the schema edge kinds) in `outgoing` or `incoming` direction.
- `list_diagnostics`: snapshot diagnostics with optional exact `code` filter, deterministic order (code, span file/line/column, message), paging and `total`. The server now keeps the loaded `Graph`.
- `diff_snapshots`: compares the served snapshot (before) with a second snapshot directory (after) via `SnapshotDiff`. Returns per-category counts plus one paged combined item list in fixed category order. `ignoreMoves=true` drops moved categories from counts and items. An unreadable second snapshot returns a tool error.
- Server version `0.2.0`; tool texts in `McpTexts.cs` updated, including the stated offset bound.

Docs impact: `knowledge/workspace.md` (MCP row), `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,193).

## Evidence (orchestrator, own commands)

- Red first: 10 new ToolPack tests failed before the change (`evidence/red-w1.txt`, local).
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,193 pass, 0 fail (was 2,182; Mcp 42).
- Hand MCP calls on a web-js snapshot: `tools/list` returns 9 tools. `impact_analysis` on `Get(int)` (callees) returns `ext::int.ToString` at depth 1. `list_diagnostics` with limit 3 returns total 10, truncated true. `diff_snapshots` against the react-tsx snapshot returns per-category counts and a paged item list (190 total changes at limit 5).

## Reviews

- Spec (fresh): ship-with-notes, all 8 exit tests pass.
- Quality (fresh): ship-with-notes; Medium M1 — at the traversal cap, `total` presented the capped count (5,000) as the full size. Fixed in round 1: `total: null` when capped, a committed cap test with 6,000 direct callers, the offset bound stated in tool text, and `SnapshotDiff.Compare` moved inside the snapshot try block.
- Confirmation (fresh): PASS — cap test verified (red record shows numeric total pre-fix), uncapped hand call reports the real total, offset text and try block confirmed.

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–8; one writer slice |
| protection | pass | only `src/CodeAtlas.Mcp/**`, Mcp tests and the workspace row changed; no Core/CLI/analyzer change |
| evidence | pass | red→green, build, 2,193 tests, hand MCP calls for all four new tools |
| second-opinion | pass | spec ship-with-notes; quality ship-with-notes; M1 fixed in round 1; confirmation PASS |
| report | pass | this file; journal: decisions.md +1 section, workspace.md MCP row, adoption.md test count |

## Accepted risks (recorded, unchanged)

- `diff_snapshots` reloads and re-compares the full other snapshot on every call; cost grows with snapshot size. Acceptable for a local stdio tool, watch at larger sizes.
- Malformed numeric argument types (float, string, bool) fall back to defaults silently.
- `visited` counts reached hits excluding the start node; the 5,000 cap therefore allows 5,000 hits plus the root.
- Search `total` is known only on the last page (probe shape from before this run).
