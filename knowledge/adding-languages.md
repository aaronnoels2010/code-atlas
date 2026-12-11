# Add a language, or change one

This guide follows the architecture. Read `knowledge/workspace.md` and `knowledge/MAP.md` first.

## The pipeline in one view

```text
repo files
  -> Scanner        extension to language, ignore rules, .codeatlas.json
  -> Analyzer       one child process per analyzer, one fragment each
  -> Core           graph model ucg/1, merge, linkers, validate, snapshot
  -> MCP / CLI      queries over the snapshot
```

Rules that shape every change:

- An analyzer references Core only. `CodeAtlas.Analyzers.Cobol` is the model: it does not reference the Scanner.
- L0 facts and L1 derived data are deterministic. No model output goes in them.
- Analyzer IDs and spans use repo-relative, `/`-separated paths.
- One bad file never aborts a scan. Use per-phase try/catch, budgets and one diagnostic per limit.
- A snapshot ID is a hash of the graph and the inputs. Any real change gives a new ID.

## Level 1: label a new extension (no code)

Use this when a file type must be known, but no analyzer reads it yet.

`.codeatlas.json` in the repo root:

```json
{ "languages": { ".svelte": "svelte" } }
```

- `languages` only extends the built-in map. A built-in extension or a built-in language name is rejected with CFG006 (`src/CodeAtlas.Scanner/RepoConfig.cs:30`, `:35`, `:250`).
- Caution: a label does not make an analyzer read the file. Today no analyzer reads `.java`. The label only changes the language name in the work order (`knowledge/decisions.md`, repo config follow-ups).
- Limits: 100 entries, 64 KiB file, depth 8. A bad file exits 2 and writes no snapshot.
- An empty config gives the same snapshot ID as no config.

## Level 2: change one language's behavior (no core change)

Use this when the analyzer exists and only its settings must differ.

`analyzers.<id>` in `.codeatlas.json`:

```json
{
  "analyzers": {
    "cobol": {
      "dialect": "gnucobol",
      "sourceFormat": "free",
      "overrides": [ { "paths": ["legacy/**"], "sourceFormat": "fixed" } ]
    }
  }
}
```

How it works:

1. The analyzer implements `IConfigurableAnalyzer` (`SettingsKey`, `CheckSettings`).
2. The CLI checks the section before any scan work (`src/CodeAtlas.Cli/AnalyzerSettingsResolver.cs`).
3. The analyzer gets only its own canonical JSON in `WorkOrder.Settings`.
4. A bad shape is CFG007; settings the analyzer rejects are CFG008. Both exit 2.
5. An ID that no analyzer owns gives `scan.config-unknown-analyzer`, not an error.
6. A present section changes the snapshot ID. No section or `{}` keeps the old ID.

The full COBOL example, with every key and limit, is `knowledge/cobol-dialects.md`.

Use this level for dialect data, path overrides, extra reserved words and copybook paths. Do not hard-code a vendor name in the parser. Make the difference data.

## Level 3: add a real analyzer (code)

Use this when a language needs its own facts.

### 3.1 Create the project

```text
src/CodeAtlas.Analyzers.<Lang>/
  <Lang>Analyzer.cs
  <Lang>Texts.cs        // diagnostic codes and messages
  Model/ Syntax/ ...
tests/CodeAtlas.Analyzers.<Lang>.Tests/
fixtures/<lang>-basic/  // README.md is the oracle
```

Reference `CodeAtlas.Core` only. Add the project to `CodeAtlas.slnx` and the test project to the solution.

### 3.2 Implement the interfaces

`IAnalyzer` (`src/CodeAtlas.Core`):

- `Id` - stable analyzer ID, for example `mylang`.
- `Version` - enters the manifest. A change of facts should change it.
- `CanAnalyze(WorkOrder)` - true when at least one file matches. Use the order with settings.
- `Analyze(WorkOrder, CancellationToken)` - return one graph fragment.

Optional `IConfigurableAnalyzer`:

- `SettingsKey` - the key under `analyzers`.
- `CheckSettings(canonicalJson)` - reject bad settings with a clear problem text.

### 3.3 Emit valid facts

- Node kinds, edge kinds and facets must pass `SchemaValidator` (`ucg/1`, UCG001 to UCG009).
- Facet keys are `<namespace>.<name>`, for example `mylang.kind`.
- Parameter types in callable IDs are fully qualified.
- Use one sanitizer for all source text that reaches an ID, name, facet or message.
- Give each phase its own try/catch. A failure becomes one `<lang>.phase-failed`.
- Check the deadline and cancellation. At a budget, return a partial answer plus one diagnostic, never an exception.
- Keep output order stable. The same input must give the same bytes.

### 3.4 Register the analyzer

Two places:

1. `ScanPipeline.Default` in `src/CodeAtlas.Cli/CliApp.cs:19` - add `new MyLangAnalyzer()`.
2. Built-in extension map in `src/CodeAtlas.Scanner/RepositoryScanner.cs:228` (`Languages.BuiltIn`), and the two sets in `src/CodeAtlas.Scanner/RepoConfig.cs:30` and `:35`.

Why both: the scanner assigns the language to each file, and the config check must reject a `languages` entry that tries to remap a built-in extension.

The worker path needs no extra registration. `WorkerMain` passes `ScanPipeline.Default.Analyzers` to the child (`src/CodeAtlas.Cli/CliApp.cs:108`).

### 3.5 Cross-language edges (optional)

Add an `ILinker` in `src/CodeAtlas.Linkers` and register it in `ScanPipeline.Default`. A linker runs after the merge. Follow the existing rules: one exact match gives Exact confidence, several give Heuristic edges, no match gives an external node plus a diagnostic.

### 3.6 MCP and CLI

The MCP tools work over the graph, so they need no per-language code. Add a facet only when a query must filter on it. If a new node or edge kind is needed, change the schema in Core and the MCP mapper together.

### 3.7 Tests and anchors

- Unit tests for the parser, the sanitizer and each budget.
- An E2E test through the real CLI (`tests/CodeAtlas.Cli.Tests`).
- A fixture with a README oracle: expected nodes, edges and diagnostics.
- Keep the existing anchors unchanged, or record the new IDs in `knowledge/decisions.md` with the reason.
- Run `dotnet test CodeAtlas.slnx` and the frontend node tests when you touch the frontend.

### 3.8 Documentation

- Add a language guide in `knowledge/`, like `knowledge/cobol-dialects.md`.
- Add a row to `knowledge/MAP.md` and `knowledge/workspace.md`.
- Record the decision and the open limits in `knowledge/decisions.md`.

## Checklist

| Question | Where |
| --- | --- |
| Is the extension known? | `Languages.BuiltIn` and `RepoConfig.BuiltInExtensions` |
| Can a repo remap it? | No, CFG006 |
| Is the analyzer registered? | `ScanPipeline.Default` |
| Does it reference only Core? | `.csproj` |
| Can source text throw or hang? | per-phase try/catch, budgets, cancellation |
| Is the output deterministic? | stable order, no model output |
| Are IDs and paths canonical? | sanitizer, repo-relative `/` paths |
| Did the snapshot ID change? | expected; record the anchors |
| Is there a fixture oracle? | `fixtures/<lang>-basic/README.md` |
| Is the config documented? | `knowledge/<lang>-....md` |

## Related

- Scan flow: `knowledge/flows/scan.md`
- COBOL dialect example: `knowledge/cobol-dialects.md`
- Decisions and open questions: `knowledge/decisions.md`
