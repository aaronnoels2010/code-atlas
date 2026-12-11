# Decisions and open questions

Source: `runs/20261207-architecture-plan/ARCHITECTURE-PLAN.md`, `runs/20261207-phase0-csharp-skeleton/`.

## Decided by the user

- 2026-12-07, ADR-001: core is C# on .NET. Phase 0 starts with C# and detects all C# application kinds (WebForms, ASP.NET Core, WinForms, WPF, MAUI/Xamarin, Functions, Worker, WCF, Blazor, Unity, tests).

- 2026-12-09, frontend analyzer: the user accepts the open defects of runs 20261209-frontend-analyzer and 20261209-frontend-analyzer-fix as known risks and moves on to new features (no third fix run). Known risks: heap exhaustion in the check phase can lose all frontend facts for a scan (M-1); no partial answer at the host kill (D-1); two missing tests for the `hostPid` clauses and the per-import deadline (T-1); UTF-16 BOM files are not decoded; line-terminator rules differ between analyzers. Details: `runs/20261209-frontend-analyzer-fix/REPORT.md`. Revisit before a release.

## Taken by the factory (reversible)

- Phase 0 detects every C# kind but goes deep only on WebForms; deep facets for the other kinds are phase 3.
- Analyzers run in-process in phase 0. Storage is an in-memory index behind `IGraphQuery` (ADR-004 open). The MCP server is hand-rolled; the official C# SDK was not evaluated (ADR-007 open).
- Method IDs carry generic arity and ref/out/in. (Superseded 2026-12-08, run 20261208-phase2-ucg-core: parameter types are now fully qualified, so `A.Foo` and `B.Foo` no longer collide; `csharp.id-collision` stays for real collisions only.)

## Phase 2 core (run 20261208-phase2-ucg-core)

Owner choices (user, 2026-12-08): scope core only (no SCIP import, no incremental scan); fully qualified types in IDs (ADR-002 for C#); linker proof on a new fixture with JavaScript `fetch` calls and ASP.NET routes.

- Schema `ucg/1`: new kinds `endpoint`, `callsite`; new edges `exposes`, `consumes`; namespaced facet keys (`core.`, `dotnet.`, `webforms.`, `http.`, `js.`); `SchemaValidator` codes UCG001 to UCG009; `ucg/0` is not supported (no customer data exists).
- Regression anchor, new: `scan fixtures/csharp-mixed` prints `ffdbc7311e57512702a97bd7d80d4aa1c37967c922586f8ac0e7041e166c4ea4` on runtime 10.0.8. It replaces `84581ae8...368f` (phase 0/1) and the interim `611e05a5...0c58`. Reason: qualified IDs, facet renames, analyzer version 0.2.0, manifest `ucg/1`, config hash, shared external-node helper (two `ext::WebFormsApp.*` nodes now carry the extractor `csharp-roslyn`). `scan fixtures/web-js` prints `38eb9a9eccda302ecdd43685d972bd1e1f3ee518ea59f082b1c4e5eb797e3198`. Both are the same from a copy in another directory.
- Linker rules: one Exact match gives an Exact `consumes` edge; several candidates give Heuristic edges to all; no match or a dynamic URL gives an Unresolved edge to an `ext::http ...` node plus a diagnostic. Only a route parameter `{}` is a wildcard.
- Diff: span-only changes are `moved`. A longer edit moves every later symbol in that file (expected, shown with `--ignore-moves`).
- Scan never aborts on one bad element (fix round 2): `GraphRepair` repairs or drops any element that fails the schema rules, `GraphBuilder.BuildLenient` keeps the first node on a conflict, and the CLI reports every repair as `scan.*` diagnostics plus one stderr line. Tests on both fixtures assert zero repairs, so analyzer defects still fail the build. Calls to members without a node (delegate `Invoke`, record `Equals`, compiler-generated members) go to `ext::<Container>.<Name>` nodes. C# 14 extension members are emitted under their static class. Real C# code (DotNetNuke, MassTransit, Pluto; 2,834 to 5,511 files) scans in 21 to 25 s with zero repairs.
- Deferred from this run: minimal APIs (`MapGet`), `[AcceptVerbs]`, areas and conventional routing, SCIP import, incremental scan and its equality test, storage engine (ADR-004), other linkers (SQL, messaging, COBOL, JCL), a real JavaScript or TypeScript analyzer (regex literals with quotes desync the stub), `window.fetch` and `api.fetch` forms, process isolation (ADR-003); size amplification at the candidate cap (20,000 calls x 16 candidates = 113 MB), regex constraints containing `/`, `[[` escapes, partially parameterised segments (`x-{id}`), `{**rest}`, `this.axios.get` and `$.get`, area tokens, projects without C# sources get no project node (WebForms contains edge is repaired), case-insensitive duplicate file names on macOS, fetch options beyond the 2048-character window.

- Run 20261208-phase2-ucg-core ended BLOCKED (third quality review). F1 CLOSED 2026-12-09 by run 20261209-fix-linker-node-conflict: `LinkerRunner.Run` now uses `BuildLenient`, returns `(Graph, ConflictedIds)`, the first producer wins and `scan` reports `scan.node-conflict` and exits 0 (910 tests; anchors unchanged; follow-ups: `GraphBuilder` keeps two fields for one fact, `CliHarness` has no pipeline overload). Nits N1 to N5 stay open. Original text of F1 (important, reproduced): `LinkerRunner.Run` (`src/CodeAtlas.Core/Linking.cs:23`) uses strict `Build()`. A linker and an analyzer that make the same `ext::` Id with different content abort the scan (exit 1). Fix: `BuildLenient` in `LinkerRunner`, report as `scan.node-conflict`, add the aspx `Inherits="http GET /api/x"` plus JS `fetch('/api/x')` repro test. Nits N1 to N5 are in the run REPORT.md. Test total: 842.

## Phase 1 hardening (run 20261208-phase1-hardening) - ended BLOCKED

Outcome: crashes closed, time guarantee not. Third quality review blocked on one proven defect (see "Open, blocking" below). Not committed.

Closed, each with a red-then-green test and an experiment through the real CLI:

1. `.cs` stack overflow: 2 MiB file cap, bracket pre-check (cap 1000) that also scans interpolation holes as code, hole length cap 10,000, generic-looking counter, post-parse syntax-depth cap 5000, parse and bind on a 256 MiB worker thread, `InsufficientExecutionStackException` caught. 50,000 nested parentheses, the 2,000,030-byte interpolation-hole file and 50,000-deep shapes end in 0.2 s with `csharp.source-too-deep`.
2. csproj and packages.config: 1 MiB cap, `MaxCharactersInDocument`, streaming depth pre-pass (cap 100). A 140,000-deep file under the size cap ends in 0.1 s (SCAN001/SCAN002). A packages.config breach keeps the csproj-derived kind (the csproj is valid).
3. `.gitignore`: first 1000 rules only, SCAN010. 25,000 rules and 3,000 files ends in 1.1 s.
4. `IAnalyzer.Analyze(order, ct = default)`: cancellation between projects, files and members; a cancelled scan exits 130 within 0.3 s.

5. Round 2 and 3 defences (`RoslynGuard`, `ParseGate`, `GuardLimits`): context-free backstop (naive depth > 4000, `name<` count > 4000, run of one bracket > 4000, > 5000 `#if/#elif/#else/#endif`); raw-string line cap 5000; base list cap 1000; > 5000 invocations per statement or member gives `csharp.source-too-complex`; per-file parse budget 10 s with watchdog and 8-worker abandon cap (`csharp.parse-timeout`, `csharp.parse-skipped`); per-project bind budget 60 s (`csharp.bind-timeout`); `concurrentBuild: false`. A sweep of 1,152 generated hostile combinations all exit 0 (slowest 130 ms).

Accepted false positives (files dropped with a diagnostic): more than 4,000 net unclosed brackets in strings or comments; more than 4,000 `name<` openers with no separator; a run of more than 4,000 identical bracket characters even in a string; more than 5,000 text occurrences of `#if/#elif/#else/#endif`; a raw string over 5,000 lines; a base list over 1,000 types.

CLOSED 2026-12-08 by ADR-003 (run 20261208-phase2b-process-isolation): the hang now ends with `isolation.worker-timeout` at the deadline. Original text: a bind call that never checks the token is not stopped by the 60 s bind budget. `class A{ void M(){ var y=a` + `<b>a`x100000 + `<b>(c);}}` (400 KB) runs over 100 s (reviewer 222 s) and writes no snapshot; x50000 takes 59.5 s; 60,000 local functions end at 116 s. WebForms code-behind has the same weakness. Fix: bind in a child process with a hard kill (ADR-003), or an abandonable bind worker plus `ScanOptions.Deadline`. Repro generator: scratchpad `g/gen.py uparam 100000`.

Nits from review 3 (deferred): 1.5 MB of nested `///` tags costs 9 s and 1.19 GB (consider `DocumentationMode.None`); a bind cut at its budget makes the snapshot ID machine-dependent; SIGINT during an uninterruptible bind and cancellation racing the budget are untested; the backstop drops odd text-heavy files.

Regression anchor: `scan fixtures/csharp-mixed` prints `84581ae8537aadc9f76befe69b4b7cd5e88a034cdc6a0c556c6b7eafa7bc368f` on .NET runtime 10.0.8 (the analyzer version string includes the runtime). Analyzer versions were not bumped, so hostile inputs give new diagnostics under the same version string.

Still open from the phase 1 quality review (nits, proven, deferred):

- Cost at the nesting cap: a 2 MB file with 990 nested parentheses per method took 30 s; consider cap 200-300 or a default scan deadline (`ScanOptions.Deadline` not added).
- No cumulative source or memory budget: 200 files of 1.6 MB used 12.3 GB RSS.
- 1000 expensive `.gitignore` rules against 100,000 files took 31 s and 1.1 GB; nested `.gitignore` files untested. The match-timeout diagnostic is untested.
- A worker abandoned after the 5 s cancel grace keeps running; its memory is untested.
- Roslyn loses a class silently on very deep right-nested shapes that stay under the caps (500,000 nested lambdas, no diagnostic).
- Process isolation of analyzers (ADR-003) is the only complete defence against a Roslyn crash or hang. Both reviewers and the implementer say in-process hardening cannot give a never-crash, never-hang guarantee.

## ADR-003 process isolation (run 20261208-phase2b-process-isolation)

Owner choice (user, 2026-12-08): "Move on to process isolation". Taken by the factory (reversible): the points below. Status: built and verified on macOS; not committed.

- One worker process per analyzer per scan. Reason: C# project names and IDs depend on the whole work order, so a split by project would change IDs. A killed worker loses that analyzer's output for this scan.
- The worker is the CLI executable itself with the hidden arguments `__worker <analyzerId>` (`dotnet <entry dll>` when the host is `dotnet`). Transport: WorkOrder as one JSON document on stdin; the answer as canonical JSONL on stdout plus a final `{"done":true,...}` count line. Stderr: capped tail kept for the diagnostic.
- Failure modes and diagnostics (extractor `isolation`, scan still exits 0): `isolation.worker-timeout` (deadline, default 300 s per worker run), `isolation.worker-crashed` (non-zero exit or signal), `isolation.worker-protocol` (garbage, truncated, count mismatch or over 512 MiB), `isolation.worker-memory` (RSS over 4 GiB, polled every 250 ms). Kill is the whole process tree.
- Cancel (Ctrl+C, SIGTERM) kills the tree: exit 130 for Ctrl+C, 143 for SIGTERM. If the host dies by SIGKILL, `HostWatcher` in the worker polls the host pid and parent pid every 500 ms and exits (code 5). Proven by experiment: 0 workers left after 2 s.
- Default is isolated. `--in-process` keeps the old path. Analyzer versions and snapshot input keys did not change: anchors `ffdbc731...4ea4` (csharp-mixed) and `38eb9a9e...3198` (web-js) are equal in both modes (orchestrator ran).
- Evidence: 905 tests pass, 0 warnings. The 400 KB hang repro with `--deadline 5` ends in 5.28 s, exit 0, one `isolation.worker-timeout`, no orphan (orchestrator ran, in a project with a `.csproj`; without a project the C# analyzer does not run).
- Follow-ups, not done (all read-only findings except where noted):
  - Linux (important, unproven): `HostWatcher.cs:32` compares host `StartTime` ticks exactly between two processes; on Linux they may differ, and every worker would exit 5. Fix: tolerance of about 2 s. Run on Linux before any Linux claim.
  - `HostWatcher`: `getppid` through `DllImport("libc")` can throw on musl; `Process.StartTime` can throw `Win32Exception` on the watcher thread (unhandled). Wrap the `Watch` body. `ExitHostGone` can be internal.
  - A grandchild of a worker has no watcher and survives a worker exit 5 (only the test helper has one). The memory cap counts the worker pid, not its children. A grandchild that holds stdout open can lose a valid answer (F2). `ProcessAnalyzer` task lambdas use `process.StandardOutput` after a possible dispose.
  - No partial results from a killed worker (progress protocol, retry without the hanging project). `WireJson` copies `Canonical` (a byte-equality test guards drift). Stderr tail is capped in chars, not bytes.
  - Sandboxing (file system, network), pooled workers, Windows: not in scope.

## Repo config `.codeatlas.json` (run 20261209-repo-config)

Owner choice (user, 2026-12-09): start with a repository config as the first step to open the scan for new languages and repo tweaks. Taken by the factory (reversible): the points below. Status: built and verified on macOS; not committed.

- File in the repo root only, optional, JSON (System.Text.Json). Keys: `ignore` (rules with the root `.gitignore` basics semantics, shared cap of 1,000 rules) and `languages` (extension to language name). Limits: 64 KiB, 200 ignore entries, 100 languages, depth 8.
- Strict on purpose: unknown or duplicate keys, wrong types and invalid Unicode are errors (CFG001 not a regular file or unreadable, CFG002 too large, CFG003 not valid JSON, CFG004 unknown key, CFG005 bad `ignore`, CFG006 bad `languages`). `scan` exits 2 and writes nothing. Reason: a silent ignore would hide files the user wanted ignored.
- `languages` only extends: a built-in extension (.cs .js .mjs .ts .tsx .aspx .ascx .master .asax .svc .razor .cshtml .xaml .csproj) or a built-in language name as a value is CFG006. Reason: remapping would feed foreign files to a deep analyzer. A UTF-8 BOM is accepted.
- Snapshot: no file, `{}` or empty sections give the old options text and the same snapshot ID (anchors unchanged). Otherwise the options text gets `;config=<canonical JSON>`; sorting and deduplication make the ID independent of formatting and order.
- Isolation needs no config: the WorkOrder already carries each file's language.
- Proven: 1,008 tests; anchors; real CLI on the hostile files (lone surrogate escape found by review, fixed).
- Follow-ups, not done: no analyzer reads `.java` yet (`.vue` is read by `frontend-ts` since run 20261209-frontend-analyzer, but that run is blocked), so `languages` only labels files; an analyzer registry and an analyzer list in the config (open question for the owner); the cap and rule-timeout texts of the root `.gitignore` are unchanged, and a regex timeout on a config rule still says `.gitignore`; rule `/` passes CFG005 and does nothing; config in sub-directories, negation and a flag for the config path are out of scope.

## COBOL analyzer `cobol` (run 20261209-cobol-analyzer, phase 6 first slice)

Status: ended BLOCKED on 2026-12-10 after the third failed review round (open defect F1, see "Review round 3" below; later PARTLY fixed by run 20261210-cobol-name-fix, see its section). Built and verified on macOS. After fix round 3 (2026-12-10 09:10): `dotnet test CodeAtlas.slnx` 2,104 tests, 0 failed (Cobol 606, Cli 211, Mcp 31, Linkers 23, Core 210, Web 185, Frontend 166, Scanner 325, Isolation 55, CSharp 287). cobol-ibm gives 73 nodes, 86 edges, 1 diagnostic, ID `959d10a4b78d...`; cobol-free 23 / 25 / 0, ID `071fb793e144...`; anchors csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87` unchanged. Review rounds 1 and 2 failed and round 3 failed on the spec review (see below). Not committed. User guide: `cobol-dialects.md`. Run record: `runs/20261209-cobol-analyzer/RUN.md`.

Chosen by the user (2026-12-09):

- Parser: own tolerant C# parser with the dialect as data. Reason (brief): ADR-001 keeps the core in C#, no JVM and no new package; the parser reads profile fields only and never branches on a dialect name, so a repo changes the dialect without a code change.
- Test source: generic IBM Enterprise COBOL fixtures plus a free-format fixture that proves the dialect switch. Goal: "every repo can change it because of dialect".

Taken by the factory (reversible):

- Generic analyzer settings: `.codeatlas.json` key `analyzers.<analyzerId>` (CFG007 shape, CFG008 analyzer rejected its settings, both exit 2). An analyzer implements `IConfigurableAnalyzer` (`SettingsKey`, `CheckSettings`) and gets only its own canonical JSON in `WorkOrder.Settings`. No section or an empty `analyzers` keeps all snapshot IDs (anchors unchanged). An id with no analyzer gives the diagnostic `scan.config-unknown-analyzer`, not an error, because one config may serve several tool versions. The worker protocol version was not bumped (`settings` is absent when empty).
- `GlobMatcher` moved from the Scanner (`GitIgnore`, internal) into Core (public), run slice P2g. Reason: the COBOL project may reference Core only, and `overrides` must use the same matcher as the ignore rules. Rejected: a Scanner reference; a second matcher that can drift. Behavior unchanged (59 parity cases taken from the old code).
- Known old glob defects kept, not fixed: `**/x` does not match a root-level `x`, and `a/**/b` does not match `a/b`. In `analyzers.cobol.overrides` write `legacy/**`, not `**/legacy/**`.
- Built-in COBOL extensions `.cbl .cob .cobol .cpy .copy .pco` map to language `cobol`. Profiles `ibm-enterprise` (default), `gnucobol`, `microfocus` are data tables with five extra data-only fields (`TieFormat`, `HonorFormatDirective`, `IgnoreSetDirectives`, `BaseReservedWords`, `SystemIncludes`). Some profile values (`gnucobol` and `microfocus` copybook extensions and `execBlocks`) were chosen by the factory, not taken from vendor documents.
- `SystemIncludes` (fix round): dialect as data. The system includes `SQLCA` and `SQLDA` are rarely in a repo, so a missing member of that name gives no `cobol.copy-missing` and no edge; a member that is in the repo gives the edge. The default is the same in all three profiles; a repo cannot change it (not a JSON key).
- Hostile-input rules of the frontend run apply: one sanitizer, each phase in its own try/catch, budgets give a partial answer plus one diagnostic.
- ADR candidate (not approved, no number yet): COBOL approach (own tolerant parser, dialect as data) and generic `analyzers.<id>` config. The owner assigns the number.

Open, from this run:

- No real customer COBOL was scanned; parse depth beyond the fixtures and the unit tests (Cobol 597 at the time of the fix round) is unproven. The fixtures were never compiled (no `cobc`).
- Not built (scope out): JCL, PL/I, BMS maps, assembler, DB2 catalog, MOVE and data-flow edges, OO COBOL, report writer, nested programs beyond one level, `COPY ... REPLACING` beyond simple pseudo-text.
- More dialect data (other vendors, more reserved words such as `GENERATE` and `TERMINATE`, more `execBlocks`).
- A span across a COPY boundary holds one path.
- Review round 1 (2026-12-09, three fresh reviewers; review failure 1; a third failure blocks the run): found `extensions` without effect through the CLI when the repo had no built-in COBOL file, nested `COPY ... REPLACING` growth that killed the worker (heap, 4x per level), a quadratic COPY scan on one long line, `copy-too-deep` per site, a double `cobol.literal-unterminated`, inline `PERFORM` and level 88 after 77 mis-read, `SQLCA` and `SQLDA` reported missing, `overrides` globs for folders that never matched, EXEC SQL outside the PROCEDURE DIVISION without facts, `FROM` in `TRIM(...)` read as a table, bidi controls not sanitized, a swallowed glob timeout, and doc errors.
- Fix round (slices FA, FB, FC): fixed all of those. One growth cap per line for the whole REPLACING chain, a per-root bound of 16 Mi expanded characters, one `copy-too-deep` and one growth `replacing-skipped` per root file, a linear COPY scan, `CanAnalyze` on the order with the settings, the glob-timeout reported as `cobol.element-dropped` naming `overrides[i]`. The B1 repro went from 18 s, 4.38 GB and a killed worker to about 1 s and a partial answer (`runs/20261209-cobol-analyzer/RUN.md` rows FA to FC).
- Kept as known risks (cobol-dialects.md, Known limitations): statements under a SECTION header belong to the program; a fixed file with letters in columns 1-6 is read as free; a wrong explicit `sourceFormat` degrades silently (under `fixed` on the free fixture INVOICE and TAXCALC lose their program nodes without a diagnostic); peak process memory can pass the 1.5 GiB heap budget (the worker cap is 4 GiB); at the 120 s wall-clock budget the partial answer and the snapshot ID depend on machine speed; missing reserved words; one path per span across a COPY; a zero-width span for a whole-token REPLACING.
- Review round 2 (2026-12-09 15:00 to 15:56; review failure 2): spec and quality ship with notes; security BLOCK: quadratic `REPLACING` cost on one long copybook line (BLOCK-1) and an uncached `CobolSettings.Resolve` (BLOCK-2). Fix round 3 (slices FD, FE): a match-count bound and a resource check in the match loop; two caches in `Resolve` (100,000 entries each, one lock); the dead `NotFromKeywords` guard removed. Repros: 16.4 s to 0.48 s and 9.9 s to 1.55 s through the real CLI.
- Review round 3 (2026-12-10; review failure 3, so the run ended BLOCKED): quality and security ship with notes; spec BLOCK F1: a name with a control character, U+2028, U+2029, a lone surrogate, or a very long name is cut or dropped with no `cobol.element-dropped` diagnostic (brief exit test 3 and contract section 6 say a diagnostic). Example: `PROGRAM-ID. PRO<U+0001>GRAM.` gives program `PRO`. Cause: `Syntax/CobolScanner.cs:88` (`IsWordChar`) cuts the word before the sanitizer in `Support/CobolText.cs` sees it. The E2E test `CobolE2EHostileSourceTests.cs:42, 70-71` asserts only the program node (F2). Not fixed: the run rules end a run at the third failed gate. The owner decides on a fix run. Other findings of round 3 are in `cobol-dialects.md`, Known limitations.
- Fixture README edit (`fixtures/cobol-free/README.md`, alternate B, one sentence): under B `INVOICE.cbl` is not parsed as a program, so the call from `legacy/OLDREP.cbl` to INVOICE is Unresolved (`ext::cobol:program:INVOICE`). A scan checked this (run P2e) and the sentence was changed to match. The README, not the brief, is the truth for the alternates (contract section 8); the brief exit test 2 was corrected the same way.

## COBOL name fix (run 20261210-cobol-name-fix, F1 and F2 of the COBOL run) - ended BLOCKED

Status: ended BLOCKED on 2026-12-10 after the third failed second-opinion round (spec BLOCK B1: EXEC SQL and EXEC CICS names). Level L1, nothing committed. User brief: "Fix F1 and F2 only". Evidence at the end: build 0 warnings; `dotnet test CodeAtlas.slnx` 2,167 pass, 0 fail (Cobol 674); fixtures `cobol-ibm` 73/86/1 and `cobol-free` 23/25/0 and the anchors csharp-mixed, web-js, vue-ts unchanged, isolated and in-process. The earlier total 2,104 was a miscount (its own list sums to 2,099).
- Fixed: the word scanner keeps the whole name for strays (control characters, bidi, lone surrogate, U+FFFD) at any position and for SOFT characters between two name characters; `CobolText.Id(text, out cut)` gives an exact cut flag; one `cobol.element-dropped` for a name over 512 or an id cut at the cap (node kept). F2: the E2E test asserts the cleaned names and ids, the absence of the cut names and the diagnostic. A run of 200,000 U+2028 scans in 0.37 s (first version: 69 s CPU for 0.4 MB).
- Decision C1 (orchestrator, recorded in the brief; the two reviewers contradicted each other): SOFT = U+0085, U+2028, U+2029, U+000B, U+000C. At a word EDGE a SOFT run stays white space, because gluing it turned `END-EXEC<FF>.` into one word (EXEC block never closed). This narrows brief exit test 1 for these characters at a name edge. Decision C2: `CobolIds.cs` in scope; `Source/SourceFormatter.cs` out of scope.
- OPEN, needs the owner: B1, EXEC SQL and CICS names are read by `Syntax/ExecFacts.cs` with its own word rule (a stray cuts the name, no diagnostic); the fix needs that file (outside the brief). Also open: over-long EXTERNAL names merge into one span-less diagnostic; strays glued to keywords (`END-EXEC<U+0001>.`); more silent cuts (COPY names at a mid SOFT, symbols such as U+00A9). All listed in `cobol-dialects.md`, Known limitations. Run record: `runs/20261210-cobol-name-fix/`.

## COBOL EXEC names fix B1 (run 20261211-cobol-exec-names-fix) - done

Status: done on 2026-12-11. Owner decisions that day: first commit of the whole tree (`c67c602`), then this run. Level L1 with local commits. Evidence: build 0 warnings; `dotnet test CodeAtlas.slnx` 2,176 pass, 0 fail (Cobol 683: +6 initial cases, +3 fix-round-1 cases); CLI repro gives `ext::sql:table:TAB<U+FFFD>LE~8d89ba23` and `ext::cobol:program:PRO<U+FFFD>GRAM~fe07ea10`; fixtures and anchors unchanged isolated and in-process. Run record: `runs/20261211-cobol-exec-names-fix/`.
- Fixed: `ExecFacts.Lex` uses the main-scanner word rule (clarification C1): a hard stray is part of an EXEC name at start, middle and end; a SOFT run between two name characters is part of the name; a SOFT run at the edge is white space (`END-EXEC<FF>.` still closes). `CobolScanner.IsSoft`/`IsStray` are internal and shared, no behavior change there. `ReadTable` accepts a hard stray as first character. A run of 200,000 SOFT characters inside an EXEC name is linear and cut at the 512 cap with one `cobol.element-dropped`.
- Reviews: spec and quality both ship-with-notes (shared Important: the ReadTable gate had no SQL test). Fix round 1 added the SQL start-stray and end-stray tests plus one Known-limitations bullet; a mutation proof (gate removed => test fails, `evidence/mutation-gate.txt`) and a fresh confirmation review (pass) close the gate.
- Open (accepted risks, unchanged): over-long EXTERNAL names merge into one span-less diagnostic; a SOFT run or stray glued to an EXEC keyword loses EXEC facts; a lone stray token after FROM invents a one-character table; other silent cuts (valid surrogate pair, U+00A0 and similar symbols) stay. Details: `cobol-dialects.md`, Known limitations.

## Pilot on CardDemo (run 20261211-carddemo-pilot) - done

Status: done on 2026-12-11. Owner decision that day: run the pilot as a factory run. Corpus: AWS CardDemo (`aws-samples/aws-mainframe-modernization-carddemo`, Apache 2.0) at pinned commit `59cc6c2...`; 106 COBOL/copybook files, ~40,825 lines, three application variants (VSAM base, DB2, IMS+DB2+MQ); pilot config adds three `cpy` folders to `copybookPaths`. No CodeAtlas code changed in this run; findings are candidates for follow-up runs. Level L1, run records committed with this section.
- Scans (deterministic, isolated = in-process ID): default 330 files, 4,477 nodes, 6,125 edges, 201 diagnostics (`7b0b7312...`, 0.94 s); pilot config 8,099 nodes, 10,090 edges, 89 diagnostics (`af296024...`, 1.13 s). `dotnet test` unchanged (2,176 pass).
- Manual sample (batch CBACT01C, CICS COACTUPC, DB2 variant COBTUPDT): batch matches completely; DB2 program matches paragraphs/PERFORM/SQL tables (3/3); CICS program matches paragraphs (85/85 in-file) and COPY resolution except the buckets below. 18 classified mismatches: 7 analyzer defect, 6 counting approximation (PERFORM THRU range expansion, by design, endpoints match), 2 config, 3 system member.
- F1 (important defect, candidate fix run): `EXEC CICS READ/WRITE/REWRITE/DELETE` with `FILE(...)`/`DATASET(...)` on a data item gives no edge and no diagnostic (36 occurrences in the clone; only 2 `cobol.cics` edges exist in the whole graph). Cause: `ExecFacts.Cics` returns a Word-operand fact only for kind `program` (`Syntax/ExecFacts.cs:185`); candidate: dynamic external fact for variable FILE/QUEUE operands.
- F2 (noise): 62 of 89 diagnostics are system copybooks `DFHAID`/`DFHBMSCA` (CICS) and `CMQ*` (MQ); the profile system-include data holds `SQLCA`/`SQLDA` only. Candidate: extend system includes per profile.
- F3 (config lesson): 21 generated BMS copybooks live in `cpy-bms/` folders and need a `copybookPaths` entry per repo. F4: 5 `EXEC SQL INCLUDE` diagnostics for DB2 DCLGEN `.dcl` members, with diagnostic text that says `COPY member`. F5 (coverage): 55 JCL and 21 BMS source files stay unread (no JCL/BMS analyzer yet); 106 of 330 files are read, reconciled exactly.
- Review: fresh reviewer re-derived every count (pass; two citation corrections applied in RUN.md). Run record: `runs/20261211-carddemo-pilot/`.

## React and Angular support (run 20261211-react-angular-support) - done

Status: done on 2026-12-11. Owner request that day: "do react and angular now so I can test it as fast as possible" (minimum viable framework facts). Level L1, local commit with this change. Evidence: build 0 warnings; `dotnet test CodeAtlas.slnx` 2,182 pass, 0 fail; node tests 166 pass. Fixture scans (isolated = in-process): `fixtures/react-tsx` `ac836058...` (9 nodes, 10 edges, 0 diagnostics), `fixtures/angular-ts` `fd083fbb...` (10 nodes, 13 edges, 0 diagnostics); `vue-ts` anchor `53d002be...7c87` unchanged. No analyzer version bump.
- React: `.jsx` is a built-in extension (language `typescript`); JSX component usages (capitalized or member tags) in `.tsx`/`.jsx` give `calls` edges with facet `react.jsx=true` to the resolved component declaration (checker-based, so imports and local components resolve; unresolved/DOM tags give no edge).
- Angular: `.html` is a built-in extension (language `angular-template`, claimed only when the same scan holds a TypeScript or Vue file). `@Component` classes get facets `angular.component`, `angular.selector`, `angular.standalone`; `templateUrl` gives a `depends_on` edge to the template file (missing: `frontend.angular-template-missing`); inline templates parse with the same linear template scanner. Standalone `imports` entries that resolve (named, aliased or default) to component classes give `references` edges (`angular.imports=true`); template custom tags matched by selector give `references` edges (exact, or heuristic with `angular.candidates`); event bindings `(event)="method()"` give `calls` edges (`angular.event=<event>`). Templates are parsed by a linear hand scanner (round-1 fix after a quality BLOCK on a quadratic regex; hostile 450 KB template scans in well under a second).
- Reviews: spec ship-with-notes; quality BLOCK round 1 (quadratic template regex, deadline ignored for templates, imports edges ignoring the imported name) fixed in round 1; confirmation BLOCK round 2 (default imports never matched) fixed in round 2; second confirmation PASS (probes for all three default-export forms, non-component default gives no edge).
- Open (accepted, out of scope): Angular routing, NgModules beyond standalone imports, template property/interpolation edges; React hooks semantics; `.js` JSX; the older frontend risks (heap exhaustion loses all frontend facts, no partial answer at host kill) stay open. Run record: `runs/20261211-react-angular-support/`.

## MCP tool pack (run 20261211-mcp-tool-pack) - done

Status: done on 2026-12-11. Owner instruction that day: "ok start now" (first item of the proposed resolution order). Level L1, local commit with this change. Evidence: build 0 warnings; `dotnet test CodeAtlas.slnx` 2,193 pass, 0 fail (Mcp 42); hand MCP calls on a web-js snapshot verify all four new tools. Server version `0.2.0`; snapshot IDs unaffected (no analyzer change).
- Tools: the five query tools from before, plus `impact_analysis` (transitive BFS over `calls`, direction/depth/paging, visited cap 5,000 with `total: null` when capped), `get_dependencies` (transitive BFS over one named edge kind, default `depends_on`), `list_diagnostics` (code filter, deterministic order, paging), `diff_snapshots` (served snapshot as before vs a second snapshot directory; per-category counts plus one paged combined item list; `ignoreMoves` drops moved entries). List tools page with `limit` 1..200 (default 50) and `offset` 0..100000; results carry `count`, `total` (null when a probe or the traversal cap cut the result), `offset`, `truncated`.
- Reviews: spec ship-with-notes (all exit tests pass); quality ship-with-notes with Medium M1 (capped traversal reported the capped count as `total`) — fixed in round 1 with a committed cap test (6,000 callers), the offset bound stated in tool text, and `SnapshotDiff.Compare` moved inside the diff try block; fresh confirmation PASS.
- Accepted risks (recorded): `diff_snapshots` reloads and re-compares the full other snapshot per call (local stdio tool; watch at larger snapshot sizes); malformed numeric argument types fall back to defaults silently; `visited` counts hits excluding the start node; search `total` is known only on the last page.
- Run record: `runs/20261211-mcp-tool-pack/`.

## CardDemo pilot fixes F1+F2 (run 20261211-carddemo-pilot-fixes) - done

Status: done on 2026-12-11. Owner instruction that day: "do 1 and 4 now" (item 1 = pilot fixes; item 4 = JCL analyzer as the following run). Level L1, local commit with this change. Evidence: build 0 warnings; `dotnet test CodeAtlas.slnx` 2,214 pass, 0 fail (Cobol 704). CardDemo re-scan on the pinned clone: snapshot `ca023efe...`, diagnostics 89 -> 27 (copy-missing 88 -> 26), `cobol.cics` edges 2 -> 38. Fixture anchors unchanged.
- F1 fixed: a Word operand in `ExecFacts.Cics` now returns a fact for every CICS kind. Literal operands keep Exact confidence and the verb facet only. Variable FILE/QUEUE/TRANSID operands give a `references` edge with facets `cobol.cics=<verb>` + `cobol.cics.dynamic=true` and confidence Unresolved (the variable name is a data item, not the file value). PROGRAM dynamic behavior is unchanged.
- F2 fixed: profile data carries `SystemIncludePrefixes`: `DFH` and `CMQ` for `ibm-enterprise` and `microfocus` (the CICS-parsing profiles); `gnucobol` carries none, so a missing `DFH*` member there stays a real diagnostic (pinned by test). `SQLCA`/`SQLDA` remain exact system includes in all profiles. A member present in the repo still resolves first, in both the COPY and the EXEC SQL INCLUDE paths. Empty prefixes match nothing (guard + test).
- Reviews: spec ship-with-notes (all 7 exit tests pass; gnucobol choice judged defensible); quality ship-with-notes (test gaps: browse verbs, DATASET/QNAME variables, lowercase copy, empty prefix) — all closed in fix round 1 (+5 tests, 1 red guard case).
- Open from the pilot, unchanged: F3 (cpy-bms config lesson), F4 (.dcl handling + diagnostic wording), F5 (JCL/BMS coverage — JCL is the next run). Run record: `runs/20261211-carddemo-pilot-fixes/`.

## Frontend analyzer `frontend-ts` (run 20261209-frontend-analyzer) - ended BLOCKED

- Chosen by the user: Node plus the TypeScript compiler API (not tree-sitter, not a C# parser). Reason: real module resolution, types and `.vue` through `@vue/compiler-sfc`. Pinned: `typescript@5.9.3`, `@vue/compiler-sfc@3.5.47` (TypeScript 7 has no JS API). Candidate ADR-010; not approved.
- Design: C# `FrontendAnalyzer` starts `node analyze.mjs` (worker thread, JSON protocol 1 on stdin and stdout). Hermetic: only repo files in the request; `paths` and `baseUrl` only from the root tsconfig or jsconfig; the toolchain never comes from the scanned repo (`CODEATLAS_NODE_MODULES`, absolute `CODEATLAS_NODE`, rooted PATH entries only).
- IDs: `file::<path>`, `vue::<path>`, `ts::<path>#<qualified>`, `ext::npm:<pkg>`, `ext::module:<spec>`, `callsite::<path>#<line>:<col>`. Dirty or long ids get `~<8 hex of SHA-256>`. `CanonicalOptions` and the schema are unchanged.
- Lesson: repo text must never make the whole answer unusable. Fixing it field by field failed three times; use one well-formed point in Node and drop single elements in C#.
- State after fix run 20261209-frontend-analyzer-fix: 1,215 tests pass; anchors unchanged; run ended BLOCKED again. Fixed: surrogates at one output point, deep files, `export default` ids, decorators, 8 MiB source cap, `hostPid` rule, host kill timer, phases with `frontend.phase-failed`, tsconfig caps, BOM, 256 MB worker stack. Open: heap exhaustion in the check phase (one 830 KB file loses all facts), no partial answer at the host kill, two missing tests. See `runs/20261209-frontend-analyzer-fix/REPORT.md`.
- Lesson 2: a resource limit the worker cannot catch (heap, one slow item) loses the whole answer because Node posts it once at the end; plan a partial answer, not only exception handling.
- Correction: `.vue`, `.mts` and `.cts` are now built-in extensions (`languages` cannot remap them; CFG006).

## Deferred (nits and recall)

- `.gitignore` semantics: `a/**/b`, `[abc]`, negation. Invalid patterns become literals silently.
- libc `open` fallback path: no O_NOFOLLOW when `open` returns -1; one leaked thread per FIFO on the fallback path; Windows branch has no regular-file check. Linux, musl and Windows were not run.
- GitIgnore match-timeout diagnostic has no test.
- WebForms handlers with `System.Web` event args are Unresolved (low recall) until phase 3 binds references; the second per-project compilation costs time on large projects.
- Manifest: `commit` is not bound to the snapshot ID; schema is still `ucg/0` although `diagnosticCount` was added.
- MCP: BOM on first line gives -32700. Kind signals: Designer files, xaml, `System.Web`, controllers. Resolver does not narrow overloads by a typed parameter list.

## Open (owner needed)

- ADR-002 to ADR-009 as in the plan. Does the first B2B customer need on-premises use? Which customer COBOL dialects and real code come first (the generic fixtures exist)? JCL next? Is the engine open source? May code go to an external model?
- Facts to re-check before a decision: CodeQL 2020 terms, Che4z dialect coverage and licence, scip-dotnet status, Semgrep rules licence date, ProLeap and tree-sitter-cobol LICENSE files.
