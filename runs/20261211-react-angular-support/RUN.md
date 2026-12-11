# Run: react-angular-support

Phase:   done (report written; commit follows)
Level:   L1 (local commit at end; never push)
Started: 2026-12-11
Basis:   support check 2026-12-11 (Vue yes; React/Angular only incidental); owner: "do react and angular now so I can test it as fast as possible"

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | React JSX usage edges + .jsx built-in; Angular @Component facets, templateUrl/inline template edges, standalone imports, template tag + event edges; .html built-in language gated on TS/Vue presence; fixtures react-tsx + angular-ts with README oracles; node tests + C# E2E tests | src/CodeAtlas.Scanner/** (mapping only), src/CodeAtlas.Analyzers.Frontend/FrontendAnalyzer.cs, node/lib/walk.mjs, node/lib/analysis.mjs, node/lib/request.mjs (A4), node/lib/graph.mjs (accessor only if needed), node/lib/compiler-host.mjs (only if .jsx needs it), fixtures/react-tsx/**, fixtures/angular-ts/**, tests/CodeAtlas.Analyzers.Frontend.Tests/**, node/test/**, knowledge/workspace.md | done | Writer: red 5 tests fail for the right reason (evidence/red-w1.txt); green node 161, Frontend.Tests 169, Cli.Tests 211, full suite 2,179, build 0 warnings. Fixture IDs react ac836058..., angular fd083fbb..., vue-ts anchor unchanged. Deviations: request.mjs allowlist (A4), allowJs checker option (A5), ts.getDecorators (getModifiers excludes decorators in TS 5.9), C# E2E builds ScannedFile languages by hand (no Scanner ref in that test project), imports facet wins over template facet on the single references edge (README records it). Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1-6; one writer slice, paths disjoint by construction |
| protection | pass | no protected path in adoption.md; no new dependency; no version bump |
| evidence | pass | see Evidence: red then green, build 0 warnings, suite 2,179, node tests 161, fixture IDs isolated = in-process, vue-ts anchor unchanged |
| second-opinion | pass | spec ship-with-notes; quality BLOCK (3 high) fixed in round 1; confirmation 1 BLOCK (default imports) fixed in round 2; confirmation 2 PASS (all three default-export forms probed) |
| report | pass | REPORT.md written; journal: decisions.md +1 section, workspace.md frontend row, adoption.md test count 2,182 |

## Assumptions
- A1: no `scripts/` in the repo; trace tool external (`/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`, verified ok on prior runs). No `check-run.mjs`; gates by hand.
- A2: minimum viable semantics per the brief deliverable list. Angular NgModule metadata, routing and template data bindings stay out of scope.
- A3: no analyzer version bump. New facts appear only for `.jsx`, `.html` and `@Component` inputs, so existing anchors must stay unchanged (exit test 6).

- A4 (orchestrator clarification, 2026-12-11): `node/lib/request.mjs` is in scope. The request validator must accept language `angular-template`, otherwise the Node entry rejects template files before analysis. Two lines changed.
- A5: checker option `allowJs: true` (in `analysis.mjs` scope). Without it the checker does not resolve the extensionless `./components/UserBadge` import to the `.jsx` file and the JSX edge is lost. Existing anchors stay green (see Evidence).

## Evidence
- Baseline: HEAD `6d06d1e` (CardDemo pilot commit), tree clean at run start.
- Orchestrator (2026-12-11, own commands): `npm test` in `node/` 161 pass, 0 fail. `dotnet build CodeAtlas.slnx` 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx --no-build`: 2,179 pass, 0 fail (was 2,176).
- CLI fixture scans (own commands, `CODEATLAS_NODE_MODULES` set to the source toolchain because a clean rebuild wipes `bin/.../node/node_modules`; environment, not code): react-tsx `ac836058...` isolated = `--in-process` (9 nodes, 10 edges, 0 diagnostics); angular-ts `fd083fbb...` isolated = `--in-process` (10 nodes, 13 edges, 0 diagnostics); vue-ts `53d002be...7c87` isolated = `--in-process` (anchor unchanged). Snapshot inspection by the orchestrator confirms: two `react.jsx=true` calls edges (App->Greeting, App->UserBadge), `depends_on` to `ext::npm:react`, Angular facets on both component classes, `angular.event=click` calls edges to `onChildPicked` and `select`.

## Second-opinion round 1 (2026-12-11)
- Spec reviewer (fresh): ship-with-notes. Minor: no automated scanner-map test for `.jsx`/`.html`. Facet loss on the coincident imports/template edge judged information loss, not a violation.
- Quality reviewer (fresh): BLOCK (gate failure 1). High: quadratic `parseTemplate` on hostile HTML (990 KB → 60 s probe); template branch ignores `deadlineMs`; Angular `imports` edges ignore the imported name (edges to every `@Component` in the target file). Medium/low: aliased `Component` missed, selector lists unmatched, backslash `templateUrl`, unclosed-comment tag leak, dead property-access branch, no `expired()` in `angularTree`, no self-reference filter.
- Fix round 1 (W1): linear hand scanner for `parseTemplate` (abort at inner `<`/EOF, comment stop), `expired()` in the template branch and per component in `angularTree`, imported-name matching via new `bindingDetails`/`allBindings.imported`, aliased-decorator set, comma-split selectors, backslash normalization, dead branch removed, self filtered; +4 node tests (hostile 440 KB < 5 s, two-component imports, aliased imports, aliased decorator + selector list) and +3 scanner asserts (`.jsx`/`.html` mapping + CFG006). Red saved in `evidence/red-w1-r1.txt` (hostile probe timeout ~300 s; imports probes edge to both classes).
- Orchestrator re-verify (own commands): hostile CLI scan (450 KB `<div ` template in a copy of the Angular fixture) finishes in 0.92 s total wall including `dotnet run` startup; build 0 warnings; full suite 2,182 pass (Scanner 328 = 325+3); node tests 165 pass; fixture IDs unchanged: react `ac836058...`, angular `fd083fbb...`.
- Confirmation review 1 (fresh): BLOCK on one remaining defect — a default import (`imported="default"`) never matches a component class name. All other round-1 items confirmed (hostile ratios ~1.09/1.07 linear, deadline gate, scanner asserts 10 pass).
- Fix round 2 (W1): `angularClassIsDefault` helper (modifier, `export default Name`, `export { Name as default }`) records `isDefault` per component; matcher accepts `imported === "default"` only for `isDefault` components. New node test for the default-import case (red in `evidence/red-w1-r2.txt`). Orchestrator re-verify: node tests 166 pass; angular fixture ID still `fd083fbb...`.
