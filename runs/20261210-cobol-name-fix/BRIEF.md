# Brief: COBOL analyzer, fix F1 and F2 of run 20261209-cobol-analyzer

Goal:        A COBOL name that has a bad character, or that is too long, is never cut or dropped without a `cobol.element-dropped` diagnostic.
Type:        bug
Level:       L1 (edits, tests, local work; no commit; never push; no new dependency)
Delegation:  orchestrator; one writer sonnet/medium; fresh reviewers (spec haiku/high, quality sonnet/medium); reviewer is never the author
Owner choice (user, 2026-12-10): "Fix F1 and F2 only". S1 to S3 and the other open findings stay accepted risks.

## Defects
- F1 (block): `Syntax/CobolScanner.cs:88` (`IsWordChar`) ends a word at a control character, U+2028, U+2029 or a lone surrogate. The sanitizer `Support/CobolText.cs:36-46` never sees the rest of the name. `PROGRAM-ID. PRO<U+0001>GRAM.` gives program `PRO`; a paragraph with such a name is dropped; a 3,000-character name becomes 512 characters. No `cobol.element-dropped` appears. CONTRACT section 6 and brief exit test 3 of run 20261209-cobol-analyzer require it.
- F2 (important): `tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs` has the hostile inputs but asserts only that the program node exists.

## Exit test (observable)
1. Red first: a unit test and a CLI E2E test fail before the fix. `PROGRAM-ID. PRO<U+0001>GRAM.` gives ONE program node whose name holds the whole name, cleaned (bad character becomes U+FFFD, id gets the `~<8 hex>` suffix). A paragraph name with such a character is kept the same way. A lone surrogate and U+2028 and U+2029 behave the same.
2. A name over the caps (name 512, id 2,048) gives ONE `cobol.element-dropped` for each affected element (capped at 200 for each code, as today). The diagnostic names the reason; it holds no raw bad character and no absolute path.
3. The E2E test `CobolE2EHostileSourceTests` asserts the cleaned name, no node with the cut name, and the diagnostic. A can-fail proof exists: the new asserts fail when the fix is removed.
4. Facts of normal names do not change: both fixture oracles (`cobol-ibm` 73/86/1, `cobol-free` 23/25/0) and the anchors (csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87`) are unchanged, isolated and in-process.
5. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green (2,104 before); no leftover process.
6. Docs impact line: `knowledge/cobol-dialects.md` (Known limitations / diagnostics wording for `cobol.element-dropped`), or `none` with the reason.

## Scope in
`src/CodeAtlas.Analyzers.Cobol/Syntax/CobolScanner.cs`, `Support/CobolText.cs`, `Syntax/CobolEmitter.cs`, `Syntax/SyntaxTexts.cs` only when needed; their unit tests; `tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs`; `knowledge/cobol-dialects.md`.

## Scope out
S1 to S3, S4, the test gap in `SourcePreprocessor.cs:227`, F3, round 2 nits, any other analyzer, any commit. Scope growth blocks the run.

## Clarifications by the orchestrator (2026-12-10, after review round 2; recorded because the reviewers contradicted each other)
- C1 (narrowing of exit test 1): the "SOFT" characters U+0085, U+2028, U+2029, U+000B and U+000C are whitespace in real sources (EBCDIC conversions end lines with NEL; listings use form feed). A SOFT run BETWEEN two name characters is part of the name (cleaned, hash suffix). A SOFT run at the EDGE of a word (touching whitespace, punctuation or a line end on the other side) stays whitespace, as before this run. Reason: gluing it to the edge turned `END-EXEC<FF>.` into one word (EXEC block never closed, facts lost, reproduced by the orchestrator) and would break `PERFORM NEXT-PARA<NEL>`. Characters that are not whitespace in .NET (U+0001, U+001B, U+007F, U+001C to U+001F, bidi controls, U+FFFD, a lone surrogate) are always part of the name, also at the edge.
- C2 (scope): `Syntax/CobolIds.cs` is in scope (the exact cut flag needs it). `Source/SourceFormatter.cs` stays OUT of scope: a SOFT character at the end of a physical line, or at the start of a fixed-format continuation line, is trimmed by the formatter as whitespace. That is the accepted residual, recorded in `knowledge/cobol-dialects.md`, with U+00A0, U+3000, U+200B, U+FEFF, U+00AD, combining marks and a valid surrogate pair (names still cut silently).
