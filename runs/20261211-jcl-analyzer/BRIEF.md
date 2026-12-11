# Brief: JCL analyzer (first slice) with program linker

Goal:        Scan `.jcl` files into the graph: jobs, steps, EXEC PGM/PROC targets, DD dataset references, PROC definitions. Link EXEC PGM steps to COBOL program nodes by name. Prove it on CardDemo (55 JCL files).
Type:        feature
Level:       L1 (edits, tests, local commit; never push)
Delegation:  orchestrator; one writer slice W1; fresh reviewers (spec + quality, never the author)
Owner choice (user, 2026-12-11): "do 1 and 4 now" — item 4 of the proposed order, after the pilot-fixes run (a0d470b).

## Deliverable

1. Scanner: `.jcl` is a built-in extension with language `jcl`.
2. New analyzer project `src/CodeAtlas.Analyzers.Jcl`, analyzer id `jcl`, version `0.1.0`, registered in the CLI default pipeline (isolated workers included — registration is the pipeline list in `CliApp.cs`).
3. Tolerant fixed-format JCL reader (never throws on text; per-file failure = one diagnostic):
   - Physical lines: `//` prefix, columns beyond 72 ignored, continuations joined (trailing comma at end of col<=72 content + a following continuation line).
   - Comments (`//*`, blank `//`) skipped. In-stream data after `DD *` / `DD DATA` skipped until a line that starts with `//`.
   - Statements parsed: `JOB`, `EXEC`, `DD`, `PROC`, `PEND`, `INCLUDE`, `JCLLIB`. Everything else is skipped without a diagnostic.
4. Graph facts per JCL file:
   - `file::` node (language `jcl`).
   - Job: `callable` node, facet `jcl.kind=job`, name = job name (label before JOB; fallback: file stem). Steps are `contains` children of the job.
   - Step: `callable` node, facet `jcl.kind=step`, name = step name. Steps with no label get generated names (`STEP1`, `STEP2`, ... in order). Duplicate step names in one job get `#2`, `#3` suffixes in the id only.
   - `EXEC PGM=X` → step `calls` → external `ext::jcl:program:X`. `EXEC PROC=X` or bare `EXEC X` → step `calls` → the in-file PROC node when the same file defines PROC X, else external `ext::jcl:proc:X`.
   - `PROC name` ... `PEND` blocks in the same file: a `callable` node facet `jcl.kind=proc`; its steps are `contains` children of the proc node (and still EXEC-fact sources). A PEND without PROC or a PROC without PEND (EOF) is tolerated silently.
   - `DD` with `DSNAME=`/`DSN=` under a step → step `references` → external `ext::jcl:dataset:<DSNAME>` with facet `jcl.dd=<ddname>`. `DD DUMMY`, `SYSOUT=*`, in-stream data and referbacks (`*.STEP.DD`) give no edge in this slice.
   - `INCLUDE MEMBER=X` → `references` edge from the file node to external `ext::jcl:member:X`.
   - Names are upper-cased; ids sanitize to `[A-Z0-9_]` plus separators, empty names fall back to the STEP<n> form. Parameter parsing tolerates quoted commas and parenthesized values.
5. Linker `JclLinker` (id `jcl-program`) in `CodeAtlas.Linkers`, registered after `HttpRouteLinker`:
   - Index COBOL program nodes (`cobol.kind=program`) by upper-cased name, and JCL proc nodes (`jcl.kind=proc`) by name.
   - For each step `calls` edge to `ext::jcl:program:X`: one candidate → `references` edge Exact, facet `jcl.program=X`; several → Heuristic edges to all, facet `jcl.candidates=<n>`; zero → no edge, no diagnostic (the external node already states the unresolved program).
   - Same for `ext::jcl:proc:X` against in-file proc nodes of OTHER files (the analyzer itself only links procs defined in the same file).
6. Fixture `fixtures/jcl-basic/`: one JOB file (steps: `PGM=IEFBR14`, an in-file PROC with a `PGM=COBPROG` step, `EXEC PROC=...` step, a direct `PGM=COBPROG` step, DD DSNAME lines, an INCLUDE) plus a minimal `COBPROG.cob`, with a README oracle. Fixtures for other languages stay read-only examples; this fixture is new.
7. No analyzer version bump elsewhere; existing anchors unchanged (cobol-ibm `959d10a4...`, cobol-free `071fb793...`, csharp-mixed, web-js, vue-ts `53d002be...`).

## Exit test (observable)

1. Red first: new analyzer/linker/scanner tests fail before the change.
2. Fixture scan (isolated = `--in-process`, same snapshot ID): job node contains its steps; the direct `PGM=COBPROG` step has a `calls` edge to `ext::jcl:program:COBPROG` AND a linker `references` edge to the COBOL program node for COBPROG; the PROC step calls the in-file proc node; DD DSNAME gives a `references` edge to the dataset external with the `jcl.dd` facet.
3. CardDemo re-scan (pinned clone 59cc6c2, pilot config): the 55 `.jcl` files enter the graph (`file::` nodes with language `jcl`); report measured counts: job nodes, step nodes, `calls` edges to `ext::jcl:program:*` externals, linker `references` edges to COBOL program nodes, JCL diagnostics (expect 0 new codes; count any `jcl.*` records). Snapshot ID changes vs `ca023efe...` (new analyzer runs) — record the new ID.
4. Hostile input: a `.jcl` file with unterminated quotes/parens, a 1 MB+ file, and lines without `>` terminators of fixed format still scan (file-too-large diagnostic for the big file, no throw, scan exits 0).
5. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green (count grows only). Existing anchors unchanged (deliverable 7).
6. Docs impact: `knowledge/workspace.md` (new analyzer row, CLI pipeline row, Linkers row).

## Scope in

- `src/CodeAtlas.Scanner/RepositoryScanner.cs` (`.jcl` mapping), `src/CodeAtlas.Scanner/RepoConfig.cs` (built-in list)
- `src/CodeAtlas.Analyzers.Jcl/**` (new project: analyzer, parser, texts)
- `src/CodeAtlas.Linkers/JclLinker.cs` (+ `LinkerTexts.cs` only if a text is needed)
- `src/CodeAtlas.Cli/CliApp.cs` (pipeline registration only), `src/CodeAtlas.Cli/CodeAtlas.Cli.csproj` (project reference)
- `CodeAtlas.slnx` (two project entries)
- `fixtures/jcl-basic/**` (new)
- `tests/CodeAtlas.Analyzers.Jcl.Tests/**` (new project), `tests/CodeAtlas.Linkers.Tests/**` (JclLinker tests), `tests/CodeAtlas.Scanner.Tests/ScannerWebLanguageTests.cs` (`.jcl` mapping assert)
- `knowledge/workspace.md`

## Scope out

- Symbolic parameters (`&` substitution, SET statements), IF/ELSE/ENDIF condition evaluation, OVERRIDE, proc expansion into step graphs, SYSIN datasets, GDG relative references
- BMS maps, assembler, DB2 DDL/DCL (other runs)
- Any push; any dependency addition
