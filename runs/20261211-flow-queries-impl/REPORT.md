# Report: flow queries (run 1 of the general-questions plan) — done

Outcome: **done** on 2026-12-11. All five gates pass.
Slices: 2/2 -> done

## What changed

- Core `FlowQueries` (`src/CodeAtlas.Core/FlowQueries.cs`):
  - `EntryPoints`: kind `endpoint`, facet `jcl.kind=job`, facet `cobol.kind=program`; deterministic id order.
  - `TraceFlow`: BFS from a seed. Incoming `exposes` edges come first in a layer at an endpoint (the handler). Then outgoing `contains`, `calls`, `references`, `depends_on`, `consumes`. Caps are reported separately: `TruncatedBySteps` (maxSteps), `TruncatedByVisitedCap` (5,000 visited), `ReachedDepthLimit` (also at maxDepth 0). Gaps: every unresolved flow edge from a visited node (discovery, parallel, frontier edges) in `UnresolvedEdges`; visited external nodes with no outgoing flow edges in `ExternalLeaves`. `SeedFound` is false for a missing seed.
  - `FindPath`: shortest directed path over the same edges; the exposes step at an endpoint runs in reverse. `ReachedDepthLimit` separates a path beyond maxDepth from proven absence (`Found` false, empty steps).
  - `IGraphQuery` gains `AllNodes()` (one implementation exists, `InMemoryGraphQuery`). The MCP traversal cap now references `FlowQueries.MaxVisited`, so the caps cannot drift.
- MCP tools (12 total, server version stays `0.2.0`): `list_entry_points` (paged), `trace_flow` (paged steps plus `seedFound`, `truncatedBySteps`, `truncatedByVisitedCap`, `reachedDepthLimit`, `unresolvedEdges`, `externalLeaves`; `maxSteps` 1..1000 default 200; total is null when the result is partial), `find_path` (`found`, `truncatedByCap`, `reachedDepthLimit`, steps with `reversed`).
- Tests: 12 Core flow tests, 1 MCP flow test, tool-list expectations updated to 12 tools in two test files.
- Docs impact: `knowledge/workspace.md` MCP row; `knowledge/decisions.md` new section; `knowledge/adoption.md` test count (the same edit also carries the pre-existing runner/checker adoption lines).

## Manual completion after four blocked runner attempts

The factory runner blocked run ids `20261211-build-flow-queries-run-1`, `20261211-flow-queries`, `20261211-flow-queries2`, and `20261211-flow-queries3`:

1. Protection gate: the triage deliverable had no paths, then semicolon-separated paths. The runner splits the deliverable by comma only (`~/.factory/scripts/factory.mjs:411`).
2. Verify gate: the runner runs the exit-test text as shell commands. Prose fragments failed.
3. Timeout: attempt 1 passed verify (`dotnet test` exit 0 in `runs/20261211-flow-queries3/evidence/`), then the reviewer blocked from a `git diff HEAD` that excludes untracked new files, and attempt 2 produced no output until the 30-minute timeout.

The runner draft (backward roots plus a node-to-node trace) had different semantics than this brief and was discarded. Its worktree and branch were removed. This run implements the brief directly.

Deviation from the runner briefs: `contains` is a traversal kind. The briefs lacked it. A JCL job reaches its steps only through `contains`.

## Evidence (orchestrator, own commands, 2026-12-11)

- Red first, per cycle: compile error for `FlowQueries`, then missing `TraceFlow`, then missing `FindPath`, then red MCP flow test.
- `dotnet test CodeAtlas.slnx` -> exit 0: 2,276 passed, 0 failed (Core 222, Mcp 43, Cobol 704, Jcl 34, Linkers 35, Web 185, Frontend 169, Isolation 55, Scanner 331, CSharp 287, Cli 211).
- `dotnet build CodeAtlas.slnx` -> 0 warnings, 0 errors.
- Anchors: `fixtures/web-js` -> `38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198`; `fixtures/jcl-basic` -> `c6af26b0f895f41b4d101a2f36b4e88e3eb535e29cd0baa01488514a4910ce88`. Unchanged.
- Hand MCP calls on a fresh `web-js` snapshot: `list_entry_points` returns 6 endpoints. `trace_flow` on `endpoint::POST /api/orders` reaches `cs:Api:Api/Controllers/OrdersController/Create(string)` at depth 1 through an Exact `exposes` edge.

## Reviews

- Fresh reviewer (session `ses_d9af7fdd7ffeSNfbaq0p51dqhj`, never the author): ship with notes. Five medium findings: exposes order not enforced, `ReachedDepthLimit` suppressed under truncation and at depth 0, MCP presents a partial count as total, two caps share one flag, gaps hold discovery edges only.
- Fix round: exposes-first layer order; separate `TruncatedByVisitedCap`; independent `ReachedDepthLimit`; MCP total null and truncation forced for any partial result; gaps collect all unresolved flow edges from visited nodes; external leaves require no outgoing flow edges; `ReachedDepthLimit` on paths; sort ties extended to extractor, confidence, and span end. Five tests added (priority competition, cycle with parallel unresolved edge, missing seed, depth flags).
- Confirmation (same session): pass. All five medium findings fixed, with file and line evidence.

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests; one writer slice |
| protection | pass | query code and MCP tools only; no analyzer, schema, or version change; anchors unchanged |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2276 pass 0 fail; build 0 warnings; anchors 38eb9a9e and c6af26b0 reproduced; trace/run.jsonl seq 5 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9af7fdd7ffeSNfbaq0p51dqhj, verdict: ship with notes; confirmation pass after fix round |
| report | pass | this file; journal: decisions.md +1 section (flow queries), workspace.md MCP row, adoption.md test count; trace/run.jsonl seq 8 |

## Accepted risks and open items

- Gap lists in `trace_flow` are not paged. `maxSteps` bounds them (default 200, max 1,000).
- `FindPath` returns no path steps when the visited cap hits, to avoid a false shortest-path claim.
- Next runs of the plan: facet search and `index_coverage`, auth facets, upload/file facets, flow-scope semantic items, SQL linker with `reads`/`writes`.
- Pre-existing uncommitted items outside this run: `scripts/check-run.mjs` and `scripts/job-types.json` stay untracked. Commit them with a separate adopting-repos step or fold them into the next run.
