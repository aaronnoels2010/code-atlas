# Map

What this repo is: CodeAtlas, a .NET 10 tool that maps a code base across languages into a deterministic graph (`ucg/1` snapshot) and answers call queries over CLI and MCP. Generated facet pages are in `.repo-map/`; layout, commands and invariants are in `workspace.md`.

| Module | Owns | Entry point | Page |
| --- | --- | --- | --- |
| CodeAtlas.Core | graph model, snapshot, validation | `src/CodeAtlas.Core/Analysis.cs:28` | `workspace.md` |
| CodeAtlas.Dashboard | self-contained snapshot dashboard page | `src/CodeAtlas.Dashboard/DashboardHtml.cs:14` | `workspace.md` |
| CodeAtlas.Scanner | repo walk, `.codeatlas.json` | `src/CodeAtlas.Scanner/RepositoryScanner.cs:24` | `workspace.md` |
| CodeAtlas.Analyzers.CSharp | Roslyn and WebForms analysis | `src/CodeAtlas.Analyzers.CSharp/CSharpAnalyzer.cs:18` | `workspace.md` |
| CodeAtlas.Analyzers.Web | JavaScript HTTP call-site stub | `src/CodeAtlas.Analyzers.Web/JsHttpAnalyzer.cs:9` | `workspace.md` |
| CodeAtlas.Analyzers.Frontend | TypeScript and Vue analysis | `src/CodeAtlas.Analyzers.Frontend/FrontendAnalyzer.cs:11` | `workspace.md` |
| CodeAtlas.Analyzers.Cobol | COBOL analysis, repo-changeable dialect | `src/CodeAtlas.Analyzers.Cobol/CobolAnalyzer.cs:27` | `workspace.md` |
| CodeAtlas.Linkers | cross-analyzer L1 edges | `src/CodeAtlas.Linkers/HttpRouteLinker.cs:6` | `workspace.md` |
| CodeAtlas.Isolation | analyzer child processes | `src/CodeAtlas.Isolation/ProcessAnalyzer.cs:9` | `workspace.md` |
| CodeAtlas.Mcp | MCP query server | `src/CodeAtlas.Mcp/McpQueryServer.cs:10` | `workspace.md` |
| CodeAtlas.Cli | commands, scan pipeline | `src/CodeAtlas.Cli/CliApp.cs:43` | `workspace.md` |

## Flows

| Behavior | Entry | Page |
| --- | --- | --- |
| scan a repo into a snapshot | `src/CodeAtlas.Cli/CliApp.cs:229` | `flows/scan.md` |

## Decisions

| Id | Decision | Status |
| --- | --- | --- |
| ADR-001 | Core is C# on .NET | accepted |
| ADR-002 | Fully qualified types in IDs (C#) | accepted |
| ADR-003 | Analyzers run in child processes the host can kill | accepted |
| ADR-004 | Storage engine behind `IGraphQuery` | open |
| ADR-007 | Hand-rolled MCP server or the official C# SDK | open |

Details and open questions: `decisions.md`.

## Guides

| Guide | Topic |
| --- | --- |
| `cobol-dialects.md` | COBOL dialect settings in `.codeatlas.json` |
| `ai-harness-install.md` | install the MCP server in an AI harness |
| `adding-languages.md` | add a language analyzer or change one language |
| `scan-roots-and-links.md` | extra scan roots, directory links, UNC, `--prescan` report |

## Not here

- No SCIP import and no incremental scan yet (deferred in phase 2).
- COBOL exists (`CobolAnalyzer`, dialect guide `cobol-dialects.md`); JCL and PL/I do not.
- No module pages yet: module facts are rows in `workspace.md`.
- Run records are in `runs/` (not committed). Fixtures under `fixtures/` are read-only oracles.
