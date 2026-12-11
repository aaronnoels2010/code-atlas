# Run 20261211-frontend-entrypoints

Phase:   done
Started: 2026-12-11
Level:   L1

## Slices

| # | Group | Role | Slice | Files | Check | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | G1 | writer | root-component entry points in Core | src/CodeAtlas.Core/FlowQueries.cs, src/CodeAtlas.Mcp/McpTexts.cs, tests/CodeAtlas.Core.Tests/FlowQueriesTests.cs | dotnet test CodeAtlas.slnx | done | red first; real scans: react-tsx gives App, angular-ts gives AppComponent as sole frontend roots |
| 2 | G2 | writer | React Route endpoint nodes in the frontend analyzer | src/CodeAtlas.Analyzers.Frontend/node/lib/walk.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/analysis.mjs, src/CodeAtlas.Analyzers.Frontend/FrontendMapper.cs, src/CodeAtlas.Analyzers.Frontend/node/test/react-angular.test.mjs, tests/CodeAtlas.Analyzers.Frontend.Tests/ReactAngularE2ETests.cs, tests/CodeAtlas.Analyzers.Frontend.Tests/MapperTests.cs, fixtures/react-router/** | dotnet test CodeAtlas.slnx; npm test --prefix src/CodeAtlas.Analyzers.Frontend/node | done | node 169 pass; dotnet 2281 pass; fixture anchor 9d24e12c; MCP entry points = 2 routes + App |
| 3 | G2 | reader | second opinion: spec and quality review of the full diff | src/**, tests/**, fixtures/react-router/** (read) | verdict with evidence | done | fresh subagent ses_d9aedb10effeXWaAGJnLU6p4BM: ship with notes (2 medium), fix round, confirmation pass |

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests per slice; groups G1 then G2 in order |
| protection | pass | one writer per group in order; no HTTP linker or schema change; existing anchors must stay |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2281 pass; node tests 169 pass; anchors reproduced; trace/run.jsonl seq 5-6 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9aedb10effeXWaAGJnLU6p4BM, verdict: ship with notes; confirmation pass after fix round |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md, adoption.md count; trace/run.jsonl seq 8 |

## Decisions and assumptions

- A1: Angular and Vue Router object-literal routes are a follow-up run. This run covers React `<Route>` only, because the JSX walk already resolves components with the checker.
- A2: Root rule needs an outgoing flow edge. A frontend node with no incoming calls/references and no outgoing flow edge is a leaf or dead code, not a root.
- A3: Route node id is `route::<path>@<file>`. The same path in two files gives two nodes. The same path twice in one file keeps the first (graph first-wins rule).

## Retries

- none

## Cost

- agents started: 1 (fresh reviewer, session ses_d9aedb10effeXWaAGJnLU6p4BM; two rounds: review plus confirmation)

## Evidence (orchestrator, own commands, 2026-12-11)

- Pre-check on real snapshots: `list_entry_points` returns 0 on fixtures/react-tsx and fixtures/angular-ts. Incoming edges: App and AppComponent have only `declares` incoming; children have `calls`/`references` incoming. The G1 rule separates roots from children on both fixtures.
- This run: `dotnet test CodeAtlas.slnx` -> exit 0, 2,281 passed. Node tests 169 pass. Anchors reproduced plus new react-router anchor `9d24e12c...`.
- Hand MCP calls on react-router snapshot: entry points = 2 route endpoints + `App`; trace from `route::/` reaches `Home` at depth 1.
- Review: ship with notes, 2 medium findings; fix round (+2 node tests, +2 Core tests); confirmation pass.
