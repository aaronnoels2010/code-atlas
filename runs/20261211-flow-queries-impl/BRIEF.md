# Brief: flow queries (run 1 of the general-questions plan)

Goal:        A developer can list entry points, trace a flow from a seed node, and find a shortest path between two nodes in a snapshot. These three operations answer general questions such as how a flow works.
Type:        feature
Deliverable: src/CodeAtlas.Core/FlowQueries.cs, src/CodeAtlas.Mcp/McpQueryServer.cs, src/CodeAtlas.Mcp/McpTexts.cs, tests/CodeAtlas.Core.Tests/FlowQueriesTests.cs, tests/CodeAtlas.Mcp.Tests/ToolPackTests.cs, knowledge/workspace.md, knowledge/decisions.md, runs/20261211-flow-queries-impl/BRIEF.md, runs/20261211-flow-queries-impl/RUN.md, runs/20261211-flow-queries-impl/REPORT.md, runs/20261211-flow-queries-impl/trace/run.jsonl
Exit test:   dotnet test CodeAtlas.slnx
Level:       L1
Delegation:  readers+writers
Tier:        T2 standard
Budget:      1 writer slice, 2 retries per gate, block on the third failure
Constraints: No analyzer change, no schema change, no analyzer version bump. Fixture anchors stay unchanged. Local commit only, never push. The factory runner blocked four attempts (runs 20261211-build-flow-queries-run-1, 20261211-flow-queries, 20261211-flow-queries2, 20261211-flow-queries3); this run completes the same brief manually and salvages no runner code, because the runner draft had different semantics.

## Scope

1. Entry-point rule from existing kinds and facets only: kind `endpoint`; callable with facet `jcl.kind=job`; callable with facet `cobol.kind=program`.
2. `FlowQueries.EntryPoints(query)`: all entry-point nodes, deterministic order by node id.
3. `FlowQueries.TraceFlow(query, seedId, maxDepth, maxSteps)`: step 0 is the seed. From an endpoint, incoming `exposes` edges come first. Then outgoing `contains`, `calls`, `references`, `depends_on`, `consumes` edges from every visited node. Deterministic BFS order. The result lists steps, unresolved edges as gaps, external leaf node ids as gaps, and both truncation flags.
4. `FlowQueries.FindPath(query, fromId, toId, maxDepth)`: shortest directed path over the same edges, with the exposes step in reverse at an endpoint. Empty result means no path in the graph.
5. MCP tools `list_entry_points`, `trace_flow`, `find_path` with the paging conventions of the tool pack.
6. Knowledge: `knowledge/workspace.md` MCP row, one section in `knowledge/decisions.md`.

## Exit tests in the new tests

- Entry points of a graph with one endpoint, one JCL job, one COBOL program, and one plain callable: exactly three nodes.
- Trace from the endpoint reaches the handler through `exposes`, then a callee through `calls`.
- Trace from the JCL job reaches the external program through `contains` and `calls`.
- `maxSteps` truncation sets the flag and returns a partial step list.
- An unresolved edge appears in the gaps list.
- Path from a call site to its endpoint is the direct `consumes` edge.
- Path with no route returns not found.
- MCP: tools/list has 12 tools; `list_entry_points` pages; `trace_flow` returns steps and gaps; `find_path` returns the path.
- Full suite passes. Fixture anchors unchanged (scan `fixtures/web-js` and `fixtures/jcl-basic` after the change).
