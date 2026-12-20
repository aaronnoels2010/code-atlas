# Security, performance and health summary

CodeAtlas ships risk rules only for facts the graph already contains. Every rule has
must-flag and must-not-flag tests in `tests/CodeAtlas.Rules.Tests/RiskRuleTests.cs`.

## Shipped risk rules (pack `1.2.0`, category `security` / `performance`)

| Rule | Severity | Confidence | Flags when |
| --- | --- | --- | --- |
| `sec.endpoint-inventory-gap` | Warning | exact when facts complete; heuristic/unresolved with incomplete traversal or unresolved links | An endpoint (non-test, non-generated) has no incoming `exposes` handler. |
| `sec.endpoint-sensitive-sink` | Warning | heuristic, or unresolved when facts/path unresolved; never exact | A non-test endpoint reaches an external target whose name matches the sensitive-sink list through `calls`/`references`/`depends_on`/`consumes`. This is name-based evidence, **not** data-flow proof. |
| `perf.high-fan-in` | Note | from the fan-in fact (exact/heuristic/unresolved; unresolved if facts incomplete) | A mapped callable/type has at least `rules/1.thresholds.highFanIn` distinct dependents through dependency edges. Default threshold 10; range 2..1000. |
| `perf.blocking-call` | Note | heuristic, or unresolved when facts/edge unresolved; never exact | A call edge targets an external blocking/synchronous API (`thread.sleep`, `thread.join`, `task.wait*`, `getawaiter`/`getresult`, task `.result`). Name-based candidate, not runtime proof. |

Sensitive sink markers are matched on the target id: `process.start`, `file.delete`,
`directory.delete`, `file.writealltext`, `file.appendalltext`,
`sqlcommand.executenonquery`, `sqlitecommand.executenonquery`, `assembly.load` and
`activator.createinstance`. Evidence is capped at 12 items per finding and includes
caller/target/edge/span where available. Findings are deterministic (fingerprints over
stable ids) and can be suppressed by baseline or disabled in `rules/1.disabledRules`.

## Requires-facts backlog

These rules are not run and never guess. `audit/1` and SARIF run properties expose them
with `status: requires-facts`, required facts and a reason:

- `sec.taint-data-flow` — `data-flow`, `source-sink-taint`
- `sec.auth-bypass` — `authorization-policy`, `route-auth-facts`
- `perf.n-plus-one` — `datastore-query-facts`, `runtime-call-log`
- `perf.runtime-blocking` — `runtime-timing`, `thread-block-facts`

An optional Semgrep/Opengrep adapter remains outside core until the licence decision.

## Health summary (`health/1`)

`health` is a counts-based summary, not a universal score. It compares reported audit
counts to explicit budgets from a separate strict config:

```json
{"schema":"health/1","maxErrors":0,"maxWarnings":10,"maxNotes":50}
```

`maxErrors` defaults to 0; `maxWarnings` and `maxNotes` are optional whole numbers
0..100000; the file is capped at 64 KiB and unknown keys are rejected.

Status is `critical` when reported errors exceed `maxErrors`, `attention` when warnings
or notes exceed a configured budget, otherwise `clear`. Output identifies
`method: rule-count-budgets`, lists basis strings, reported/suppressed/severity/category/
rule counts, security/performance/risk finding counts and the `requires-facts` backlog.
There is no score field.

## CLI and views

```bash
dotnet run --project src/CodeAtlas.Cli -- health <snapshot> [--config] [--rules] [--baseline] [--health-config] [--out]
dotnet run --project src/CodeAtlas.Cli -- graph <snapshot> --out <file.html> [--health-config <file>]
dotnet run --project src/CodeAtlas.Cli -- audit <snapshot> --format sarif --rules <file>
```

`health` prints or writes `health/1`; invalid health config is exit 2, unreadable snapshot
exit 1. `graph --health-config` embeds `architecture.health` and adds
`securityFindingCount`/`performanceFindingCount`/`riskFindingCount` to the architecture
summary. Dashboard health/risk counts, audit JSON findings and SARIF results all come
from the same `AuditResult`, so their reported counts match.
