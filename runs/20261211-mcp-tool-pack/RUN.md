# Run: mcp-tool-pack

Phase:   done (report written; commit follows)
Level:   L1 (local commit at end; never push)
Started: 2026-12-11
Basis:   chat resolution order 2026-12-11 ("ok start now" = first item: MCP tool pack)

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | Pagination (limit 1..200 + offset + total) on search/callers/callees; impact_analysis BFS over calls; get_dependencies BFS over one edge kind; list_diagnostics from the kept Graph; diff_snapshots via SnapshotDiff against a second snapshot dir; McpTexts + version 0.2.0; tests | src/CodeAtlas.Mcp/**, tests/CodeAtlas.Mcp.Tests/**, knowledge/workspace.md | done | Writer: red 10 new tests fail (unknown tools), green Mcp 41 / Cli 211 / build 0 warnings. Existing asserts changed: tool list 5->9 names, search cap 50->200 (graph 60->250 nodes). Deviations: get_dependencies carries the edge `kind` in the result; ambiguous-symbol candidates cap 50->200 (same Page cap). Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1-8; one writer slice |
| protection | pass | no analyzer/scanner/CLI change; no snapshot format change; no IGraphQuery change |
| evidence | pass | see Evidence: red then green, build 0 warnings, suite 2,192, hand MCP calls for all 4 new tools |
| second-opinion | pass | spec ship-with-notes (8/8 exit tests); quality ship-with-notes (M1 cap total) fixed in round 1 with committed cap test; fresh confirmation PASS |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md MCP row, adoption.md test count 2,193 |

## Assumptions
- A1: no `scripts/` in the repo; trace tool external (`/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`, verified ok on prior runs). No `check-run.mjs`; gates by hand.
- A2: `diff_snapshots` reads a second snapshot path from the local MCP client. The server is a local stdio tool for the operator's own machine (same trust as the CLI `diff` command). No sandboxing in this run.
- A3: traversal caps: maxDepth clamp 1..10 (default 3), visited hard cap 5,000, page limit clamp 1..200 (default 50), offset clamp 0..100,000.

## Evidence
- Baseline: HEAD `5c40ea4` (React/Angular commit), tree clean at run start (orchestrator `git status` empty apart from this run folder, which is excluded via `.git/info/exclude`).
- Orchestrator (2026-12-11, own commands): `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx --no-build` 2,192 pass, 0 fail (was 2,182; +10 Mcp tests).
- Hand MCP calls (own run on the writer's web-js snapshot in `evidence/`): `tools/list` returns 9 tools. `impact_analysis` `Get(int)` callees depth<=3 returns `ext::int.ToString` at depth 1 with span. `list_diagnostics` limit=3 returns total 10, truncated true. `diff_snapshots` against the react-tsx snapshot (temp) returns counts plus paged items (total 190 changes, first page addedNodes).
