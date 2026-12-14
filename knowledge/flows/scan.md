# scan: repo to snapshot

Entry: `codeatlas scan <repo> --out <dir> [--in-process] [--deadline <s>] [--root [<name>=]<dir>]... [--prescan]`   src/CodeAtlas.Cli/CliApp.cs:229
Output: the snapshot ID alone on stdout; a summary line on stderr. Exit codes: Ok 0, Failure 1, UsageError 2, Cancelled 130 (CliApp.cs:23). `--prescan` prints the pre-scan report on stdout instead and writes nothing (guide: `knowledge/scan-roots-and-links.md`).

## Steps

1. `Program.cs` hooks SIGINT and SIGTERM for `scan` only; the token cancels the scan and the worker tree is killed.   src/CodeAtlas.Cli/Program.cs:15
2. `ResolvePipeline` takes `ScanPipeline.Default` (5 analyzers, `CobolAnalyzer` last, 1 linker) and wraps each analyzer in `ProcessAnalyzer`.   CliApp.cs:18, CliApp.cs:110
3. `RepoConfig.Load` reads the optional `.codeatlas.json`.   CliApp.cs:240
4. `AnalyzerSettings.Resolve` hands each `IConfigurableAnalyzer` only its own `analyzers.<id>` section.   CliApp.cs:248, src/CodeAtlas.Cli/AnalyzerSettingsResolver.cs:25
5. `RepositoryScanner.Scan` walks the repo and gives files, projects and diagnostics. The WorkOrder is built from them.   CliApp.cs:255, src/CodeAtlas.Scanner/RepositoryScanner.cs:24
6. For each analyzer, `settings.OrderFor` builds its order (the order plus its own canonical settings); `CanAnalyze` is called on that order, and `Analyze` gets the same order. The fragment goes into the GraphBuilder and the version into the version map.   CliApp.cs:262
7. Under isolation, `ProcessAnalyzer.Analyze` starts a child (`__worker <analyzerId>`), sends the order as JSON, and reads one fragment back. The child runs `WorkerHost.Run`; `HostWatcher` ends it if the host dies.   src/CodeAtlas.Isolation/ProcessAnalyzer.cs:35, WorkerLauncher.cs:8, WorkerHost.cs:13, HostWatcher.cs:12
8. `BuildLenient` merges the fragments. A node ID that two analyzers both emit becomes a conflict, not a crash.   CliApp.cs:268, src/CodeAtlas.Core/Graph.cs:66
9. `LinkerRunner.Run` runs the L1 linkers (`http-routes`) on the merged graph.   CliApp.cs:269, src/CodeAtlas.Core/Linking.cs:16
10. `GraphRepair.Repair` drops or repairs bad elements. `RepairDiagnostics` turns repairs and conflicts into capped diagnostics.   CliApp.cs:273, src/CodeAtlas.Core/GraphRepair.cs:14
11. `SchemaValidator.Validate` checks `ucg/1` (UCG001 to UCG009).   CliApp.cs:282, src/CodeAtlas.Core/SchemaValidator.cs
12. `SnapshotWriter.Write` writes graph.jsonl and manifest.json; the ID is a SHA-256 over the graph and the inputs.   CliApp.cs:292, src/CodeAtlas.Core/Snapshot.cs:62

## Decisions in the path

| Condition | Result | Where |
| --- | --- | --- |
| `<repo>` is not a directory | exit 1 | CliApp.cs:231 |
| `.codeatlas.json` invalid (CFG001 to CFG007, CFG009, CFG010) | exit 2, before any scan work | CliApp.cs:242 |
| `--root` name given twice, or equal to a config root name | exit 2 | CliApp.cs (Scan) |
| A root directory does not exist | exit 1, nothing written | CliApp.cs (Scan) |
| `--prescan` | scan without hashes, report on stdout, exit 0, no analyzer, no snapshot | CliApp.cs (Scan) |
| A directory link is not in `followLinks` | link skipped, SCAN003, stderr `Ignored N directory link(s)` | RepositoryScanner.cs (FollowOrReport) |
| An analyzer rejects its settings (CFG008) | exit 2, all messages printed | CliApp.cs:249 |
| `--in-process` | analyzers run in the host, no child, no deadline | CliApp.cs:114 |
| `CanAnalyze(settings-order)` is false | analyzer is skipped; its version is not in the manifest. A COBOL `extensions` setting counts, also with no built-in COBOL file | CliApp.cs:262 |
| Schema issues after repair | issues on stderr, exit 1, no snapshot | CliApp.cs:283 |
| Config absent or empty | config hash text is unchanged, so old snapshot IDs stay the same | CliApp.cs:291 |

## Errors

| Code | Cause | Where |
| --- | --- | --- |
| `isolation.worker-timeout` | child passed the deadline (default 300 s, max 86400 s) | IsolationTexts.cs:8 |
| `isolation.worker-crashed` | child died or did not start | IsolationTexts.cs:9 |
| `isolation.worker-protocol` | child gave output the host cannot read | IsolationTexts.cs:10 |
| `isolation.worker-memory` | child passed the memory cap | IsolationTexts.cs:11 |
| `cobol.*` | COBOL analyzer findings and limits (23 codes); the scan goes on. List: `knowledge/cobol-dialects.md` | src/CodeAtlas.Analyzers.Cobol/CobolTexts.cs:9 |
| `frontend.*` | Node toolchain problems; the scan goes on | src/CodeAtlas.Analyzers.Frontend/FrontendTexts.cs:12 |

All isolation and analyzer failures become diagnostics in the graph. They do not stop the scan.

## Invariants

- Same repo, same analyzer versions, same options give the same snapshot ID, also from a copy in another path.   guarded by tests/CodeAtlas.Cli.Tests/Phase2Tests.cs:47
- Closing the host with SIGKILL leaves no worker running (`HostWatcher`, exit 5).   guarded by tests/CodeAtlas.Cli.Tests/IsolationCliTests.cs:142

Smoke check: `dotnet test tests/CodeAtlas.Cli.Tests`

Basis: src/CodeAtlas.Cli/CliApp.cs@d7d09909d34d, src/CodeAtlas.Cli/Program.cs@ce82c6278fa8, src/CodeAtlas.Cli/AnalyzerSettingsResolver.cs@79f2c0d3db04, src/CodeAtlas.Scanner/RepositoryScanner.cs@703bfb7d0d63, src/CodeAtlas.Isolation/ProcessAnalyzer.cs@9620e0965a0c, src/CodeAtlas.Isolation/WorkerLauncher.cs@33b5c195153f, src/CodeAtlas.Isolation/WorkerHost.cs@5cc01fcbf38f, src/CodeAtlas.Isolation/HostWatcher.cs@5f93b298f23d, src/CodeAtlas.Isolation/IsolationTexts.cs@ea94072e34a1, src/CodeAtlas.Core/Graph.cs@cec60fcaa586, src/CodeAtlas.Core/Linking.cs@d6e88f7f926e, src/CodeAtlas.Core/GraphRepair.cs@6bc415297db0, src/CodeAtlas.Core/SchemaValidator.cs@9d7aff185e9e, src/CodeAtlas.Core/Snapshot.cs@3bc0439a2608, src/CodeAtlas.Analyzers.Frontend/FrontendTexts.cs@acf72b93c636, src/CodeAtlas.Analyzers.Cobol/CobolTexts.cs@ec2c88da4fd9
