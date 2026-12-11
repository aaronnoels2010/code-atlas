# COBOL dialects: how a repo changes them

The analyzer `cobol` (project `src/CodeAtlas.Analyzers.Cobol`, class `CobolAnalyzer`, `src/CodeAtlas.Analyzers.Cobol/CobolAnalyzer.cs:27`) reads the dialect from data, not from code. A repo changes the data with the section `analyzers.cobol` of `.codeatlas.json`. Every line below cites the code it comes from. Examples were checked against the parser rules by reading the code; run `scan` on your repo to confirm a setting.

## What the analyzer reads and emits

- Reads: files whose path ends with an extension of the effective `extensions` list, ignoring case (`CobolSettings.cs:56`, `:58-59`). Default list: `.cbl .cob .cobol .cpy .copy .pco` (`DialectProfiles.cs:8`). `CanAnalyze` is true when one work-order file matches (`CobolAnalyzer.cs:44-48`). The CLI gives `CanAnalyze` the order with the settings already in it (`CliApp.cs:262`), so `extensions` works end to end, also when the repo has no built-in COBOL file (for example only `.pgm` files).
- Emits nodes: `file` (also for copybooks), `callable` (facet `cobol.kind` = program, section, paragraph), `field` (data items; facets `cobol.level`, `cobol.pic`, `cobol.usage`, `cobol.occurs`, `cobol.redefines`, `cobol.area`, `cobol.copybook`), `external` (programs, SQL tables, CICS program, file, transid and queue, SELECT files).
- Emits edges: `contains`, `calls` (CALL, PERFORM, CICS LINK, XCTL, LOAD), `references` (GO TO, SQL tables, CICS files, transids, queues, SELECT/FD files), `depends_on` (COPY and `EXEC SQL INCLUDE`, facet `cobol.copy`; a missing system include gives no edge, see `SystemIncludes`). Other facets: `cobol.call`, `cobol.perform`, `cobol.goto`, `cobol.sql`, `cobol.cics` (plus `cobol.cics.dynamic=true` for a variable CICS file/queue/transid operand), `cobol.select`, `cobol.organization`, `cobol.access`.
- The exact fact table (ids, spans, confidence) is `runs/20261209-cobol-analyzer/CONTRACT.md` sections 4 and 8. The oracle per fixture is `fixtures/cobol-ibm/README.md` and `fixtures/cobol-free/README.md`.
- Not read: JCL, PL/I, BMS maps, assembler, DB2 catalog, data-flow between data items, OO COBOL, report writer (scope-out list of `runs/20261209-cobol-analyzer/BRIEF.md`).

## Where the config goes

`.codeatlas.json` in the repo root, top-level key `analyzers`, key `cobol`, value a JSON object. All keys are optional. No section means the defaults of the profile `ibm-enterprise` (`DialectProfiles.cs:42`).

The check is strict. The CLI asks the analyzer to check its section before any scan work (`src/CodeAtlas.Cli/CliApp.cs:248`, `src/CodeAtlas.Cli/AnalyzerSettingsResolver.cs:25`).

| Error | Code | Result |
| --- | --- | --- |
| `analyzers` is not an object of objects, bad analyzer id, over a cap | CFG007 | exit 2, no snapshot |
| The analyzer rejects its section (unknown key, wrong type, range, glob, column order) | CFG008 | exit 2, one line per problem: `Invalid .codeatlas.json: CFG008 analyzers.cobol: <key>: <problem>` |
| `analyzers` has an id that no analyzer owns | `scan.config-unknown-analyzer` | exit 0, one diagnostic (`CliApp.cs:260`) |

Problem texts are in `CobolTexts.cs:41-60`. Duplicate keys are a problem too (`CobolSettings.cs:186`). Caps of the analyzer: the section is at most 16 KiB (`CobolSettings.cs:16`, `:142`), every array at most 100 entries (`:16`, `:221`), every string at most 256 characters (`:16`, `:195`), at most 50 `overrides` (`:16`, `:329`), 1 to 20 `paths` per override (`:16`, `:340`).

Nesting has two separate limits. The generic check of `.codeatlas.json` allows the `analyzers.<id>` value a depth of 8 (`src/CodeAtlas.Scanner/RepoConfig.cs:27`, `:175`; over it is CFG007). The analyzer's own JSON parser allows depth 16 (`CobolSettings.cs:16`, `:148`). The generic limit of 8 is the lower one.

## Settings

Order of resolution for one file: the first matching `overrides` entry, then the global value, then the profile table (`CobolSettings.cs:11`, `:73-76`, `:382-400`).

`CobolSettings.Resolve` keeps two caches: one from file path to profile, and one from directory to the lowest matching override index. Each holds at most 100,000 entries. A full cache still gives answers but stores no new entry, and no entry is removed (`CobolSettings.cs:18-19`, `:78`, `:102`). One lock guards both caches (`CobolSettings.cs:35-37`, `:69`).

| Key | Type and range | Default (all 3 profiles unless noted) | Effect |
| --- | --- | --- | --- |
| `dialect` | one of `gnucobol`, `ibm-enterprise`, `microfocus` | `ibm-enterprise` (`DialectProfiles.cs:6`, `:42`) | Picks the profile table that every other default comes from. |
| `sourceFormat` | `auto`, `fixed`, `free` (`CobolSettings.cs:30`, `:272`) | `auto` (`DialectProfiles.cs:29`) | `fixed` and `free` force the format. `auto` decides per file (see Format detection). |
| `fixed.sequenceArea` | integer 0 to 12 (`CobolSettings.cs:285`) | 6 (`DialectProfiles.cs:26`) | Columns of the sequence number area. |
| `fixed.indicatorColumn` | integer 1 to 80 (`CobolSettings.cs:286`) | 7 | Column of the indicator (`*`, `/`, `-`, `D`). |
| `fixed.areaAEnd` | integer 1 to 254 (`CobolSettings.cs:287`) | 11 | Last column of area A. |
| `fixed.textEnd` | integer 2 to 255 (`CobolSettings.cs:288`) | 72 | Last column of code; text after it is ignored. |
| `tabStop` | integer 1 to 16 (`CobolSettings.cs:274`) | 8 (`DialectProfiles.cs:29`) | Tabs expand to the next stop before column logic. Spans keep the original columns. |
| `extensions` | array of strings, each `.` plus 1 or more characters, no `/`, `\`, white space (`CobolSettings.cs:237-242`, `:301`) | `.cbl .cob .cobol .cpy .copy .pco` (`DialectProfiles.cs:8`) | Replaces the list; it does not extend it. Sorted and deduplicated. |
| `copybookExtensions` | array; each like `extensions`, or `""` for the bare name (`CobolSettings.cs:237-242`, `:302`) | `gnucobol`: `.cpy .copy ""`; `ibm-enterprise`: `.cpy .copy .cbl ""`; `microfocus`: `.cbl .cob` (`DialectProfiles.cs:34-36`) | Tried in the order given when a COPY member is looked up. Order kept. |
| `copybookPaths` | array of repo-relative folders: `/` separators, no leading `/`, no `\`, no `:`, no `.` or `..` segment (`CobolSettings.cs:244-249`, `:303`) | `["copy", "src/copybooks"]` (`DialectProfiles.cs:29`) | Folders searched, in order, after the folder of the including file. Order kept. |
| `reservedWords.add` | array of words: letters, digits, `-`, `_`, first character a letter or digit (`CobolSettings.cs:251-252`, `:311`) | none | The word becomes reserved: `WORD.` is no longer read as a paragraph or section header (`CobolParser.cs:437-438`). Upper-cased, sorted. |
| `reservedWords.remove` | same | none | The word is no longer reserved, so it can be a paragraph name. |
| `execBlocks` | array of words (same rule) | `gnucobol`: `SQL`; `ibm-enterprise`: `SQL CICS DLI`; `microfocus`: `SQL CICS` (`DialectProfiles.cs:34-36`) | Only these `EXEC <name>` blocks give facts. Others are skipped to `END-EXEC` with `cobol.exec-skipped`, once per name per file (`CobolParser.cs:573-577`). |
| `debugLines` | `comment` or `code` (`CobolSettings.cs:31`, `:273`) | `comment` (`DialectProfiles.cs:29`) | `D` in the indicator column (fixed) or `>>D` (free) is a comment, or code when `code` (`SourceFormatter.cs:131`, `:182-183`). |
| `copyReplacing` | true or false | `true` | `COPY ... REPLACING ==a== BY ==b==` is applied. When false it is only recorded (`SourcePreprocessor.cs:145`, `:148`). |
| `overrides` | array of at most 50 objects (`CobolSettings.cs:329`) | none | Per path glob; see below. |

Both `reservedWords.add` and `.remove` are optional. When the object holds at least one of them, it replaces the profile's (empty) change lists (`CobolSettings.cs:396-398`). The profile word table has 74 entries and includes `TIMEOUT` (`DialectProfiles.cs:10-19`).

Examples, one per setting:

```json
{ "analyzers": { "cobol": { "dialect": "gnucobol" } } }
{ "analyzers": { "cobol": { "sourceFormat": "free" } } }
{ "analyzers": { "cobol": { "fixed": { "textEnd": 80 } } } }
{ "analyzers": { "cobol": { "tabStop": 4 } } }
{ "analyzers": { "cobol": { "extensions": [".cbl", ".cob", ".pgm"] } } }
{ "analyzers": { "cobol": { "copybookExtensions": [".cpy", ""] } } }
{ "analyzers": { "cobol": { "copybookPaths": ["shared/copy"] } } }
{ "analyzers": { "cobol": { "reservedWords": { "add": ["XYZ-VERB"], "remove": ["TIMEOUT"] } } } }
{ "analyzers": { "cobol": { "execBlocks": ["SQL"] } } }
{ "analyzers": { "cobol": { "debugLines": "code" } } }
{ "analyzers": { "cobol": { "copyReplacing": false } } }
```

### `overrides`

Each entry has `paths` (1 to 20 globs) and any of `dialect`, `sourceFormat`, `fixed`, `tabStop`, `debugLines`, `copyReplacing` (`CobolSettings.cs:292`, `:340`). Lists (`extensions`, `copybookExtensions`, `copybookPaths`, `reservedWords`, `execBlocks`) are global only (`CobolSettings.cs:301-304`, `:336`). The first entry with a matching glob wins; its unset fields fall back to the global value (`CobolSettings.cs:73-76`, `:382-400`). The glob matcher is `GlobMatcher` in Core (`src/CodeAtlas.Core/GlobMatcher.cs:10`), the same as the ignore rules.

A pattern matches the file or any ancestor directory of the file, as in `.gitignore` (`CobolSettings.cs:73-76`, `:84-105`). So `legacy/`, `legacy` and `legacy/**` all cover `legacy/OLDREP.cbl`.

```json
{ "analyzers": { "cobol": {
  "sourceFormat": "free",
  "overrides": [ { "paths": ["legacy/**"], "sourceFormat": "fixed" } ]
} } }
```

Root quirk: `**/legacy/**` still does not match a root-level `legacy/`, because of the old `GlobMatcher` behavior (`**/x` does not match a root-level `x`, and `a/**/b` does not match `a/b`; `CobolSettings.cs:12`, `runs/20261209-cobol-analyzer/RUN.md` row P2g). To match a folder at the repo root, write `legacy/**`, `legacy/` or `legacy`. A bad glob is CFG008 (`CobolSettings.cs:347-348`).

A glob match that times out is not applied: the file gets the next entry or the global value (`CobolSettings.cs:107-115`). The analyzer then emits one `cobol.element-dropped` per override index, naming `overrides[i]` (`CobolAnalyzer.cs:67-68`, text at `CobolSettings.cs:129`).

Columns are checked on the effective values of the global layer and of every override: `sequenceArea < indicatorColumn <= areaAEnd < textEnd`, else CFG008 (`CobolSettings.cs:357-370`).

## The three built-in profiles

All three are data tables (`DialectProfiles.cs:26-37`). The parser reads fields only and never branches on the profile name (`DialectProfile.cs:9-12`).

| Field | `ibm-enterprise` | `gnucobol` | `microfocus` |
| --- | --- | --- | --- |
| `SourceFormat` | `auto` | `auto` | `auto` |
| `Fixed` (sequence, indicator, area A end, text end) | 6, 7, 11, 72 | same | same |
| `TabStop` | 8 | 8 | 8 |
| `Extensions` | `.cbl .cob .cobol .cpy .copy .pco` | same | same |
| `CopybookExtensions` | `.cpy .copy .cbl ""` | `.cpy .copy ""` | `.cbl .cob` |
| `CopybookPaths` | `copy`, `src/copybooks` | same | same |
| `ReservedWords` add / remove | none / none | same | same |
| `ExecBlocks` | `SQL CICS DLI` | `SQL` | `SQL CICS` |
| `DebugLines` | `comment` | `comment` | `comment` |
| `CopyReplacing` | true | true | true |
| `TieFormat` (data only) | `fixed` | `free` | `fixed` |
| `HonorFormatDirective` (data only) | true | true | true |
| `IgnoreSetDirectives` (data only) | false | false | true |
| `BaseReservedWords` (data only) | the same 74 entries | same | same |
| `SystemIncludes` (data only) | `SQLCA`, `SQLDA` | same | same |
| `SystemIncludePrefixes` (data only) | `DFH`, `CMQ` | (none) | `DFH`, `CMQ` |

The six data-only fields are not JSON keys. A repo cannot set them; it can only pick a profile with `dialect`. `TieFormat` is the format used when auto-detection ties. `HonorFormatDirective` allows `>>SOURCE FORMAT`. `IgnoreSetDirectives` skips lines that start with `$SET` (`SourceFormatter.cs:128`, `:187`). `BaseReservedWords` is the word table before `reservedWords.add` and `.remove` (`CobolParser.cs:106-108`). `SystemIncludes` (`DialectProfiles.cs:23`; `DialectProfile.cs:31-40`) lists the upper case names of members that the vendor supplies (`SQLCA`, `SQLDA` in every profile). `SystemIncludePrefixes` lists upper case name prefixes of supplied members: `DFH` and `CMQ` in `ibm-enterprise` and `microfocus`, none in `gnucobol`. The check is `DialectProfile.IsSystemInclude`: an exact name, or a name with a listed prefix, compared after upper-casing. When a member of that name is missing from the repo, there is no `cobol.copy-missing` and no edge, for `COPY` (`SourcePreprocessor.cs:150-157`) and for `EXEC SQL INCLUDE` (`CobolParser.cs:599-606`). When the repo holds a member of that name, the lookup finds it first and the `depends_on` edge is made as for any copybook. Reason: `SQLCA`, `SQLDA`, `DFHBMSCA` and `CMQ*` members are rarely in a repo, and a diagnostic in every program is noise. `gnucobol` has no prefixes because it parses `SQL` only (`ExecBlocks`) and its toolchain supplies no CICS or MQ copybooks; a missing `DFH*` member there keeps the diagnostic, and a vendored member still resolves.

## Format detection

Only when the effective `sourceFormat` is `auto`. `fixed` and `free` win, also over a directive (`SourceFormatter.cs:50-51`).

1. Directive: the first `>>SOURCE [FORMAT] [IS] FREE|FIXED` line among the first 200 non-blank lines decides, when the profile honors directives (`SourceFormatter.cs:14`, `:53`, `:66-85`).
2. Heuristic: over the first 200 non-blank lines, a line looks fixed when the sequence area holds only blanks or digits, the indicator column holds one of space `*` `-` `/` `D` `d` `E` `e` (or the line is shorter), and the trimmed line is at most `max(textEnd, 80)` characters (`SourceFormatter.cs:88-107`). More fixed-looking lines mean fixed, more other lines mean free.
3. Tie: the profile's `TieFormat` (`SourceFormatter.cs:97`, `:54`).

When the result differs from `TieFormat`, one `cobol.format-detected` diagnostic is emitted per file, at line 1, naming "by directive" or "by heuristic" (`SourceFormatter.cs:56-61`). The diagnostic has a code and a message only; the graph has no severity field.

## COPY lookup

One lookup serves `COPY` and `EXEC SQL INCLUDE` (`src/CodeAtlas.Analyzers.Cobol/Source/SourceState.cs:47-58`, `CobolParser.cs:599-606`).

1. Folders in order: the folder of the including file, then each `copybookPaths` entry.
2. In each folder, each `copybookExtensions` entry in order: the file name is `NAME` plus the extension.
3. The first folder and extension with a match gives the result. File names compare ordinal and ignoring case; folders compare ordinal (`SourceState.cs:13`, `:20-22`).
4. Only files of the work order count (`SourceState.cs:18`). Nothing outside the repo is read.
5. More than one file with the same name in the winning folder (names differing by case): the first in ordinal order is used and `cobol.copy-ambiguous` is emitted (`SourcePreprocessor.cs:159-160`).
6. No match: `cobol.copy-missing`, no edge, parsing goes on (`SourcePreprocessor.cs:150-157`), unless the name is a system include of the profile (`SQLCA`/`SQLDA`, or a `SystemIncludePrefixes` prefix such as `DFH`/`CMQ`): then no diagnostic and no edge. `EXEC SQL INCLUDE` gives only a `depends_on` edge, no data items, and uses the same system check (`CobolParser.cs:603`). A present member wins in all cases.

The copybook search uses the profile of the including file, so an override changes it for that file.

## Worked example: free format, own copybook folder, one reserved word

`fixtures/cobol-free/.codeatlas.json` (the fixture oracle is `fixtures/cobol-free/README.md`):

```json
{
  "analyzers": {
    "cobol": {
      "sourceFormat": "free",
      "copybookPaths": ["lib"],
      "copybookExtensions": [".cob"],
      "reservedWords": { "remove": ["TIMEOUT"] },
      "overrides": [ { "paths": ["legacy/**"], "sourceFormat": "fixed" } ]
    }
  }
}
```

- `sourceFormat: free` makes `src/*.cbl` free format, also where a `>>SOURCE FORMAT` directive exists.
- `copybookPaths: ["lib"]` and `copybookExtensions: [".cob"]` find `lib/CUSTDATA.cob` and `lib/TAXRATES.cob`. The defaults search `copy` and `src/copybooks` and would report `cobol.copy-missing`.
- `reservedWords.remove: ["TIMEOUT"]` lets `src/INVOICE.cbl` use `TIMEOUT` as a paragraph name.
- The override reads `legacy/OLDREP.cbl` as fixed format.

Oracle: 23 nodes, 25 edges, 0 diagnostics for this config (`fixtures/cobol-free/README.md`). The default fixture `fixtures/cobol-ibm` has no config: 73 nodes, 86 edges, 1 diagnostic `cobol.copy-missing` (`runs/20261209-cobol-analyzer/RUN.md` rows F and P2e).

## Config and the snapshot ID

The CLI replaces the raw section by the analyzer's canonical JSON before it hashes the options (`src/CodeAtlas.Cli/CliApp.cs:291`, `:300-301`; `AnalyzerSettingsResolver.cs:81-86`). The canonical JSON has sorted keys and sorted set-like arrays (`CobolSettings.cs:404`, `WriteCanonical`). Result:

- Any change of a setting value gives a new snapshot ID.
- Key order and white space do not change the ID.
- No `analyzers` key, or an empty `analyzers` object, keeps the old IDs (`RepoConfig.cs:40`; anchors verified in the run record). A present `cobol` section, even `{}`, makes the config non-empty and so changes the ID (`RepoConfig.cs:40`). Checked by a real scan on 2026-12-09: `fixtures/cobol-ibm` gives `959d10a4...` with no config and with `{"analyzers":{}}`, and `fbbc632c...` with `{"analyzers":{"cobol":{}}}`.
- The analyzer version `0.1.0` (`CobolAnalyzer.cs:36`) enters the manifest.

## What the parser reads, by rule

- EXEC SQL is parsed in any division, not only in the PROCEDURE DIVISION. A `DECLARE ... CURSOR` in WORKING-STORAGE gives its table facts, with the program as owner when no paragraph is open (`CobolParser.cs:252`, `:320`, `:578-588`). EXEC CICS is read only in the PROCEDURE DIVISION (`:590-593`).
- A `FROM` counts as a table clause at parenthesis depth 0, or inside parentheses only when a `SELECT` sits at that depth (a subselect). So `TRIM(BOTH ' ' FROM X)` gives no table (`Syntax/ExecFacts.cs:100-112`).
- Inline `PERFORM` (a count, a clause word or a reserved word right after `PERFORM`) has no target; the statements inside are parsed as usual (`CobolParser.cs:510-511`).
- A level 88 belongs to the preceding data item, a level 77 included: a 77 stays on the group stack (`CobolParser.cs:415-417`). An 88 right after a 66 attaches to the last stack item.
- Word rule (fix of F1, run `20261210-cobol-name-fix`, decision C1 of its brief): the word scanner keeps the whole name, so the sanitizer sees it and the name is not cut. A letter, digit, `-` or `_` continues a word. So does a STRAY: a character that is not white space in .NET and that `CobolText` replaces (C0 controls including U+001C to U+001F, DEL, C1 except U+0085, bidirectional controls, a lone surrogate), and U+FFFD (the byte decoder writes it for an invalid byte; `CobolText` keeps it). A stray is part of the name at the start, in the middle and at the end: `PRO<U+0001>.` gives `PRO<U+FFFD>~<8 hex>`. SOFT characters are U+0085, U+2028, U+2029, U+000B and U+000C: `char.IsWhiteSpace` is true for them, `CobolText` replaces them, and they are not line breaks in this analyzer (contract section 4). A SOFT run BETWEEN two name characters is part of the name (`PRO<U+2028>GRAM` gives `PRO<U+FFFD>GRAM~<8 hex>`). A SOFT run at the EDGE of a word is white space, as before: gluing it to the edge turned `END-EXEC<FF>.` into one word, so the EXEC block never closed, and would break `PERFORM NEXT-PARA<NEL>`. So `PRO<U+2028>.` gives `PRO`. Each run is looked at once, so the scan is linear (`Syntax/CobolScanner.cs`: `IsSoft`, `IsStray`, `ContinuesWord`, and the SOFT branch in `WordOrNumber`). Space, tab, CR, LF, `.`, quotes, parentheses and `*>` still end a word. The EXEC lexer (`Syntax/ExecFacts.cs` `Lex`) uses the same rule for EXEC SQL and EXEC CICS names (fix of B1, run `20261211-cobol-exec-names-fix`), with its own word characters (a letter, digit, `_`, `#`, `@`, `$` or `-`, and `.` before a start character or a hard stray): a hard stray is part of the word at the start, in the middle and at the end, and a SOFT run between two word characters is part of the word (cleaned); a SOFT run at the edge of a word is white space, so `END-EXEC<FF>.` still closes the block and `FROM TAB<FF>.` gives the plain table `TAB`. A name that is only cleaned gives no diagnostic. A name over 512 characters, or an id that lost characters to the 2,048 cap, is KEPT with the cut value and gives one `cobol.element-dropped` that names the caps (`Syntax/CobolEmitter.cs` `AddNode`); for external nodes (CALL, SQL, CICS, SELECT) the diagnostics have no span and merge into one in the snapshot (see Known limitations). The id flag is exact: `CobolText.Id(text, out cut)` through the `out bool cut` overloads of `CobolIds`, and `CobolIds.ExternalIdCut` for the external ids the linker builds. A paragraph under a cut program id gets its own diagnostic.
- Control characters (C0, C1, DEL), U+2028, U+2029, bidirectional controls (U+202A to U+202E, U+2066 to U+2069, U+200E, U+200F, U+061C) and lone surrogates in an id, name, facet or message become U+FFFD. A changed id gets `~` and 8 hex digits of the SHA-256 of the original (`Support/CobolText.cs:8-9`, `:27-36`, `:56`). Ids are cut at 2,048 characters, names at 512, messages at 2,048 (`CobolText.cs:14`).
- An unterminated literal gives one `cobol.literal-unterminated`, from the Format phase (`Source/SourceFormatter.cs:251`). The scanner no longer emits it.

## Diagnostics

All codes are `cobol.*` constants in `src/CodeAtlas.Analyzers.Cobol/CobolTexts.cs:9-17`. At most 200 per code (`Support/DiagnosticBag.cs:8`); messages hold no absolute path. The generated facet `.repo-map/cobol-diagnostics.md` lists only the first code of each source line, so this table is the full list.

| Code | Cause | What is partial |
| --- | --- | --- |
| `cobol.syntax` | Bad data entry, SELECT, PROGRAM-ID, statement, or a COPY without a member name | The entry or statement is skipped; parsing resumes |
| `cobol.copy-missing` | COPY or `EXEC SQL INCLUDE` member not found. Not for a profile system include: a `SystemIncludes` name (`SQLCA`, `SQLDA`) or a `SystemIncludePrefixes` match (`DFH*`, `CMQ*` in `ibm-enterprise` and `microfocus` only) | No expansion, no `depends_on` edge |
| `cobol.copy-ambiguous` | Member name matches more than one file | First in ordinal order is used |
| `cobol.copy-cycle` | Member is already being expanded | The COPY is skipped |
| `cobol.copy-too-deep` | COPY nesting over 16 (`Budgets.cs:18`, `SourcePreprocessor.cs:166-173`). Once per ROOT file; the message names the offending copybook | Deeper COPY statements of that root file skipped |
| `cobol.expansion-too-large` | Over 2,000,000 logical lines after expansion, over 10,000 COPY statements in a file, or over 16 Mi expanded characters in one root file (`Budgets.cs:17`, `:19`; `SourcePreprocessor.cs:20`, `:102-107`) | Rest of the file skipped |
| `cobol.replacing-skipped` | REPLACING is not simple pseudo-text pairs or is too large (once per COPY statement, `SourcePreprocessor.cs:146-147`), or the chain would grow a line past the cap (once per ROOT file, `SourcePreprocessor.cs:222-226`, `:242-247`) | COPY is expanded without the replacement; for growth, the line stays as it was |
| `cobol.exec-unterminated` | EXEC block without `END-EXEC` | Block ends at the next division or end of file |
| `cobol.exec-skipped` | EXEC language not in `execBlocks` | Block gives no facts (info, once per name per file) |
| `cobol.literal-unterminated` | Literal without a closing quote; once, from the Format phase (`SourceFormatter.cs:251`) | Literal ends at the end of the line |
| `cobol.format-detected` | `auto` chose a format other than `TieFormat` | None (info) |
| `cobol.file-too-large` | File over 1 MiB, or total over 32 MiB | File (and later files, for the total) skipped |
| `cobol.file-binary` | NUL byte, or at least 32 control characters over 30% of the first 8 KiB (`SourceReader.cs:11`, `:67-78`) | File skipped |
| `cobol.too-many-lines` | File over 200,000 lines | Rest of the file skipped |
| `cobol.too-many-items` | Over 100,000 data items or 20,000 paragraphs in a program | Rest skipped |
| `cobol.duplicate-program` | Program id declared twice in one file | Later one renamed `NAME#2` |
| `cobol.duplicate-paragraph` | Paragraph or section declared twice in one scope | Later one renamed `NAME#2` |
| `cobol.perform-range-too-large` | `PERFORM X THRU Y` over 1,000 paragraphs (`CobolLinker.cs:13`) | Only the first 1,000 get an edge |
| `cobol.call-ambiguous` | CALL literal matches several programs | Edge (Heuristic) to each candidate |
| `cobol.element-dropped` | Unusable name or path; a name over 512 characters, or an id that lost characters to the 2,048 cap (the node is kept with the cut name or id); a work-order file not read or unreadable; unreadable settings in the order; an `overrides[i]` whose glob match timed out | An unusable element is dropped; an over-cap name or id is cut and kept; unreadable settings give the defaults; the override is not applied |
| `cobol.answer-too-large` | Over 500,000 nodes, 1,000,000 edges, 48 MiB estimate, or 1.5 GiB heap | Answer cut, dangling edges removed |
| `cobol.deadline-exceeded` | Analysis over 120 s | Answer is partial |
| `cobol.phase-failed` | An internal phase threw; the message names phase and file | Later phases run with the data that exists |

The mapping from budget to code is `Support/Budgets.cs:111-121`.

## Limits

Constants in `Support/Budgets.cs:14-26`:

| Budget | Limit | At the limit |
| --- | --- | --- |
| File size | 1 MiB (`FileBytes`) | file skipped |
| Total bytes read | 32 MiB | this file and the files after it skipped |
| Lines per file | 200,000 | rest of the file skipped |
| Logical lines after expansion | 2,000,000 | rest skipped |
| COPY depth | 16 | deeper COPY skipped (one diagnostic per root file) |
| COPY statements per file | 10,000 | rest skipped |
| Data items per program | 100,000 | rest skipped |
| Paragraphs per program | 20,000 | rest skipped |
| Nodes, edges | 500,000, 1,000,000 | no more added |
| Answer size estimate | 48 MiB (each element counts 64 plus its text) | no more added |
| Expanded characters per root file | 16 Mi (`SourcePreprocessor.cs:20`) | rest of that file skipped |
| Wall clock | 120 s (`Budgets.cs:25`) | answer partial |
| Heap | 1.5 GiB (`Budgets.cs:26`; `GC.GetTotalMemory`, `:104`) | answer partial |

Also: at most 50 REPLACING pairs, each operand at most 256 characters (`Source/CopyStatements.cs:21`).

REPLACING growth has ONE cap for the whole chain of nested levels per logical line: `max(4096, 4 x length of the line before any replacement)` (`GrowthFloor` 4096, `GrowthFactor` 4: `SourcePreprocessor.cs:14`). The cap is computed once before the level loop (`SourcePreprocessor.cs:92`) and compared at `SourcePreprocessor.cs:222`. Over it, the current level and the later levels are skipped (a nested chain keeps the replacements of the outer levels that already ran) and one `cobol.replacing-skipped` is emitted per root file (`SourcePreprocessor.cs:222-226`, `:242-247`). A second cap limits the matches of the chain on one logical line to the larger of 4096 and one match per 2 characters of the line (`SourcePreprocessor.cs:17`, `:93`, `:222`); over it, the same skip applies. The chain does work in steps: every `1 << 18` characters of work it checks cancellation, the wall clock and the heap (`CheckEveryChars`, `SourcePreprocessor.cs:14`, `:114-121`). A separate bound limits one root file to 16 Mi expanded characters, then one `cobol.expansion-too-large` (`SourcePreprocessor.cs:20`, `:102-107`).

At a limit the analyzer adds nothing more, emits ONE diagnostic for that budget (per file for per-file budgets), drops every edge whose end is not a node, and returns the partial answer (`Support/Budgets.cs:192-196`, `CobolAnalyzer.cs:74`). Count budgets are deterministic; the wall clock and heap are not. Source text never makes the analyzer throw: each phase has its own try/catch and a failure gives `cobol.phase-failed`.

## Known limitations

Accepted risks of the review round of 2026-12-09 (`runs/20261209-cobol-analyzer/RUN.md`, row `second-opinion`). Each is a decision, not an oversight.

- A statement directly under a SECTION header, before its first paragraph, belongs to the program, not to the section (`Syntax/CobolEmitter.cs:208`: with no owner paragraph the owner is the program).
- Auto-detection treats a fixed file whose columns 1-6 hold letters as free (`SourceFormatter.cs:103-104`). For such a repo set `sourceFormat: fixed`.
- A wrong explicit `sourceFormat` degrades silently, with no diagnostic. Example: `fixed` on the free fixture loses the program nodes of `INVOICE` and `TAXCALC` without a message. Use `auto` when you are not sure.
- The heap budget of 1.5 GiB counts managed memory (`GC.GetTotalMemory`, `Budgets.cs:26`, `:104`), so peak process memory can be higher. The worker has its own cap of 4 GiB (`src/CodeAtlas.Isolation/IsolationOptions.cs:4`).
- When the 120 s wall-clock budget (`Budgets.cs:25`) is hit, the partial answer depends on machine speed, so the snapshot ID is not stable for that repo.
- The reserved-word table has 74 entries (`DialectProfiles.cs:10-19`) and lacks some words, for example `GENERATE` and `TERMINATE` (run record row P2c). Use `reservedWords.add`.
- A span that crosses a COPY or file boundary holds one path (run record row P2a).
- A whole-token REPLACING gives a zero-width span (run record, known nit).
- Nested programs three levels deep or more are recorded by name and span only (run record P2c).
- The fixtures were not compiled: no `cobc` was installed (run record row F). EXEC SQL and EXEC CICS need a precompiler anyway.
- Dead or unused members stay in the code on purpose and are not reported: `ExecStatement`, `SourceFile.Empty`, `HadBom`, `LinkedModel.ProgramTable`, `Ord.Sort`, `LogicalLine.Start`, `SyntaxTexts.LiteralUnterminated`, and `DiagnosticBag.Dropped` is never written to the snapshot (run record, review notes).
- Only real customer COBOL can show the parse depth beyond the fixtures and unit tests; none was available.
- Names are still cut silently, with no diagnostic, at: a valid surrogate pair (an emoji), because `char.IsLetterOrDigit` is false for a surrogate; U+00A0, U+3000, U+200B, U+FEFF, U+00AD, combining marks and `$`. These end a word as before run `20261210-cobol-name-fix` (accepted risk, out of the brief).
- A SOFT character at the end of a physical line, or at the start of a fixed-format continuation line, is trimmed by `SourceFormatter` as white space (`Source/SourceFormatter.cs:148`, `:226-253`), so `PROGRAM-ID. PRO<U+2028>` + newline `.` gives `PRO` (accepted residual of decision C2; the formatter is out of scope of that run).
- A SOFT character between a keyword and a name on one line, with no white space around it, makes one word, because a SOFT run between two name characters is part of the name. Facts lost, seen in real scans of run `20261210-cobol-name-fix`: `PERFORM<U+000C>NEXT-PARA.` gives a paragraph `PERFORM<U+FFFD>NEXT-PARA` and no calls edge; `PERFORM A<S>THRU<S>B.` loses the edge; `EXEC<S>SQL ... END-EXEC` loses the table edge; `PIC<S>9(5)` loses the PIC facet and gives `cobol.syntax`; `01<S>B PIC X.` loses the item (the level number is glued). All five SOFT characters behave the same. Such input is rare: a SOFT character normally sits next to white space (a form feed on its own line, NEL at a line end), where it is white space.
- A STRAY (not white space in .NET) at the edge of a keyword is part of the word, by decision C1, so facts that were kept before run `20261210-cobol-name-fix` are lost: `END-EXEC<U+0001>.` does not close the EXEC block (the block runs to the next division, one `cobol.exec-unterminated`, later facts lost); `GOBACK<U+0001>.` creates a paragraph `GOBACK<U+FFFD>~<8 hex>`; `PERFORM NEXT-PARA<U+0001>.` loses the calls edge; `01<U+0001>` is a word, not a number. U+FFFD written by the byte decoder for an invalid byte next to a keyword does the same. A trailing Ctrl-Z (U+001A) at the end of the file is harmless (tested).
- COPY names are read by `Source/CopyStatements.cs`, which treats a SOFT character as white space (`:219`): `COPY PRO<U+2028>GRAM.` names `PRO`; a stray stays in the name. A mid SOFT in a PIC clause splits the picture (`01 X PIC 9(3)<U+0085>9.` gives the facet `9(3)`, no diagnostic). Symbols and non-characters (`PRO<U+00A9>GRAM`, `<U+E000>`, `<U+FFFE>`) end a word silently as well; the list above of silent cuts is not complete.
- EXEC SQL and EXEC CICS names: see F1 in the review findings below (fixed by run `20261211-cobol-exec-names-fix`). `Syntax/ExecFacts.cs` was outside the brief of run `20261210-cobol-name-fix`.
- CardDemo pilot F1 (fixed by run `20261211-carddemo-pilot-fixes`): `ExecFacts.Cics` gives a word-operand fact for every kind, not only `program` (`Syntax/ExecFacts.cs:185`). A variable `FILE`/`DATASET`, `QUEUE`/`QNAME` or `TRANSID` operand gives an external node (`ext::cics:file:`/`queue:`/`transid:`) and a `references` edge with facet `cobol.cics=<verb>` and `cobol.cics.dynamic=true`, at confidence `Unresolved` (the name is a data item, as for a dynamic PROGRAM). A literal operand keeps facet `cobol.cics=<verb>` only, at confidence `Exact`. PROGRAM operands keep today's treatment: a `calls` edge, facet `cobol.call=dynamic|static`.
- A SOFT run or a stray glued to an EXEC keyword (for example `FROM<SOFT>` or `SELECT<stray>`) loses the EXEC facts, and a lone stray token after `FROM` can invent a one-character table name. Both need hostile text and follow clarification C1 (a SOFT run between two word characters, and a hard stray at any position, are part of the word).
- Several over-long names of EXTERNAL nodes (CALL target, SQL table, CICS name, SELECT file) give ONE `cobol.element-dropped` with no span in the snapshot, not one for each element: `AddNode` gives these nodes no span, and the graph builder merges diagnostics with the same code, span, message and extractor. Seen with four names of 600 characters: 4 nodes cut to 512 characters, 1 diagnostic with `span: null`. The unit test counts the `DiagnosticBag` (4) and does not go through the graph builder. A fix passes the statement span to `AddNode` for these nodes.
- A facet longer than 512 characters (a long PIC string or COPY name) is cut by `CobolText.Facet` with no diagnostic (`Support/CobolText.cs`, called from `Syntax/CobolEmitter.cs` `Facets()`; accepted risk, out of the brief).
Open nits from the review of fix round 3. They are known and not fixed:
- `CobolParser.cs` has 622 lines in one file (`Syntax/CobolParser.cs`). It is not split.
- A CTE name is read as a table. In `WITH C AS (SELECT X FROM T) SELECT * FROM C`, the facts give `T` and `C` (`Syntax/ExecFacts.cs:100-112`).
- No test covers an unterminated literal inside a copybook or an EXEC block. The literal tests use one main program (`tests/CodeAtlas.Cli.Tests/CobolE2EHostileSourceTests.cs`).
- A dirty id ends with 8 hex digits of SHA-256, which is 32 bits (`src/CodeAtlas.Analyzers.Cobol/Support/CobolText.cs:35`, `:91`). Two different CALL targets with forged names can share one `ext::cobol:program:` id in the same repo (`src/CodeAtlas.Analyzers.Cobol/Syntax/CobolIds.cs:38`).
- The copybook lookup folds case with `ToUpperInvariant` (`src/CodeAtlas.Analyzers.Cobol/Support/Ord.cs:6`, `src/CodeAtlas.Analyzers.Cobol/Source/SourceState.cs:41`). The long s (U+017F) folds to `S`, so a file named with U+017F in place of S resolves for `COPY SHARED.`. Only files of the work order count, so the match stays inside the repo.
- A hostile `extensions` list lets COBOL claim `.cs`, `.js` or `.json` files, and COBOL then parses them. A `.cs` file in a project, or a `.js` or `.mjs` file, also gets a `file::` node from its owner analyzer (`src/CodeAtlas.Analyzers.CSharp/CSharpAnalyzer.cs:311`, `src/CodeAtlas.Analyzers.Web/JsHttpAnalyzer.cs:55`). The two nodes differ, so the scan gives `scan.node-conflict` and exits 0 (`src/CodeAtlas.Core/Graph.cs:66`, `src/CodeAtlas.Cli/CliApp.cs:320`). A `.json` file has no owner analyzer, so only the extractor changes.
Findings of review round 3 (2026-12-10; the first run ended blocked on F1, see `decisions.md`):
- F1 (BLOCK): PARTLY fixed by run `20261210-cobol-name-fix`, which ended BLOCKED on 2026-12-10. Fixed: names in COBOL source words (program, section, paragraph, data item, SELECT, COPY, CALL target) that carry a stray at any position or a SOFT run between two name characters (see the word rule above). FIXED by run `20261211-cobol-exec-names-fix` (spec review BLOCK B1 of that run): EXEC SQL and EXEC CICS names are read by the separate lexer in `Syntax/ExecFacts.cs` (`Lex`; `ReadTable`; `Cics()`), which now uses the same word rule as the main scanner (see the word rule above; `CobolScanner.IsSoft` and `CobolScanner.IsStray` are internal and shared, with no behavior change in `CobolScanner`): `EXEC SQL SELECT A FROM TAB<U+0001>LE END-EXEC.` gives one external table node with the whole cleaned name `TAB<U+FFFD>LE` and an id with a `~<8 hex>` suffix (no node named `TAB`), and `EXEC CICS LINK PROGRAM(PRO<U+0001>GRAM) END-EXEC.` gives one external program node `PRO<U+FFFD>GRAM` and a `calls` edge from the paragraph. A SOFT run between two name characters is part of the EXEC name; a SOFT run at the edge is white space (`END-EXEC<FF>.` still closes the block). A run of 200,000 SOFT characters inside an EXEC table name scans in linear time and is cut at the 512-character name cap with one `cobol.element-dropped`. Other residual cases are under Known limitations. F2: fixed. The E2E test `CobolE2EHostileSourceTests` now asserts the cleaned names and ids, the absence of the cut names and the diagnostic. A real lone surrogate cannot be written into a UTF-8 file, so only the unit test `NameCleaningTests` covers it. Distinct from this F1, the CardDemo pilot F1 (variable EXEC CICS operands gave no fact) is fixed by run `20261211-carddemo-pilot-fixes`; see the EXEC bullet under Known limitations. The pilot F2 (missing `DFH*`/`CMQ*` system copybooks gave `cobol.copy-missing`) is fixed by the same run; see `SystemIncludePrefixes` above.
- Memory: expansion costs about 100 bytes per expanded character, so one root file can reach about 1.7 GB peak RSS (8,000 lines `COPY X REPLACING` of a 2 KB line), above the 1.5 GiB heap budget but below the worker cap of 4 GiB. The 16 Mi character cap and the 48 MiB answer cap always fire first, so `cobol.heap-exceeded` was never reached. It does not grow across root files.
- Copybook lookup does up to `copybookPaths` x `copybookExtensions` (100 x 100) searches per `COPY` or `EXEC SQL INCLUDE`, with no cache. 25,000 missing includes in one file take about 7.6 s; 800,000 over 32 files reach the wall-clock budget. Only the wall clock bounds it.
- When `cobol.deadline-exceeded` fires, the snapshot ID depends on timing (two scans of one repo gave two IDs). Count budgets are stable.
- One unreproduced observation: a first scan of a fresh repo once gave 0 nodes and 1 diagnostic; 25 repeats never showed it again.
- Tests: the resource check in the `REPLACING` match loop (`Source/SourcePreprocessor.cs:227`) has no test (removing it fails 0 tests); the condition `matches.Count > text.Length` (`:222`) is dead; the cut by match count says "a line would grow too much" (`Source/SourceTexts.cs:25`), but the reason is too many matches; no test fills the 100,000-entry caches of `Resolve`.
- CFG007 does not name a bad analyzer id (`src/CodeAtlas.Scanner/RepoConfig.cs:169`, `:174`).
- Scope out: see the list under "What the analyzer reads and emits"; `COPY ... REPLACING` beyond simple pseudo-text, and Linux or Windows case rules beyond ordinal ignore-case, are out of scope.
