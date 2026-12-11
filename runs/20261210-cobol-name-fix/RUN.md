# Run: cobol-name-fix

Phase:   BLOCKED 2026-12-10 ~17:00 after the third failed second-opinion round (spec BLOCK B1: EXEC SQL and EXEC CICS names, `Syntax/ExecFacts.cs`, outside the brief scope). See REPORT.md.
Level:   L1
Started: 2026-12-10
Basis:   runs/20261209-cobol-analyzer/REPORT.md (BLOCKED on F1). New run, new gate counters.

## Slices
| id | group | work | writer paths | status | evidence |
| --- | --- | --- | --- | --- | --- |
| W1 | 1 | F1 + F2: scanner collects the whole name; sanitize; one capped `cobol.element-dropped`; unit and E2E tests (sonnet/medium) | src/CodeAtlas.Analyzers.Cobol/Syntax/**, Support/CobolText.cs, tests/CodeAtlas.Analyzers.Cobol.Tests/**, tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs | done | Agent (sonnet/medium): word rule = a character that `CobolText` replaces (C0 except tab/CR/LF, 0x7F-0x9F, bidi, lone surrogate) and U+FFFD stay in the word; U+0085/2028/2029 stay only between word characters. Diagnostic `cobol.element-dropped` in `CobolEmitter.AddNode` when `Clean(name).Length > 512` or `id.Length >= 2048`; message names the caps, no name, no path. Cleaned-only names give no diagnostic (A2). A 3,000-character program name gives 2 diagnostics (program and its paragraph). Red: unit 9 of 11 failed before the fix; E2E failed with the fix reverted (asserts on `CTL`, `BAD`, `SEP`, long-name count 0). Lone-surrogate unit test has no recorded red run. Docs: `knowledge/cobol-dialects.md:178`. Orchestrator re-run: see Evidence. |

## Gates
| gate | status | evidence |
| --- | --- | --- |
| plan | pass | BRIEF.md has an exit test; one writer slice; no path overlap |
| protection | pass | no protected path touched; only paths of the brief scope (reviewers confirm) |
| evidence | pass | see Evidence: red then green, build, suite 2,110, real CLI repro, fixtures and anchors unchanged |
| second-opinion | FAIL | 3 rounds: round 1 quality BLOCK + spec BLOCK; round 2 spec BLOCK + quality important regression; round 3 spec BLOCK B1 (EXEC names). Quality round 3: no BLOCK, 3 important. Retries exhausted. |
| report | pass | REPORT.md written; knowledge curated (cobol-dialects.md, decisions.md, adoption.md); journal lines: decisions.md +1 section, cobol-dialects.md Known limitations +6 bullets and F1 status reworded |

## Assumptions
- A1: no `scripts/` in the repo; trace tool is `/Users/aaron.noels/DEV/an-software-factory/scripts/trace.mjs`. No `check-run.mjs` exists; gates are checked by hand.
- A2: "cleaned" names (bad char to U+FFFD plus hash suffix) are allowed by CONTRACT section 6; the diagnostic is required when a name is cut, dropped or over the caps. The writer decides whether a pure clean also gives a diagnostic, and records the choice.

## Evidence (orchestrator, 2026-12-10 15:5x, own commands)
- `dotnet build CodeAtlas.slnx --no-incremental`: 0 warnings, 0 errors (trace/evidence/run-3.txt for the wrapper run of the test suite).
- `dotnet test CodeAtlas.slnx`: 2,110 pass, 0 fail (Cobol 617, Cli 211, Mcp 31, Linkers 23, Core 210, Web 185, Frontend 166, Scanner 325, Isolation 55, CSharp 287). Only Cobol changed (606 to 617, +11 unit cases). The earlier total 2,104 was a miscount: its own per-project list sums to 2,099 (record corrected in the report).
- Real CLI repro of F1 (fixed format, `PROGRAM-ID. PRO<U+0001>GRAM.`, paragraph `MAIN<U+001B>PARA`): nodes `cobol::p.cbl#PRO\uFFFDGRAM~fe07ea10` and `.../P:MAIN\uFFFDPARA~c5da4e6a`; isolated ID equals `--in-process` ID (`514fe444...`). 3,000-character paragraph name in a free-format file: 1 `cobol.element-dropped`, message holds no name.
- Fixtures through the CLI, isolated and `--in-process`: cobol-ibm 73/86/1 `959d10a4...`, cobol-free 23/25/0 `071fb793...`, csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`: all unchanged. vue-ts first gave `09ce5b79...` with `frontend.toolchain-missing`: my `--no-incremental` rebuild removed `src/CodeAtlas.Cli/bin/Debug/net10.0/node/node_modules` (environment, not code). With `CODEATLAS_NODE_MODULES` set to the source toolchain it gives `53d002be...7c87` in both modes (99 nodes, 136 edges, 10 diagnostics).
- Leftover processes: only the IDE servers and MSBuild node-reuse workers; no CodeAtlas worker.

## Round 1 of second-opinion: FAIL (2026-12-10 ~16:00)
- Quality reviewer (sonnet/medium): BLOCK quadratic `ContinuesWord` on a run of U+0085/2028/2029 (69 s CPU for 0.4 MB; orchestrator confirmed by reading). Important: `id.Length >= 2048` is not an exact cut test; weak tests (PERFORM test cannot fail; no edge tests; the E2E has no lone surrogate). Nits: doc comment misplaced; facets still cut silently (out of scope).
- Spec reviewer (haiku/high): BLOCK U+0085/2028/2029 dropped at a word edge (`PRO<U+2028>.` gives `PRO`). Important: VT/FF cut names; I3 valid surrogate pair ends a word (pre-existing, out of brief); no `~` assert; docs wrong (`cobol-dialects.md` 178, 207, 263-264).
- Fix round 1 (W1, same writer, sonnet/medium): SOFT set = U+0085, 2028, 2029, 000B, 000C and (writer's addition, kept: `IsWhiteSpace` is true and `CobolText` replaces them) U+001C-001F; a SOFT run beside a word character is part of the word; a SOFT run between separators is whitespace; one pass, no lookahead in the word loop. `CobolText.Id(text, out bool cut)` and `CobolIds` `out cut` overloads give an exact cut flag to `AddNode`. Cobol tests 617 to 643. Red saved in `evidence/red-w1-r1.txt`. Accepted risks added to `knowledge/cobol-dialects.md`: valid surrogate pair in a name, facet over 512 characters.

## Evidence round 2 (orchestrator, own commands, 2026-12-10 ~16:25)
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,136 pass, 0 fail (Cobol 643, Cli 211, Mcp 31, Linkers 23, Core 210, Web 185, Frontend 166, Scanner 325, Isolation 55, CSharp 287).
- Real CLI, 200,000 x U+2028 between `A` and `B` in a free-format file: 0.22 s (was 69 s CPU for 0.4 MB), 3 nodes, program SLOWP and paragraph MAIN-PARA kept.
- Real CLI edge input (free format): `PROGRAM-ID. PRO<U+2028>.` gives `cobol::e.cbl#PRO\uFFFD~afcf25c7`; `<U+2028>START-PARA.` gives `P:\uFFFDSTART-PARA~70ce3959`; `VT-PARA<U+000B>.` gives `P:VT-PARA\uFFFD~ea0b6aab`; no `element-dropped` (cleaned-only, A2).
- Fixtures and anchors through the CLI, isolated and `--in-process`, all unchanged: cobol-ibm 73/86/1 `959d10a4...`, cobol-free 23/25/0 `071fb793...`, csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87` (with `CODEATLAS_NODE_MODULES` set to the source toolchain; see the note in the first Evidence block).
- Assumption A3: the writer's U+001C-001F addition to SOFT is accepted.
- Note: the IDE flags `CobolE2EHostileCopyTests.cs` (unused using, CS8019); that file is older than this run and the compiler build has 0 warnings.

## Round 2 of second-opinion: FAIL (2026-12-10 ~16:30)
- Quality reviewer (sonnet/medium, fresh): no hang, no superlinear run in about 60 inputs (1 MB each under 0.3 s). IMPORTANT regression: the round-1 rule glued a SOFT character at a word edge: `END-EXEC<FF>.` left the EXEC block open (4 nodes, `cobol.exec-unterminated`), numbers and keywords glued. Orchestrator reproduced it. Nits: null span on external element-dropped, dead `ExtFile` prefix, a time assert that cannot fail, test gaps.
- Spec reviewer (haiku/high, fresh): BLOCK: a SOFT character at a physical line end or at the start of a fixed continuation is trimmed by `Source/SourceFormatter.cs` (out of scope). Important: false doc claim about U+001C-001F, `CobolIds.cs` not in the brief scope list, coverage gaps (cut ids of section, file, SELECT, external). Nits: vacuous E2E asserts, doc cite of `Facets()`; residual silent cuts (U+00A0, U+3000, U+200B, U+FEFF, U+00AD, combining marks, valid surrogate pair).
- The two reviews contradicted each other on edge SOFT. Orchestrator decision (A4, BRIEF clarifications C1 and C2): SOFT between name characters is part of the name; at a word edge it is whitespace; `SourceFormatter` stays out of scope; the residual is documented. THE USER MUST KNOW: this narrows brief exit test 1 for NEL, U+2028, U+2029, VT, FF at a name edge.
- Fix round 2 (W1, sonnet/medium): SOFT = U+0085, U+2028, U+2029, U+000B, U+000C only (U+001C-001F are strays: `char.IsWhiteSpace` is false for them); linear run handling; `StartsWordAfterSoft` removed; dead `ExtFile` removed; 31 more unit cases; vacuous asserts fixed; docs corrected. Red saved in `evidence/red-w1-r2.txt` (13 unit failures against the round-1 scanner; E2E `sep-edge`; `col72` mutation proof).

## Evidence round 3 (orchestrator, own commands, 2026-12-10 ~16:50)
- `dotnet build CodeAtlas.slnx`: 0 warnings, 0 errors. `dotnet test CodeAtlas.slnx`: 2,167 pass, 0 fail (Cobol 674, Cli 211, Mcp 31, Linkers 23, Core 210, Web 185, Frontend 166, Scanner 325, Isolation 55, CSharp 287).
- Regression repro: `END-EXEC<FF>.` now gives 5 nodes, 5 edges, no `cobol.exec-unterminated`; its snapshot ID equals the one of the same file with a space (`7fd22730...`).
- 200,000 x U+2028 between `A` and `B`: 0.37 s, 3 nodes. Edge input: `PRO<U+2028>.` gives program `PRO` (decision C1), `MID<U+2028>PARA` gives `P:MID\uFFFDPARA~a98bccb0`, `CTL<U+0001>.` gives `P:CTL\uFFFD~ff534997`.
- Fixtures and anchors, isolated and `--in-process`, unchanged: cobol-ibm 73/86/1 `959d10a4...`, cobol-free 23/25/0 `071fb793...`, csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87`. No leftover CodeAtlas process.

## Round 3 of second-opinion: FAIL, run BLOCKED (2026-12-10 ~16:50)
- Spec reviewer (haiku/high, fresh): BLOCK B1 `ExecFacts.cs` reads EXEC SQL and CICS text with its own lexer (`Lex` :34, :61, :67-69): `EXEC SQL SELECT A FROM TAB<U+0001>LE END-EXEC.` gives table `TAB`; `EXEC CICS LINK PROGRAM(PRO<U+0001>GRAM) END-EXEC.` gives no node and no edge; no diagnostic. The file is in `Syntax/**` (the W1 path) but not in the brief scope list: fixing it is scope growth (gate 5). Important: Known limitations incomplete; "F1 fixed" overstated; E2E can-fail proof of the final test not saved (the round-1 evidence `evidence/red-w1-r1.txt` shows the earlier E2E failing with the fix reverted; round 2 shows `sep-edge`).
- Quality reviewer (sonnet/medium, fresh): no BLOCK; about 150 scans, 40 timing scans, nothing above 0.21 s per MB, memory under budget, no regression for SOFT next to white space, periods, quotes, `*>`, PIC, EXEC, literal prefixes. Important: (1) over-long EXTERNAL names (CALL, SQL, CICS, SELECT): 4 nodes cut, 1 `cobol.element-dropped` with `span: null` (the graph builder merges equal diagnostics; the unit test counts the bag, not the snapshot); (2) a stray at the edge of a keyword loses facts that were kept before (`END-EXEC<U+0001>.` leaves the block open; `GOBACK<U+0001>.` makes a paragraph; `PERFORM NEXT-PARA<U+0001>.` loses the edge), by decision C1 but undocumented; (3) SOFT between two name characters (`PERFORM<S>NEXT-PARA`, `EXEC<S>SQL`, `PIC<S>9(5)`) loses facts, undocumented. Nits: a test named "UnderACutProgramId" whose program id is whole; a test of a .NET fact; dead `CobolIds.DataItem(string,string)` and `ExternalFile(string)`.
- Orchestrator: three gate failures end the run (retries exhausted); the B1 fix needs a file outside the brief (scope growth). Run ends BLOCKED. Source is frozen as of fix round 2. Orchestrator edited only docs after the last review: `knowledge/cobol-dialects.md` (F1 status reworded to PARTLY fixed with B1 open; 6 Known limitations bullets for the findings above), `knowledge/decisions.md` (new section), `knowledge/adoption.md` (test count 2,167). Docs impact: those three files.
