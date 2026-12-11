# Run: repo-config

Phase:   done
Level:   L1
Started: 2026-12-09

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| S1 | 1 | Scanner: RepoConfig, exceptions, GitIgnore extra rules, language map, tests | src/CodeAtlas.Scanner, tests/CodeAtlas.Scanner.Tests | done | Orchestrator ran: full suite green, Scanner 146 (was 64), 0 warnings; only the 5 expected paths changed (RepoConfig.cs, GitIgnore.cs, RepositoryScanner.cs, ScannerTexts.cs, RepoConfigTests.cs). Agent: red first by compile error, then 77 of 145 failing assertions on stubs, one extra fix (invalid UTF-8 gives CFG003). Notes: SCAN010 cap text names `.gitignore` when config rules hit the cap (nit); BOM stripped; ignore rules applied in sorted order. |
| S2 | 2 | CLI: load config, exit 2 on error, options hash, tests | src/CodeAtlas.Cli, tests/CodeAtlas.Cli.Tests | done | Agent: red first, 6 of 10 new tests failed on real assertions (bad config exit 0 instead of 2; config not applied). Orchestrator ran: full suite 1,002 pass (Cli 103, Scanner 146, CSharp 287, Web 185, Core 183, Isolation 44, Mcp 31, Linkers 23), 0 warnings. Files: CliApp.cs, CliTexts.cs, RepoConfigCliTests.cs. Agent risk: the `.vue` isolated-vs-in-process test proves only that the pipeline accepts the config (no analyzer reads .vue yet). |
| V1 | 3 | verify (suite, anchors, real CLI) | - | done | Orchestrator ran through the built CLI: anchors csharp-mixed ffdbc731...4ea4 and web-js 38eb9a9e...3198 equal isolated and --in-process. `{}` gives 38eb9a9e (same as no file). `ignore web` gives 2ca17581... (8 files); the same rule as `["web","web"]` with an empty `languages` gives 2ca17581 again. `languages {.vue:vue}` gives d913282b (differs, by design: the options text changes). Bad files: duplicate key (CFG003), bad JSON (CFG003), `.cs` remap (CFG006) all exit 2 and no --out directory. |
| R | 4 | spec review (haiku/high) and quality review (sonnet/medium), fresh, parallel | - | done | Spec (haiku/high): ship with notes; exit tests 2 to 4 MET, rules CFG001 to CFG006 as specified, nothing out of scope built; notes: depth-8 boundary untested, BOM accepted (not in contract), SCAN009/010 text names .gitignore for config rules, rule `/` is a no-op, anchor test in config tests runs `--in-process` only. Quality (sonnet/medium): ship with notes; 1 IMPORTANT proven (lone surrogate escape in a string or key throws InvalidOperationException, so `scan` prints `Scan failed` instead of CFG003; I reproduced it first); nits: SCAN010 text, invisible BOM literal, no-op same-path test, weak `.vue` test. Clean: FIFO, symlink, directory, size race, invalid UTF-8, depth, regex cost (NonBacktracking, 200 ms), GitIgnore refactor behavior. |
| FX1 | 5 | fix the surrogate defect and nits (orchestrator, one writer) | src/CodeAtlas.Scanner, tests/CodeAtlas.Scanner.Tests, tests/CodeAtlas.Cli.Tests | done | Red first: 5 new tests failed (4 surrogate cases, cap text). Fix: catch InvalidOperationException in `Load` and `Parse` giving CFG003; BOM via `Encoding.UTF8.Preamble`; texts `RuleCapFor(source)` and `RuleNotEvaluatedFor(source)` (the `.gitignore` text stays byte-equal); new guard tests (depth 8 and 9, BOM); `.vue` CLI test now also compares with the ignore-only scan. Orchestrator ran: 1,008 pass, 0 failed, 0 warnings; real CLI on the 3 surrogate files: exit 2, CFG003, no --out directory; anchors unchanged. No re-review of FX1: the proven repro is the check. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit test 1 to 6; CONTRACT.md; S1 and S2 paths disjoint, run in order |
| protection | pass | L1, no push, no commit; no protected paths |
| evidence | pass | V1 and FX1: 1,008 tests, anchors isolated and in-process, real CLI scenarios. Docs impact: knowledge/workspace.md (config row, invariant), knowledge/decisions.md (new section). |
| second-opinion | pass | R: spec and quality both ship with notes; the one important finding is fixed and re-proven by the orchestrator. Reviewers were not the author. |
| report | pass | REPORT.md written; curate: decisions.md section and workspace.md lines added. No scripts/check-run.mjs installed, so no checker ran. |

## Decisions
- Unknown-language files do not change the snapshot ID (orchestrator experiment: `.codeatlas.json` `{}` and `{ }` in a copy of web-js both gave 38eb9a9e...3198). So an empty config equals no config.
