# Brief: repository config file `.codeatlas.json`

Goal:        A repository can tune a scan without code changes: extra ignore rules and extra file extension to language names. A repo without the file scans exactly as today.
Type:        feature
Level:       L1 (edits, tests, local work; no commit unless asked; never push)
Delegation:  orchestrator; writers S1 (Scanner) then S2 (CLI), sonnet/medium; reviewers fresh (spec haiku/high, quality sonnet/medium)
Owner choice (user, 2026-12-09): "start" on the first step proposed after the question about adding languages and adapting repositories.

## Exit test (observable)
1. Repo without `.codeatlas.json`: anchors unchanged, `ffdbc731…4ea4` (csharp-mixed) and `38eb9a9e…3198` (web-js), isolated and `--in-process`.
2. `ignore` rules remove matching files and directories from the scan (directory name, name glob, anchored glob, same semantics as the root `.gitignore` basics). `languages` gives new extensions a language name (`.vue` -> `vue`). Each has a red-first test.
3. A config of `{}` or with only empty sections gives the same snapshot ID as no file. The same rules and map in another order or formatting give the same snapshot ID. A different rule set gives a different ID.
4. A bad file gives exit 2, a message with a code CFG001 to CFG006, and no snapshot written. Each code has its own red-first test.
5. `dotnet test CodeAtlas.slnx` green, 0 warnings (910 before).
6. Docs impact: knowledge/workspace.md (config file, invariant), knowledge/decisions.md (decision and assumptions).

## Scope in
Scanner (`RepoConfig`, `RepoConfigException`, `ScanOptions.Config`, `GitIgnore` extra rules, language map), CLI (load, error exit, canonical options hash), tests, knowledge.

## Scope out
Analyzer plugin loading or an analyzer list in the config; a Vue or Java analyzer; Maven or Gradle detection; config in sub-directories; config overrides of built-in extensions; negation or nested rules; a CLI flag for the config path.

## Assumptions (recorded, reversible)
- JSON, no new package (System.Text.Json). File name `.codeatlas.json` in the repo root only.
- `languages` extends the built-in map only: a built-in extension or a built-in language name as a value is an error (CFG006). Reason: remapping `.cs` or naming `csharp` would feed foreign files to a deep analyzer.
- Strict: unknown keys, duplicate keys, wrong types are errors, so typos do not pass silently.
- A bad config stops the scan (exit 2); it is not repaired. Reason: a silent ignore would hide files the user wanted ignored.
- The config affects the snapshot only through its canonical form (sorted, deduplicated), appended to the options text that is hashed.
