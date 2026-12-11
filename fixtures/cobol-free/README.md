# Fixture cobol-free

Read-only oracle for the COBOL analyzer (`cobol`) and for the dialect switch. See `runs/20261209-cobol-analyzer/CONTRACT.md` sections 3, 4, 5 and 7.
It is a tiny invoicing batch in FREE format (no column rules, `*>` comments) plus one FIXED-format file under `legacy/`. Its `.codeatlas.json` changes the dialect in four ways. The same repo is scanned by the tests under four configs (section 0b). Facts below are for the MAIN config (the file `.codeatlas.json` in this folder).

```json
{
  "analyzers": {
    "cobol": {
      "sourceFormat": "free",
      "copybookPaths": [
        "lib"
      ],
      "copybookExtensions": [
        ".cob"
      ],
      "reservedWords": {
        "remove": [
          "TIMEOUT"
        ]
      },
      "overrides": [
        {
          "paths": [
            "legacy/**"
          ],
          "sourceFormat": "fixed"
        }
      ]
    }
  }
}
```

| Setting | Why this fixture needs it |
| --- | --- |
| `sourceFormat: "free"` | `src/*.cbl` are free format. Explicit `free` beats the `>>SOURCE FORMAT` directive (decision F1). |
| `copybookPaths: ["lib"]`, `copybookExtensions: [".cob"]` | the copybooks are `lib/CUSTDATA.cob` and `lib/TAXRATES.cob`. The defaults search `copy` and `src/copybooks` with `.cpy`, `.copy` and the bare name, so they do NOT find them. |
| `reservedWords.remove: ["TIMEOUT"]` | `src/INVOICE.cbl` uses the paragraph name `TIMEOUT`, a reserved word of the default profile (decision F4). |
| `overrides` `legacy/**` fixed | `legacy/OLDREP.cbl` is fixed format with sequence numbers in columns 1-6, but the global format is `free`. |

## 0. How to read this

- Every id follows `runs/20261209-cobol-analyzer/CONTRACT.md` section 4. Paths are repo-relative (the repo root is this folder). Names are upper-case.
- This README is the oracle. It was written by hand from the source files. Only the line and column numbers were computed by a small script that reads the fixture files (it never runs the analyzer). The fixture files are read-only after this slice.
- **Span format** `path:startLine:startColumn-endLine:endColumn`. All numbers are 1-based and count the ORIGINAL file (columns 1 to 80 of a fixed-format line, sequence area included). `endColumn` is EXCLUSIVE (the column after the last character). A multi-line span ends on its last line.
- **Which span each fact carries** (see Decisions): a node carries the span of its NAME token; a `contains` edge carries the span of its `To` node (so it is not repeated in the `contains` tables); a `calls` or `references` edge carries the span of the statement, as defined per construct in the Decisions; a `depends_on` edge carries the span of the `COPY` statement. File nodes and external nodes carry no span.
- Confidence is `Exact` unless the table says `Unresolved`. A facet that is not in a row does not exist on that fact. Facet values are exactly as written in the table.
- A fact of the contract that is not in a table below MUST NOT exist (see section 6). A source construct with no defined fact is listed in section 5 ("no fact expected").

## 0b. The four configs and their outcomes

**MAIN** (the `.codeatlas.json` of this folder): exactly the facts of sections 2 to 6 below. Zero diagnostics.

**A. No `.codeatlas.json`** (profile `ibm-enterprise`, `sourceFormat` auto, default copybook folders and extensions, no reserved-word change, no override). Format detection finds the right format for every program file, so the program facts agree with MAIN except where noted.
- MUST be present: the 3 program nodes, the 5 file nodes, all paragraph nodes EXCEPT `INVOICE/P:TIMEOUT`, the data items `INVOICE/D:WS-TOTAL`, `TAXCALC/D:LS-AMOUNT`, `OLDREP/D:WS-LINE`, and the edges `MAIN-PARA` to `TAXCALC` (call), `MAIN-PARA` to `DONE-PARA` (GO TO), `CALC-PARA` to `ROUND-PARA` (times), `REPORT-PARA` to `INVOICE` (call), all as in MAIN.
- MUST be present: `cobol.copy-missing` at `src/INVOICE.cbl` line 7 (`CUSTDATA`) and at `src/TAXCALC.cbl` line 6 (`TAXRATES`); `cobol.format-detected` (info) for `src/INVOICE.cbl` (decided by the directive) and for `src/TAXCALC.cbl` (decided by the heuristic). `legacy/OLDREP.cbl` gets NO `cobol.format-detected` (it is detected fixed, the profile default). Tests do not assert on notes for `lib/*.cob`.
- MUST be absent: both `depends_on` edges to `lib/`; the data items `CUST-DATA`, `CUST-ID`, `CUST-NAME`, `TAX-RATES`, `TAX-RATE`; the node `INVOICE/P:TIMEOUT`; the edge `MAIN-PARA` to `TIMEOUT`; any `calls` edge whose `from` is `INVOICE/P:TIMEOUT` (without the removal `TIMEOUT.` is not a paragraph header; a `cobol.syntax` diagnostic MAY appear and is not asserted).
- The snapshot ID differs from MAIN.

**B. `{"analyzers":{"cobol":{"sourceFormat":"fixed"}}}`** (every file read as fixed, nothing else changed). The free-format source is read with its first 6 characters as sequence area and the 7th as indicator, so it degrades. The scan MUST still finish with exit 0 and no `isolation.*` diagnostic.
- MUST be present: the 5 file nodes; every fact of `legacy/OLDREP.cbl` exactly as in MAIN (that file really is fixed), except the call to INVOICE, which is Unresolved to `ext::cobol:program:INVOICE` because INVOICE.cbl is not parsed as a program under B.
- MUST be absent: the `calls` edge `CALC-PARA` to `ROUND-PARA` (`PERFORM` starts in column 5, so its last letters sit in the sequence and indicator columns); the `calls` edge `MAIN-PARA` to `TAXCALC` (same reason for `CALL`); the `depends_on` edges to `lib/` (the `COPY` statements start in column 1, with the same problem).
- The full MAIN fact set of the two free files MUST NOT be reproduced. Which diagnostics appear is not asserted. The snapshot ID differs from MAIN and from A.

**C. MAIN without `overrides`** (global `free`, `legacy/OLDREP.cbl` therefore read as free). `legacy/OLDREP.cbl` has numbers in columns 1-6 and `OLDREP01` text in columns 73-80, which the free reader sees as extra words.
- MUST be identical to MAIN: every fact of the four other files (`src/*`, `lib/*`), and the 5 file nodes.
- MUST differ from MAIN: the set of facts and diagnostics whose origin is `legacy/OLDREP.cbl` (tests assert inequality, not the degraded content). The scan finishes with exit 0.
- With the override (MAIN) the file gives exactly the facts in section 2 to 4.

## Decisions (the contract is ambiguous or silent here; the simplest reading was chosen)

The decisions 1 to 13 of `fixtures/cobol-ibm/README.md` apply here unchanged (node span is the name token, edge span per construct, copybook files are not parsed on their own, facet encodings, PERFORM and GO TO edges, comment handling). In addition:

- **F1** An explicit `sourceFormat` (`fixed` or `free`, global or in an override) beats a `>>SOURCE FORMAT` directive. The directive and the heuristic are used only when the effective `sourceFormat` is `auto`. In MAIN the directive in `src/INVOICE.cbl` is therefore just a directive line without effect (it agrees with the config).
- **F2** `cobol.format-detected` (info) is emitted only for a file whose format was decided by `auto` (directive or heuristic) and differs from the format the profile prefers (`fixed` for `ibm-enterprise`). It is emitted at line 1. MAIN has none.
- **F3** `lib/*.cob` have a built-in COBOL extension, so they get file nodes even without a config. They have no `PROGRAM-ID`, so they give nothing else on their own. Without the config they are never found by `COPY` (extension `.cob` is not in the default list).
- **F4** The fixture ASSUMES that `TIMEOUT` is in the default reserved-word table of `ibm-enterprise` (the contract names it in its `reservedWords.remove` example). If the default table does not hold it, this fixture must change the word.
- **F5** A reserved word does not start a paragraph. Without the removal, `TIMEOUT.` is not a paragraph header and its `CALL 'AUDITX'` does not belong to `P:TIMEOUT`.
- **F6** `overrides` match the repo-relative path `legacy/OLDREP.cbl` with the glob `legacy/**`. First matching entry wins.
- **F7** `*` comment line and `*>` inline comment in `legacy/OLDREP.cbl` line 11 and `src/TAXCALC.cbl` line 14 hold a `CALL 'GHOSTPGM'`; no fact comes from them.
- **F8** The unresolved `CALL 'AUDITX'` is Unresolved with `cobol.call=static` and an edge to `ext::cobol:program:AUDITX` (as `MISSING1` in the other fixture).

## 1. Files

| Path | Format | Role |
| --- | --- | --- |
| `.codeatlas.json` | JSON | the MAIN config, not a COBOL file, no node |
| `src/INVOICE.cbl` | free, has `>>SOURCE FORMAT FREE` on line 1 | program `INVOICE`, 18 lines |
| `src/TAXCALC.cbl` | free, NO directive | program `TAXCALC`, 15 lines |
| `lib/CUSTDATA.cob` | free | copybook for `INVOICE` |
| `lib/TAXRATES.cob` | free | copybook for `TAXCALC` |
| `legacy/OLDREP.cbl` | FIXED (override), sequence numbers, text in columns 73-80 | program `OLDREP`, 13 lines |

The programs are small on purpose: this fixture tests configuration, not parsing depth.

## 2. Expected nodes (MAIN config)

### Files

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `file::src/INVOICE.cbl` | `INVOICE.cbl` | - | - |
| `file::src/TAXCALC.cbl` | `TAXCALC.cbl` | - | - |
| `file::legacy/OLDREP.cbl` | `OLDREP.cbl` | - | - |
| `file::lib/CUSTDATA.cob` | `CUSTDATA.cob` | - | - |
| `file::lib/TAXRATES.cob` | `TAXRATES.cob` | - | - |

File nodes have no span. Their facets are not specified by the contract: tests assert id, kind and name only.

### Programs

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/INVOICE.cbl#INVOICE` | `INVOICE` | `cobol.kind=program` | `src/INVOICE.cbl:3:13-3:20` |
| `cobol::src/TAXCALC.cbl#TAXCALC` | `TAXCALC` | `cobol.kind=program` | `src/TAXCALC.cbl:2:13-2:20` |
| `cobol::legacy/OLDREP.cbl#OLDREP` | `OLDREP` | `cobol.kind=program` | `legacy/OLDREP.cbl:2:20-2:26` |

### Sections

None (no program here has a section).

### Paragraphs

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/INVOICE.cbl#INVOICE/P:MAIN-PARA` | `MAIN-PARA` | `cobol.kind=paragraph` | `src/INVOICE.cbl:10:1-10:10` |
| `cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT` | `TIMEOUT` | `cobol.kind=paragraph` | `src/INVOICE.cbl:14:1-14:8` |
| `cobol::src/INVOICE.cbl#INVOICE/P:DONE-PARA` | `DONE-PARA` | `cobol.kind=paragraph` | `src/INVOICE.cbl:16:1-16:10` |
| `cobol::src/TAXCALC.cbl#TAXCALC/P:CALC-PARA` | `CALC-PARA` | `cobol.kind=paragraph` | `src/TAXCALC.cbl:10:1-10:10` |
| `cobol::src/TAXCALC.cbl#TAXCALC/P:ROUND-PARA` | `ROUND-PARA` | `cobol.kind=paragraph` | `src/TAXCALC.cbl:13:1-13:11` |
| `cobol::legacy/OLDREP.cbl#OLDREP/P:REPORT-PARA` | `REPORT-PARA` | `cobol.kind=paragraph` | `legacy/OLDREP.cbl:10:8-10:19` |

### Data items (kind `field`)

Program `INVOICE` (4 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA` | `CUST-DATA` | `cobol.level=1`, `cobol.area=working-storage`, `cobol.copybook=lib/CUSTDATA.cob` | `lib/CUSTDATA.cob:2:4-2:13` |
| `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA/D:CUST-ID` | `CUST-ID` | `cobol.level=5`, `cobol.pic=9(6)`, `cobol.area=working-storage`, `cobol.copybook=lib/CUSTDATA.cob` | `lib/CUSTDATA.cob:3:7-3:14` |
| `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA/D:CUST-NAME` | `CUST-NAME` | `cobol.level=5`, `cobol.pic=X(30)`, `cobol.area=working-storage`, `cobol.copybook=lib/CUSTDATA.cob` | `lib/CUSTDATA.cob:4:7-4:16` |
| `cobol::src/INVOICE.cbl#INVOICE/D:WS-TOTAL` | `WS-TOTAL` | `cobol.level=1`, `cobol.pic=9(5)V99`, `cobol.area=working-storage` | `src/INVOICE.cbl:8:4-8:12` |

Program `TAXCALC` (3 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/TAXCALC.cbl#TAXCALC/D:TAX-RATES` | `TAX-RATES` | `cobol.level=1`, `cobol.area=working-storage`, `cobol.copybook=lib/TAXRATES.cob` | `lib/TAXRATES.cob:2:4-2:13` |
| `cobol::src/TAXCALC.cbl#TAXCALC/D:TAX-RATES/D:TAX-RATE` | `TAX-RATE` | `cobol.level=5`, `cobol.pic=9V99`, `cobol.occurs=3`, `cobol.area=working-storage`, `cobol.copybook=lib/TAXRATES.cob` | `lib/TAXRATES.cob:3:7-3:15` |
| `cobol::src/TAXCALC.cbl#TAXCALC/D:LS-AMOUNT` | `LS-AMOUNT` | `cobol.level=1`, `cobol.pic=9(5)V99`, `cobol.area=linkage` | `src/TAXCALC.cbl:8:4-8:13` |

Program `OLDREP` (1 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::legacy/OLDREP.cbl#OLDREP/D:WS-LINE` | `WS-LINE` | `cobol.level=1`, `cobol.pic=X(40)`, `cobol.area=working-storage` | `legacy/OLDREP.cbl:6:12-6:19` |

### External nodes

No span, no facets.

| Id | Name |
| --- | --- |
| `ext::cobol:program:AUDITX` | `AUDITX` |


## 3. Expected edges (MAIN config)

### `contains` (all Exact, span = span of the `To` node)

| From | To |
| --- | --- |
| `file::src/INVOICE.cbl` | `cobol::src/INVOICE.cbl#INVOICE` |
| `cobol::src/INVOICE.cbl#INVOICE` | `cobol::src/INVOICE.cbl#INVOICE/P:MAIN-PARA` |
| `cobol::src/INVOICE.cbl#INVOICE` | `cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT` |
| `cobol::src/INVOICE.cbl#INVOICE` | `cobol::src/INVOICE.cbl#INVOICE/P:DONE-PARA` |
| `file::src/TAXCALC.cbl` | `cobol::src/TAXCALC.cbl#TAXCALC` |
| `cobol::src/TAXCALC.cbl#TAXCALC` | `cobol::src/TAXCALC.cbl#TAXCALC/P:CALC-PARA` |
| `cobol::src/TAXCALC.cbl#TAXCALC` | `cobol::src/TAXCALC.cbl#TAXCALC/P:ROUND-PARA` |
| `file::legacy/OLDREP.cbl` | `cobol::legacy/OLDREP.cbl#OLDREP` |
| `cobol::legacy/OLDREP.cbl#OLDREP` | `cobol::legacy/OLDREP.cbl#OLDREP/P:REPORT-PARA` |
| `cobol::src/INVOICE.cbl#INVOICE` | `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA` |
| `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA` | `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA/D:CUST-ID` |
| `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA` | `cobol::src/INVOICE.cbl#INVOICE/D:CUST-DATA/D:CUST-NAME` |
| `cobol::src/INVOICE.cbl#INVOICE` | `cobol::src/INVOICE.cbl#INVOICE/D:WS-TOTAL` |
| `cobol::src/TAXCALC.cbl#TAXCALC` | `cobol::src/TAXCALC.cbl#TAXCALC/D:TAX-RATES` |
| `cobol::src/TAXCALC.cbl#TAXCALC/D:TAX-RATES` | `cobol::src/TAXCALC.cbl#TAXCALC/D:TAX-RATES/D:TAX-RATE` |
| `cobol::src/TAXCALC.cbl#TAXCALC` | `cobol::src/TAXCALC.cbl#TAXCALC/D:LS-AMOUNT` |
| `cobol::legacy/OLDREP.cbl#OLDREP` | `cobol::legacy/OLDREP.cbl#OLDREP/D:WS-LINE` |

### `depends_on`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `file::src/INVOICE.cbl` | `file::lib/CUSTDATA.cob` | Exact | `cobol.copy=CUSTDATA` | `src/INVOICE.cbl:7:1-7:14` |
| `file::src/TAXCALC.cbl` | `file::lib/TAXRATES.cob` | Exact | `cobol.copy=TAXRATES` | `src/TAXCALC.cbl:6:1-6:14` |

### `calls`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `cobol::src/INVOICE.cbl#INVOICE/P:MAIN-PARA` | `cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT` | Exact | `cobol.perform=simple` | `src/INVOICE.cbl:11:5-11:20` |
| `cobol::src/INVOICE.cbl#INVOICE/P:MAIN-PARA` | `cobol::src/TAXCALC.cbl#TAXCALC` | Exact | `cobol.call=static` | `src/INVOICE.cbl:12:5-12:19` |
| `cobol::src/INVOICE.cbl#INVOICE/P:TIMEOUT` | `ext::cobol:program:AUDITX` | Unresolved | `cobol.call=static` | `src/INVOICE.cbl:15:5-15:18` |
| `cobol::src/TAXCALC.cbl#TAXCALC/P:CALC-PARA` | `cobol::src/TAXCALC.cbl#TAXCALC/P:ROUND-PARA` | Exact | `cobol.perform=times` | `src/TAXCALC.cbl:11:5-11:23` |
| `cobol::legacy/OLDREP.cbl#OLDREP/P:REPORT-PARA` | `cobol::src/INVOICE.cbl#INVOICE` | Exact | `cobol.call=static` | `legacy/OLDREP.cbl:12:12-12:26` |

### `references`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `cobol::src/INVOICE.cbl#INVOICE/P:MAIN-PARA` | `cobol::src/INVOICE.cbl#INVOICE/P:DONE-PARA` | Exact | `cobol.goto=true` | `src/INVOICE.cbl:13:5-13:20` |


## 4. Expected diagnostics (MAIN config)

None. Total 0.

## 5. No fact expected

`ADD`, `GOBACK`, `USING` lists, `VALUE` clauses, the continued literal of `OLDREP` (line 7-8, a literal continued with `-`), the `>>SOURCE FORMAT FREE` directive line, and every `*>` or `*` comment text.

## 6. Facts that MUST NOT exist (MAIN config)

- Any node or edge for `GHOSTPGM` (comment texts).
- `ext::cobol:program:TAXCALC`, `ext::cobol:program:INVOICE` (both programs are in the repo).
- Any diagnostic (`cobol.copy-missing`, `cobol.syntax`, `cobol.format-detected`, `cobol.exec-skipped`, ...).
- Any data item that does not come from the two copybooks or the three programs listed in section 2.
- Any `depends_on` edge other than the two in section 3.

## 7. Totals (MAIN config)

| Item | Count |
| --- | --- |
| nodes | 23 (file 5, program 3, section 0, paragraph 6, data item 8, external 1) |
| edges | 25 (contains 17, depends_on 2, calls 5, references 1) |
| diagnostics | 0 |
