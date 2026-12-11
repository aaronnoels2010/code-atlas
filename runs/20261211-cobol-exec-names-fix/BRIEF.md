# Brief: COBOL analyzer, fix B1 (EXEC SQL and EXEC CICS names)

Goal:        A name in an EXEC SQL or EXEC CICS block keeps the whole name at a stray character, cleaned, with the hash suffix. No name is cut silently.
Type:        bug
Level:       L1 (edits, tests, local commits, curation; never push). Owner authorized the first commit on 2026-12-11 (commit c67c602) and this run.
Delegation:  orchestrator; one writer (sonnet/medium in prior runs); fresh reviewers (spec haiku/high, quality sonnet/medium); reviewer is never the author
Owner choice (user, 2026-12-11): "First commit what we have and then start the b1 fix run".
Basis:       runs/20261210-cobol-name-fix/RUN.md:59 (spec BLOCK B1, round 3). That run ended BLOCKED only on this point.

## Defect

- B1 (block): `src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs` `Lex` (line 57) ends a word at a stray character. The main scanner keeps the whole name since run 20261210-cobol-name-fix (word rule in `Syntax/CobolScanner.cs:110`, clarification C1). The EXEC lexer has its own word rule and never got the fix.
- Repros: `EXEC SQL SELECT A FROM TAB<U+0001>LE END-EXEC.` gives table `TAB`. `EXEC CICS LINK PROGRAM(PRO<U+0001>GRAM) END-EXEC.` gives no node and no edge. No diagnostic in both cases.

## Exit test (observable)

1. Red first: unit tests fail before the fix. The SQL repro gives one external table node with the whole cleaned name (`TAB` + U+FFFD + `LE`, id with `~<8 hex>` suffix). No node with the cut name `TAB` exists.
2. The CICS repro gives one external program node with the whole cleaned name (`PRO` + U+FFFD + `GRAM`) and one `calls` edge from the paragraph.
3. The word rule matches clarification C1 of run 20261210-cobol-name-fix: a SOFT run (U+0085, U+2028, U+2029, U+000B, U+000C) between two name characters is part of the name (cleaned); a SOFT run at the edge of a word stays white space. `END-EXEC<FF>.` still closes the block. A hard stray (control, C1, bidi, lone surrogate, U+FFFD) is part of the name also at the start and at the end.
4. A run of 200,000 SOFT characters inside an EXEC name scans in linear time (test with a time bound, as in `NameCleaningTests`).
5. Facts of normal names do not change: fixtures `cobol-ibm` (73/86/1) and `cobol-free` (23/25/0) and anchors csharp-mixed `ffdbc731...4ea4`, web-js `38eb9a9e...3198`, vue-ts `53d002be...7c87` unchanged, isolated and in-process.
6. `dotnet build` 0 warnings; `dotnet test CodeAtlas.slnx` green; no leftover CodeAtlas process.
7. Docs impact: `knowledge/cobol-dialects.md` (B1 status, word rule for EXEC names), plus the curate lines in RUN.md.

## Scope in

- `src/CodeAtlas.Analyzers.Cobol/Syntax/ExecFacts.cs`
- `src/CodeAtlas.Analyzers.Cobol/Syntax/CobolScanner.cs` only to share the word-rule helpers (internal visibility, no behavior change)
- `tests/CodeAtlas.Analyzers.Cobol.Tests/Syntax/NameCleaningTests.cs` (new EXEC section)
- `tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs` (EXEC cases, asserts on cleaned names, no cut name)
- `knowledge/cobol-dialects.md`

## Scope out

- Over-long EXTERNAL names with a merged span-less diagnostic (quality important 1 of round 3, previous run) stays open.
- Strays glued to keywords in the main scanner, other silent cuts (U+00A0, combining marks, valid surrogate pair) stay accepted risks.
- Any other analyzer, any push.
