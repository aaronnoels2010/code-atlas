# Report: jcl-analyzer (first slice) — done

Outcome: **done** on 2026-12-11. All five gates pass.

## What changed

- New analyzer `jcl` (`src/CodeAtlas.Analyzers.Jcl`, id `jcl`, version `0.1.0`): tolerant fixed-format JCL reader (content to column 72, comma continuations, `DD *` in-stream skip, per-file failure isolation with a `jcl.*` diagnostic). Facts: job/proc/step `callable` nodes (`jcl.kind` facets) with `contains` nesting; step `calls` edges to `ext::jcl:program:*` or `ext::jcl:proc:*` externals (in-file procs resolve to their proc node); DD `references` edges to `ext::jcl:dataset:*` with facet `jcl.dd`; INCLUDE `references` to `ext::jcl:member:*`; JCLLIB ORDER dataset references.
- New linker `jcl-program` (`src/CodeAtlas.Linkers/JclLinker.cs`): step `calls` targets resolve by upper-cased name to COBOL program nodes and to proc nodes in other files (one candidate Exact, several Heuristic with `jcl.candidates`, zero candidates leave the external node silently). The linker version enters the manifest only when it emits facts, which keeps existing fixture anchors unchanged.
- Scanner: `.jcl` is a built-in extension (language `jcl`). CLI default pipeline registers the analyzer (isolated workers included) and the linker.
- Fixture `fixtures/jcl-basic/` with a README oracle (nothing installed).

Docs impact: `knowledge/workspace.md` (analyzer row, Linkers row, CLI row), `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,263).

## Evidence (orchestrator, own commands)

- Red first: new analyzer/linker tests failed (missing types) plus real scanner-mapping assert failures (`evidence/red-w1.txt`, local).
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,263 pass, 0 fail (was 2,214; Jcl.Tests 34, LinkerTests 35, Scanner 331).
- Fixture scan: `c6af26b0...` isolated = `--in-process` (16 nodes, 21 edges, 0 diagnostics). Steps S3 and PS1 call `ext::jcl:program:COBPROG` and each carries a linker `references` edge to `cobol::src/COBPROG.cob#COBPROG`.
- CardDemo re-scan (pinned clone, pilot config): snapshot `7b345cbd...`, 8,507 nodes, 10,711 edges, 27 diagnostics. Own counts: 55 job nodes, 136 step nodes, 55 JCL file nodes, 24 program externals with 128 `calls` edges, 11 linker `jcl.program` edges, 0 `jcl.*` diagnostics. Wall time 1.6 s including `dotnet run` startup.
- Hostile probes (own commands): 16,000 duplicate-step scan 2.06 s total wall (pre-fix: quadratic, 20.13 s at 32,000 lines in the reviewer probe); trailing-comment probe gives clean externals `ext::jcl:program:COBPROG` and `ext::jcl:dataset:MY.DATA`.

## Reviews

- Spec (fresh): ship-with-notes, all 6 exit tests pass; the conditional linker-version rule judged anchor-protecting; the extra JCLLIB fact noted as inside new-project paths.
- Quality (fresh): BLOCK — B1 quadratic duplicate-id scan; B2 trailing comment field corrupts the last parameter value. Fixed in round 1: per-base-id suffix counter, `CutComment` at the first top-level blank, linker follows only step-sourced edges. +7 tests.
- Confirmation (fresh): PASS — independent timing ratios linear (1.28× per doubling incl. startup), comment externals clean incl. a COND-first probe, fixture anchor reproduced.

## Gates

| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md exit tests 1–6; one writer slice |
| protection | pass | new project + registration only; no existing analyzer behavior change; anchors verified |
| evidence | pass | red→green, build, 2,263 tests, fixture ID isolated = in-process, CardDemo counts reproduced |
| second-opinion | pass | spec ship-with-notes; quality BLOCK ×1 fixed in round 1; confirmation PASS |
| report | pass | this file; journal: decisions.md +1 section, workspace.md rows, adoption.md test count |

## Accepted risks (recorded, unchanged)

- Linker emits one edge per candidate with no cap (spec-mandated); an estate with thousands of same-name COBOL programs creates thousands of edges per step.
- Tab-indented continuation lines do not join; sanitized step/proc names can collide (`A.B` vs `A_B`); `SYSOUT=*` also starts the in-stream skip (benign, next `//` line clears it).
- Symbolic parameters, SET/IF evaluation, proc expansion and OVERRIDE stay out of scope.
