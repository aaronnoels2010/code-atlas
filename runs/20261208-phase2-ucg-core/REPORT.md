# Report: phase2-ucg-core

Goal:   A versioned UCG schema (`ucg/1`), fully qualified symbol IDs, snapshot diff, a linker framework with one cross-language linker (JavaScript HTTP call to ASP.NET route).
Type:   feature
Level:  L1
Phase reached: review (third quality review). Run ended **blocked** by the three-failure rule.

## Result

All exit-test items are met and verified by me. The quality gate failed three times. The last failure is one small, reproduced defect: a node conflict inside the linker still aborts a scan.

## Slices

| Slice | Work | Result |
| --- | --- | --- |
| S0 | scaffold: projects, kind constants, `HttpPaths`, fixture `web-js` | done |
| A, B, C, D, E | Core schema, validator, diff, linker framework; C# IDs and endpoints; Scanner languages; JS call-site stub; `HttpRouteLinker` | done |
| W | CLI wiring, `diff`, end-to-end tests | done |
| R (spec, quality) | spec: ship with notes; quality: block (F1 to F4) | fix round 1 |
| FX-Core, Scanner, CSharp, Linker, Web, Cli | fixes for F1 to F4 and spec notes | done |
| R2 | re-review: block (5 new defects of one class) | fix round 2 |
| FX2-Core, CSharp, Web, Cli | `GraphRepair`, lenient builder, extension blocks, shared ext nodes, ext targets for nodeless calls, stricter JS options | done |
| R3 | re-review 3: block (linker conflict) | run blocked |

## Evidence

- `dotnet test CodeAtlas.slnx`: 842 passed (Mcp 31, Linkers 23, Core 181, Analyzers.Web 185, Cli 71, Scanner 64, Analyzers.CSharp 287), 0 warnings. I ran it.
- Exit test, checked through the real CLI:
  1. Schema validator: nine codes, one test each; both fixtures validate clean.
  2. Identity: `Take(A.Foo)` and `Take(B.Foo)` are distinct, no `csharp.id-collision`.
  3. Diff: a blank line at the top of a file gives 25 `moved` lines and exit 1; with `--ignore-moves` the output is empty and exit 0; one changed call gives exactly its two edge lines; identical snapshots exit 0.
  4. Linker on `fixtures/web-js`: 6 endpoints, 7 call sites, 9 `consumes` edges (Exact 2, Heuristic 4, Unresolved 3), 2 `link.http-dynamic`, 1 `link.http-no-endpoint`.
  5. Determinism: the same snapshot ID from a copy in another directory, for both fixtures.
  6. `ucg/0` snapshots are rejected with a message that names both versions.
- Anchors: `scan fixtures/csharp-mixed` = `ffdbc7311e57512702a97bd7d80d4aa1c37967c922586f8ac0e7041e166c4ea4` (was `84581ae8…368f`); `scan fixtures/web-js` = `38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198`.
- Real C# code (DotNetNuke 5,339 files, MassTransit 5,511, Pluto 2,834; reviewer also nopcommerce, smartstorenet, eshop): all exit 0 in 1 to 25 s with zero repairs. Against the earlier snapshots: no removed edges, calls previously dropped are now present.
- Docs impact: knowledge/decisions.md and workspace.md updated.

## Blocked

Gate second-opinion failed three times (F1 to F4; five abort or loss defects; linker conflict).

The open defect (important, reproduced by me):
- Input: a repo with an `.aspx` file `<%@ Page Inherits="http GET /api/x" %>` and a JavaScript file `fetch('/api/x');`.
- Result: `scan` exits 1 with `Node 'ext::http GET /api/x' was added twice with different content`; no snapshot.
- Cause: `LinkerRunner.Run` (`src/CodeAtlas.Core/Linking.cs:23`) builds with the strict `GraphBuilder.Build()`. The linker and the WebForms analyzer create the same `ext::` Id with different content.
- It breaks the principle of fix round 2: a scan of untrusted code never aborts for one element.

**What would unblock:** use `BuildLenient` inside `LinkerRunner` and report linker conflicts as `scan.node-conflict` in the CLI. Add the repro as a test. Optionally fix the nits below. The change is small and local (Core `Linking.cs`, CLI). It needs a new run, because this one ended.

## Nits (not blocking, recorded)

- N1: extension members with different receivers share one ID (reported by `csharp.id-collision`).
- N2: empty-name types in broken source give repairs, not aborts.
- N3: a JS string with an escape such as `'poSt'` gives a wrong method and an Unresolved edge.
- N4: the facet regex accepts a trailing newline.
- N5: aspx `Inherits` with `A+B` or `A<int>` stays unresolved; a project with no C# sources loses its WebForms `contains` edges (repaired, reported).
- Size amplification at the candidate cap: 20,000 calls x 16 candidates gave a 113 MB graph.
- Not recall regressions, but gaps: `new C()`, `base(...)`, `foreach`, `await`, `using` give no call edges.

## Assumptions

- `ucg/0` is no longer supported (no customer data exists).
- The JavaScript reader is a small stub; phase 5 replaces it.
- A scan of untrusted code repairs one bad element with a diagnostic instead of aborting. Tests on both fixtures assert zero repairs, so analyzer defects still fail the build.
- A `<Compile Include>` that names a non-`.cs` file is no longer a project source.
- Review standard: `block` only for an important finding proven by experiment.

## Shipped

Nothing committed or pushed (L1). Changes are in the working tree.

## Cost

About 40 agents in total: 12 writers in the main build and first fix round, 6 in the second fix round, 3 reviewers per round. 2 gate retries.

## Curated

- knowledge/decisions.md: Phase 2 section (owner choices, schema, anchors, repair design, deferred list); workspace.md: layout, commands, invariants.

## Not verified

- Linux, Windows, musl.
- Two linkers in one scan (only one exists).
- Memory use on a very large repository.
- The Roslyn bind hang from run 3 and process isolation are still open.
- ASP.NET behaviour claims about which classes are controllers were not run against a real app.
