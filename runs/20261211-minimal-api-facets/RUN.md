# Run 20261211-minimal-api-facets

Phase:   done
Started: 20261211
Level:   L1

## Slices

| # | Group | Role | Slice | Files | Check | Status | Evidence |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | G1 | writer | universal core.test/core.generated facets and frontend root tightening | src/CodeAtlas.Core/Model.cs, src/CodeAtlas.Core/FlowQueries.cs, src/CodeAtlas.Analyzers.CSharp/CSharpAnalyzer.cs, src/CodeAtlas.Analyzers.Frontend/node/lib/symbols.mjs, src/CodeAtlas.Analyzers.Frontend/node/lib/analysis.mjs, tests/CodeAtlas.Core.Tests/FlowQueriesTests.cs, src/CodeAtlas.Analyzers.Frontend/node/test/react-angular.test.mjs, src/CodeAtlas.Analyzers.Frontend/node/test/facts.test.mjs, tests/CodeAtlas.Analyzers.CSharp.Tests/FixtureAnalysisTests.cs, tests/CodeAtlas.Analyzers.CSharp.Tests/TempRepo.cs, tests/CodeAtlas.Cli.Tests/E2EFixtureTests.cs, tests/CodeAtlas.Cli.Tests/IsolationCliTests.cs | dotnet test CodeAtlas.slnx; npm test --prefix src/CodeAtlas.Analyzers.Frontend/node | done | red first; portal entry points 81 -> 30; csharp-mixed anchor 42b851b7 (recorded) |
| 2 | G2 | writer | minimal API endpoint extraction in the C# analyzer | src/CodeAtlas.Analyzers.CSharp/CSharpAnalyzer.cs, src/CodeAtlas.Analyzers.CSharp/Resources.cs, src/CodeAtlas.Analyzers.CSharp/EndpointRoutes.cs, tests/CodeAtlas.Analyzers.CSharp.Tests/EndpointTests.cs | dotnet test CodeAtlas.slnx | done | 6 MinimalApi tests pass; cart-coll-api lists exactly 42 endpoints |
| 3 | G2 | reader | second opinion: spec and quality review of the full diff | src/**, tests/** (read) | verdict with evidence | done | fresh subagent ses_d9abf4c48ffekpz5bEGjXTqP0N: ship with notes (4 medium), two fix rounds, confirmation pass |

## Gates

| Gate | Result | Evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests per slice; G1 then G2 in order |
| protection | pass | facets and one analyzer feature; one anchor change accepted and recorded in the brief |
| evidence | pass | dotnet test CodeAtlas.slnx -> exit:0, 2291 pass; node tests 181 pass; cart-coll-api 42 endpoints; portal 81 -> 30; trace/run.jsonl seq 5-6 |
| second-opinion | pass | author: orchestrator, reviewer: general subagent ses_d9abf4c48ffekpz5bEGjXTqP0N, verdict: ship with notes; confirmation pass after two fix rounds |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md, adoption.md counts; trace/run.jsonl seq 8 |

## Decisions and assumptions

- A1: Facet names are universal core facets (`core.test`, `core.generated` in Core). Each analyzer owns its detection patterns. Core reads facets only.
- A2: The facet exclusion in EntryPoints applies to every candidate kind, endpoints included.
- A3: Minimal API detection is name-based (house style for attribute routing). Cross-file MapGroup variables do not resolve in this slice.
- A4: No analyzer version bump. The csharp-mixed anchor changes once, by the recorded reason (core.test facets on Tests project nodes).

## Retries

- none

## Cost

- agents started: 1 (fresh reviewer, session ses_d9abf4c48ffekpz5bEGjXTqP0N; three rounds: review, confirmation block, re-confirmation pass)

## Evidence (orchestrator, own commands, 2026-12-11)

- Baseline on /Users/aaron.noels/DEV/cart-coll-api: 616 files, 26 projects, 4,567 nodes; `list_entry_points` = 0; 42 Map* registrations in API/Endpoints (grep count); 6 *.Tests projects.
- This run: `dotnet test CodeAtlas.slnx` -> exit 0, 2,291 passed. Node tests 181 pass. New anchor csharp-mixed `42b851b7...` (recorded). cart-coll-api lists exactly 42 endpoints. Portal entry points 81 -> 30.
- Review: ship with notes, 4 medium findings; fix round 1; confirmation block on Vue blanked text; fix round 2; re-confirmation pass.
