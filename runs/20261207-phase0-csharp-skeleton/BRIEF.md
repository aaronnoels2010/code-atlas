# Brief: phase0-csharp-skeleton

Goal:        A CodeAtlas developer scans a C# repository and asks "who calls X?" through a CLI and through MCP, and two scans give the same snapshot ID.
Type:        feature
Deliverable: repo change: .NET 10 solution `CodeAtlas.slnx` (Core, Scanner, C# analyzer, CLI, MCP) with tests and the fixture `fixtures/csharp-mixed`
Exit test:   1) `dotnet test CodeAtlas.slnx` is green. 2) `dotnet run --project src/CodeAtlas.Cli -- scan fixtures/csharp-mixed --out <dir>` run twice, and once from a copy of the fixture in another path, prints the same snapshot ID. 3) `dotnet run --project src/CodeAtlas.Cli -- callers Lib.Calculator.Add --snapshot <dir>` lists the ConsoleApp top-level program, `CoreWeb.Controllers.CalcController.Add` (Heuristic edge, via the interface), `WebFormsApp._Default.SubmitButton_Click` and `Lib.Calculator.Twice`, and nothing else. 4) An MCP client call to `search_symbols` and `get_callers` on stdio returns the same answer as the CLI.
Level:       L1
Delegation:  readers+writers
Constraints: No push. No network calls at run time. .NET SDK 10.0.300 (global.json). One writer per path. Core language is C# on .NET (ADR-001, decided by the user 2026-12-07). Follow ARCHITECTURE-PLAN.md from run 20261207-architecture-plan: layers L0/L1, determinism, `candidate` decisions stay candidate.

## Scope

In:
- Scanner: walk, ignore rules (bin, obj, node_modules, .git, `.gitignore` basics), language detection, content hash, project-kind detection for ALL C# application kinds listed below.
- Project kinds detected (a `ProjectKind` facet on the Project node): ClassLibrary, Console, AspNetCore (Sdk.Web, Controllers, Minimal API), AspNetWebForms (legacy csproj with ProjectTypeGuids, `.aspx/.ascx/.master/.asax`, `System.Web`), AspNetMvcLegacy, Blazor (`.razor`), WinForms (`UseWindowsForms`, `*.Designer.cs`), Wpf (`UseWPF`, `.xaml`), MauiOrXamarin, AzureFunctions (`host.json`, Functions packages), WorkerService, WcfService (`.svc`), Unity (`Assets/` plus `ProjectSettings/`), Test (xunit, nunit, mstest), Unknown. Legacy `.NET Framework` csproj (ToolsVersion, packages.config) is flagged `Legacy=true`.
- C# analyzer (Roslyn, in-process): namespaces, types, methods, properties, fields, inheritance and interface edges, CALLS edges resolved inside the compilation, `unresolved` edges for calls it cannot resolve, diagnostics list.
- WebForms facet (the one deep per-kind analysis in phase 0): `.aspx/.ascx/.master` directive `Inherits` and `CodeBehind` link a markup File to its code-behind Type; `OnClick`-style event attributes on `runat="server"` controls link to handler methods; a missing code-behind file gives a diagnostic, not a crash.
- Snapshot: canonical, deterministic, hash ID; in-memory query behind an interface; CLI `scan`, `search`, `callers`, `callees`; MCP server `codeatlas-query` on stdio with `list_snapshots`, `search_symbols`, `get_symbol`, `get_callers`, `get_callees`.

Out (stay in later phases, recorded so no scope growth occurs mid-run):
- Deep per-kind facets for AspNetCore routes, Blazor, WinForms event wiring in Designer, WPF XAML bindings, MAUI, Functions triggers, WCF contracts. These are phase 3 (.NET analyzer). Phase 0 detects the kind and analyzes the `.cs` code only.
- MSBuild workspace loading, NuGet reference resolution, VB.NET, F#, Razor deep parsing.
- SQLite or any storage index (ADR-004), out-of-process analyzer protocol (ADR-003), HTTP transport and auth for MCP (ADR-007), dashboard, rules, AI.

## Source

- runs/20261207-architecture-plan/ARCHITECTURE-PLAN.md (candidate plan; sections 1 to 5, 7, phase 0 row)
- User message 2026-12-07: "start with c#, include .net, webforms and all the other kinds that could be written in c#"
- Assumption: "all kinds" means detection of every kind above in phase 0, deep analysis later. Recorded in RUN.md.
