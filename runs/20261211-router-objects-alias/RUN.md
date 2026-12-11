# Run 20261211-router-objects-alias

Phase:   done
Started: 2026-12-11
Level:   L1

## Slices

| # | Group | Role | Slice | Files | Check | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | G1 | writer | tsconfig references for path aliases | src/CodeAtlas.Analyzers.Frontend/node/lib/tsconfig.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/compiler-host.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/edges.test.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/hermetic.test.mjs | npm test --prefix src/CodeAtlas.Analyzers.Frontend/node | done | red first; portal unresolved imports 199 -> 7 |
| 2 | G2 | writer | object-literal routes (React data router, Vue, Angular shapes) | src/CodeAtlas.Analyzers.Frontend/node/lib/walk.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/analysis.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/react-angular.test.mjs, tests/CodeAtlas.Analyzers.Frontend.Tests/ReactAngularE2ETests.cs, fixtures/router-objects/** | dotnet test CodeAtlas.slnx; npm test --prefix src/CodeAtlas.Analyzers.Frontend/node | done | node 180 pass; dotnet 2282 pass; fixture anchor 30bb0dd3; portal route endpoints 0 -> 19 |
| 3 | G2 | reader | second opinion: spec and quality review of the full diff | src/**, tests/** (read) | verdict with evidence | done | fresh subagent ses_d9ae0e50effektTPWwyP4MFbal: ship with notes (3 medium), two fix rounds, confirmation pass |

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests per slice; G1 then G2 in order |
| protection | pass | node analyzer and tests plus one new fixture; host stays hermetic; old anchors must stay |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2282 pass; node tests 180 pass; portal rescan: unresolved 199->7, routes 0->19; trace/run.jsonl seq 5-6 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9ae0e50effektTPWwyP4MFbal, verdict: ship with notes; confirmation pass after two fix rounds |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md, adoption.md counts; trace/run.jsonl seq 8 |

## Decisions and assumptions

- A1: One reference level only. A referenced config's own `references` are ignored. Path cycles cannot form.
- A2: Literal-path routes emit in the parse phase. Constant-path routes emit in the checker phase after resolution, because the path value needs the checker.
- A3: An index route (`index: true`, no path) emits with facet `ui.route=""`. Its component may also qualify as a root candidate; both facts can coexist until a route edge exists.

## Retries

- none

## Cost

- agents started: 1 (fresh reviewer, session ses_d9ae0e50effektTPWwyP4MFbal; three rounds: review, confirmation block, re-confirmation pass)

## Evidence (orchestrator, own commands, 2026-12-11)

- Baseline on /Users/aaron.noels/DEV/cart-coll-portal: scan 439 files, 1,987 nodes, 205 diagnostics (199 `frontend.unresolved-import`); `list_entry_points` = 87 items, 0 endpoint-kind nodes, 47 generated API hooks.
- This run: `dotnet test CodeAtlas.slnx` -> exit 0, 2,282 passed. Node tests 180 pass. Anchors reproduced plus new router-objects anchor `30bb0dd3...`.
- Portal rescan after fix round 2: 1,891 nodes, 11 diagnostics (7 unresolved imports), 19 route endpoints, snapshot `409b9947...` (changed only by the route and alias facts).
- Review: ship with notes (3 medium, 4 low); fix round 1; confirmation block on the subfolder-base residual; fix round 2; re-confirmation pass.
