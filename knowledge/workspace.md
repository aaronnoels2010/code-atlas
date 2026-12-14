# Workspace map

CodeAtlas: tool that maps a code base across languages into a deterministic graph, then adds applications on top (audit, dashboard, AI). Market: B2B and B2C.
State on 2026-12-09: phase 0 skeleton and phase 2 core (schema `ucg/1`, qualified IDs, snapshot diff, linker framework, HTTP route linker) exist for C#. Phase 6 first slice exists: the COBOL analyzer `cobol` with a dialect that a repo changes in `.codeatlas.json` (`cobol-dialects.md`). Plan decisions are `candidate` except ADR-001 (C# on .NET, decided by the user) and ADR-002 scope below.

## Layout

| Path | Role |
| --- | --- |
| `src/CodeAtlas.Core` | graph model, GraphBuilder, canonical snapshot (`ucg/1`; graph.jsonl + manifest.json, SHA-256 ID), IGraphQuery, IAnalyzer, WorkOrder, `SchemaValidator` (UCG001-009), `SnapshotDiff`, `ILinker`/`LinkerRunner`, `HttpPaths`, `IConfigurableAnalyzer` (analyzer settings), `GlobMatcher` (the shared glob matcher of the ignore rules and COBOL `overrides`) |
| `src/CodeAtlas.Scanner` | repo walk (extra roots, followed directory links), ignore rules, `RepoConfig` (`.codeatlas.json`: `ignore`, `languages`, `analyzers`, `roots`, `followLinks`), project parsing, project-kind detection (15 kinds), `DiskPaths`, `PreScanReport` (guide: `scan-roots-and-links.md`) |
| `src/CodeAtlas.Analyzers.CSharp` | Roslyn analyzer (calls, inheritance, interface dispatch), ASP.NET attribute routes and minimal API endpoints (`MapGet` etc. with constant paths), WebForms markup analyzer; merges universal facets `core.test` (test projects/paths) and `core.generated` (obj/.g.cs) onto nodes after emission |
| `src/CodeAtlas.Analyzers.Web` | JavaScript call-site stub (`js-http-stub`: `fetch`, `axios.<verb>`); phase 5 replaces it with a real analyzer |
| `src/CodeAtlas.Analyzers.Frontend` | `frontend-ts` analyzer for TypeScript, Vue, React (`.tsx`/`.jsx` JSX usage edges, facet `react.jsx`; React `<Route path element>` (file imports `Route` from react-router(-dom)) gives `endpoint` route nodes, `route::<path>@<file>`, facets `ui.route`/`ui.framework=react-router`, with `references` to the page component; object-literal routes (React data routers, Vue Router, Angular `Routes`: `path`/`index` plus `Component`/`component`/`element` or a redirect, in a file that imports a router package) give the same endpoint nodes (path literals in the parse phase, constant paths such as `ROUTES.X.PATH` via checker resolution; index and pathless layout routes carry facet `ui.route=""` and names `(index)`/`(layout)`); tsconfig `references` are followed one level for `baseUrl`/`paths` (root wins), so solution-style roots resolve aliases from app configs; files carry universal facets `core.test` (`__tests__`, `.test.`/`.spec.`) and `core.generated` (generated header), propagated to declarations) and Angular (`@Component` facets, `.html`/inline templates, selector/imports references, `(event)` calls edges): C# host (`FrontendAnalyzer`, `FrontendMapper`, `NodeRunner`, `ToolchainLocator`) plus `node/` (compiler API, `@vue/compiler-sfc`; `npm ci` needed there). Run BLOCKED: see `runs/20261209-frontend-analyzer/REPORT.md` |
| `src/CodeAtlas.Analyzers.Cobol` | `cobol` analyzer (`CobolAnalyzer`, `IConfigurableAnalyzer`): tolerant C# parser, dialect as data. Folders: `Dialect/` (3 profile tables, `CobolSettings`), `Source/` (read, format, preprocess incl. COPY), `Syntax/` (scan, parse, link, emit), `Support/` (budgets, sanitizer, phase runner), `Model/`. Guide: `cobol-dialects.md`. References Core only |
| `src/CodeAtlas.Analyzers.Jcl` | `jcl` analyzer (`JclAnalyzer`): tolerant fixed-format JCL reader; jobs, steps, `EXEC PGM`/`PROC` targets, `DD` dataset references, `PROC` definitions; files over 1 MiB are skipped (`jcl.file-too-large`). Fixture: `fixtures/jcl-basic` (README is the oracle) |
| `fixtures/cobol-ibm`, `fixtures/cobol-free` | read-only COBOL fixtures (IBM fixed format; free format with a repo dialect config); READMEs are the oracle; read by `cobol` (73 nodes, 86 edges, 1 diagnostic for cobol-ibm; 23 nodes, 25 edges for cobol-free); never compiled |
| `fixtures/vue-ts` | read-only fixture: Vue 3 plus TypeScript app; `README.md` is the oracle |
| `src/CodeAtlas.Linkers` | L1 linkers; `HttpRouteLinker` (`http-routes`) links JS call sites to ASP.NET endpoints; `JclLinker` (`jcl-program`) links JCL `EXEC` program/proc externals to COBOL program and JCL proc nodes by name |
| `src/CodeAtlas.Isolation` | ADR-003: JSON worker protocol (`WorkerProtocol`), `ProcessAnalyzer` (runs one analyzer in a child process with deadline, output cap, memory cap, process-tree kill), `WorkerHost` (child side), `HostWatcher` (child exits when the host dies), `IsolationTexts`. Test worker: `tests/CodeAtlas.Isolation.TestWorker` |
| `src/CodeAtlas.Mcp` | `codeatlas-query` MCP server on stdio (hand-rolled JSON-RPC), SymbolResolver; tools: list/search/get_symbol/callers/callees, impact_analysis, get_dependencies, list_diagnostics, diff_snapshots, list_entry_points, trace_flow, find_path (offset paging, limit 1..200) |
| `src/CodeAtlas.Dashboard` | one self-contained HTML page per snapshot (`DashboardHtml.Render`): Flow view (entry points, BFS trace, drill-in with a back stack) is the default, Explorer (kind filters, search, details) is one click away; zoom/pan in both; the template is the embedded `dashboard.html` |
| `src/CodeAtlas.Cli` | `graph <snapshot> --out <file.html>` writes that page; `scan [--in-process] [--deadline <s>]` (6 default analyzers: `csharp-roslyn`, `webforms-markup`, `js-http-stub`, `frontend-ts`, `cobol`, `jcl`, each in a child process by default; linkers, validate, write; hidden `__worker <analyzerId>`), `search`, `callers`, `callees`, `diff <a> <b> [--ignore-moves]`, `mcp` |
| `fixtures/web-js` | read-only fixture: ASP.NET controllers (stub attributes) plus `web/app.js` call sites; `README.md` lists the expected linker result |
| `fixtures/csharp-mixed` | read-only fixture repo: class library, console, ASP.NET Core, legacy WebForms, WinForms, WPF, Functions, tests |
| `runs/` | factory run records (not committed). Design: `runs/20261207-architecture-plan/ARCHITECTURE-PLAN.md`. Contracts: `runs/20261207-phase0-csharp-skeleton/CONTRACT.md`, extended by `runs/20261208-phase2-ucg-core/CONTRACT.md` |

## Commands

- Verify: `dotnet test CodeAtlas.slnx`
- Scan: `dotnet run --project src/CodeAtlas.Cli -- scan <repo> --out <dir>` (prints the snapshot ID alone on stdout)
- Frontend toolchain: `npm ci --prefix src/CodeAtlas.Analyzers.Frontend/node`; tests `npm test --prefix src/CodeAtlas.Analyzers.Frontend/node`
- COBOL dialect: add `analyzers.cobol` to the repo's `.codeatlas.json` (see `cobol-dialects.md`); scan `fixtures/cobol-free` to see a config at work.
- Query: `... -- callers Lib.Calculator.Add --snapshot <dir>`; MCP: `... -- mcp --snapshot <dir>` (or env `CODEATLAS_SNAPSHOT`)
- Dashboard: `dotnet run --project src/CodeAtlas.Cli -- graph <snapshot> --out <file.html>`, then open the file. `?view=explorer` opens the Explorer first.

## Invariants

- Analyzer settings: `.codeatlas.json` may hold `analyzers.<id>` (CFG007 shape, CFG008 rejected by the analyzer); an analyzer implementing `IConfigurableAnalyzer` receives only its own canonical settings in `WorkOrder.Settings`; no section keeps snapshot IDs unchanged.

- COBOL analyzer: source text never makes it throw (each phase has its own try/catch; a failure is `cobol.phase-failed`). A resource limit gives a partial answer plus one diagnostic for that budget, never an exception. One sanitizer is the only way source text reaches an id, name, facet or message. Limits and codes: `cobol-dialects.md`.

- Frontend analyzer: the Node toolchain never comes from the scanned repo; a missing toolchain gives `frontend.toolchain-missing` with an `npm ci` hint and the scan goes on. Known open defects: heap exhaustion in the check phase can lose all frontend facts (see `runs/20261209-frontend-analyzer-fix/REPORT.md`).

- L0 facts and L1 derived data are deterministic; no model output in them. Same repo, same analyzer versions, same options give the same snapshot ID (also from a copy in another path).
- Graph paths are repo-relative, '/'-separated, NFC. On-disk names go through `WorkOrder.ResolvePath`.
- Scanner never reads non-regular files and never follows a symlink unless `.codeatlas.json` `followLinks` lists that directory link (loops end with SCAN012; ignored links are reported). Extra scan roots (`--root`, `roots`) are read in place under `<name>/` paths. XML is loaded with DTD prohibited. Guide: `scan-roots-and-links.md`.
- The C# analyzer version string includes the runtime (`0.2.0+rt<version>`), so the snapshot ID changes with the .NET runtime.
- Schema `ucg/1`: facet keys are `<namespace>.<name>`; parameter types in callable IDs are fully qualified (C# keywords for special types); `scan` validates the merged graph and writes nothing on an issue. `ucg/0` snapshots are rejected.
- Repo config: an optional `.codeatlas.json` in the repo root (`ignore`: .gitignore-basics rules; `languages`: new extension to language name, never a built-in extension or name; `analyzers`: per-analyzer settings; `roots`: extra scan roots, CFG009; `followLinks`: directory links to scan, CFG010). Strict: bad file means exit 2 with CFG001 to CFG010 and no snapshot. An empty config equals no file. Only the canonical form (sorted, deduplicated) enters the config hash, so formatting does not change the snapshot ID.
- Node Id conflicts (analyzer vs analyzer, analyzer vs linker, linker vs linker) never abort a scan: the first producer wins and `scan.node-conflict` is reported once per Id.
- Isolation: `scan` runs each default analyzer in its own child process (`--in-process` is the debug and test seam). A hang, crash, garbage answer or memory over cap loses only that analyzer's output for this scan and gives `isolation.worker-timeout | worker-crashed | worker-protocol | worker-memory`; the scan still exits 0. `--deadline` (1..86400 s, default 300) applies to each worker run. Isolated and in-process snapshots have the same ID. Verified on macOS only.
- Diff reports span-only changes as `moved`, apart from real changes; `--ignore-moves` hides them.

- Dashboard: the page is one self-contained HTML file. The payload is JSON inside a `script type="application/json"` element and uses the default JSON encoder, so repo text cannot close the element. Entry points come from `FlowQueries.EntryPoints` in C# and are embedded; JavaScript does not re-implement the rule. The graph is read-only and no model output is in it.
