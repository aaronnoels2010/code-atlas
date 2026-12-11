# Fixture cobol-ibm

Read-only oracle for the COBOL analyzer (`cobol`). See `runs/20261209-cobol-analyzer/CONTRACT.md` sections 3, 4, 5 and 7.
It is a small IBM Enterprise COBOL batch and CICS order-entry system in FIXED format: sequence area columns 1-6, indicator column 7, area A columns 8-11, text to column 72, columns 73-80 are ignored sequence text. There is NO `.codeatlas.json`: the scan runs with the default profile `ibm-enterprise` (`sourceFormat` auto, columns 7/11/72, `D` lines are comments, EXEC SQL and CICS parsed, copybooks in `copy/` with extension `.cpy`).
EXEC SQL and EXEC CICS need a precompiler, so the source is not compilable as is. The column rules were checked by a script (see the slice report).

## 0. How to read this

- Every id follows `runs/20261209-cobol-analyzer/CONTRACT.md` section 4. Paths are repo-relative (the repo root is this folder). Names are upper-case.
- This README is the oracle. It was written by hand from the source files. Only the line and column numbers were computed by a small script that reads the fixture files (it never runs the analyzer). The fixture files are read-only after this slice.
- **Span format** `path:startLine:startColumn-endLine:endColumn`. All numbers are 1-based and count the ORIGINAL file (columns 1 to 80 of a fixed-format line, sequence area included). `endColumn` is EXCLUSIVE (the column after the last character). A multi-line span ends on its last line.
- **Which span each fact carries** (see Decisions): a node carries the span of its NAME token; a `contains` edge carries the span of its `To` node (so it is not repeated in the `contains` tables); a `calls` or `references` edge carries the span of the statement, as defined per construct in the Decisions; a `depends_on` edge carries the span of the `COPY` statement. File nodes and external nodes carry no span.
- Confidence is `Exact` unless the table says `Unresolved`. A facet that is not in a row does not exist on that fact. Facet values are exactly as written in the table.
- A fact of the contract that is not in a table below MUST NOT exist (see section 6). A source construct with no defined fact is listed in section 5 ("no fact expected").

## Decisions (the contract is ambiguous or silent here; the simplest reading was chosen)

1. **Node span** is the name token: the program name after `PROGRAM-ID.`, the name in a section or paragraph header, the name of a data item (`FILLER` for a FILLER). Without a trailing period.
2. **Edge span by construct**: `PERFORM` from the word `PERFORM` to the end of the last target name (`PERFORM A THRU C` ends at `C`; the `3 TIMES`, `UNTIL` and `VARYING` clauses are not in the span). `CALL` from `CALL` to the end of the target (literal or identifier; the `USING` part is not in the span). `GO TO` from `GO` to the end of the first target. `COPY` from `COPY` to the last token before the sentence period (a `REPLACING` clause is inside). `SELECT` from `SELECT` to the last token before the sentence period (it can span lines). Every `EXEC ... END-EXEC` use (SQL, CICS, and `EXEC SQL INCLUDE`) from `EXEC` to the end of `END-EXEC`; several edges from one block share that span.
3. **Copybook files are not parsed on their own.** A file without `PROGRAM-ID` gives its file node and nothing else. Their data items exist only through the including program (ids use the including program path, spans point into the copybook).
4. **COPY chain**: the `depends_on` edge starts at the file that physically holds the `COPY` statement. `file::src/ORDERS.cbl` depends on `copy/ORDREC.cpy`, and `copy/ORDREC.cpy` depends on `copy/DATES.cpy`. There is no transitive edge `ORDERS` to `DATES`.
5. **`EXEC SQL INCLUDE X END-EXEC`** is treated like `COPY X` for the edge only: `depends_on`, facet `cobol.copy=X`, span of the EXEC block. It is NOT expanded: no data item comes from `copy/SQLINC.cpy`.
6. **`COPY ... REPLACING`**: the replacement is applied for names and ids (`:TAG:-CUST-REC` becomes `ORD-CUST-REC`), but the SPAN of a replaced name covers the ORIGINAL text in the copybook (`:TAG:-CUST-REC`, with its original width).
7. **Data item facets**: only present when the clause is in the source. `cobol.level` is the integer without padding (`1`, `5`, `88`, `77`). `cobol.pic` is upper-case without spaces (`S9(7)V99`). `cobol.usage` is the usage word as written (`COMP-3`, `COMP`). `cobol.occurs` is the count (`5`). `cobol.redefines` is the upper-case target name. `cobol.area` always. `cobol.copybook` only for copybook-origin items; for a nested copybook it is the innermost copybook (`ORD-DATE` and its children carry `copy/DATES.cpy`). An 88-level item has no `cobol.pic`; its parent is the item before it.
8. **FILLER ids**: `D:FILLER#<n>`, n = 1-based ordinal among the FILLER siblings of the same parent. No duplicate (non-FILLER) names exist in the fixtures.
9. **PERFORM**: every `calls` edge is Exact. A THRU range gives one edge per paragraph in source order, both ends included, all with `cobol.perform=thru` and the same span. A `PERFORM` of a section gives ONE edge to the section node (no per-paragraph edges). `GO TO` gives a `references` edge, Exact, to the paragraph node, facet `cobol.goto=true`.
10. **CICS**: `LINK` and `XCTL` with a literal give `calls`, Exact, facet `cobol.call=static` only (no `cobol.cics` on a `calls` edge). The target is the program node when the program is in the repo (`AUDITLOG`), else `ext::cics:program:<N>` (`ORDERS2`), still Exact. `READ FILE`, `START TRANSID`, `WRITEQ TD QUEUE` give `references` with `cobol.cics` in lower case (`read`, `start`, `writeq`). Dynamic CICS operands are not in this fixture. `cobol.sql` values are lower case.
11. **SELECT**: `references` from the program node (not from a paragraph) to `ext::cobol:file:<ASSIGN-NAME>`, Exact, facets `cobol.select=<logical name>`, `cobol.organization` and `cobol.access` (upper-case values, only when the clause is present). `FD` gives no edge; its items have `cobol.area=file`.
12. **Comments**: `*` in column 7, `D` in column 7 (profile `debugLines=comment`) and `*>` to the end of the line are comments in this fixed-format profile. Nothing inside them gives a fact.
13. **`CALL WS-PROG-NAME`** is dynamic: the target is the identifier name `ext::cobol:program:WS-PROG-NAME`. The `VALUE 'PRICING'` of the data item is NOT followed (no data flow).
14. **Diagnostics**: the scan emits `cobol.format-detected` only when an `auto` decision differs from the profile default. Here every file is fixed, so none.

## 1. Files

| Path | Role | Parsed as program |
| --- | --- | --- |
| `src/ORDERS.cbl` | main program, 3 sections, 99 lines | yes |
| `src/PRICING.cbl` | called program, paragraphs outside any section, 32 lines | yes |
| `src/AUDITLOG.cbl` | called program, paragraphs outside any section, 30 lines | yes |
| `copy/ORDREC.cpy` | order record, contains `COPY DATES` (the chain) | no (copybook) |
| `copy/DATES.cpy` | date items, copied by `ORDREC` | no (copybook) |
| `copy/CUSTREC.cpy` | customer record with `:TAG:`, copied with `REPLACING` | no (copybook) |
| `copy/SQLINC.cpy` | host variables, used by `EXEC SQL INCLUDE` | no (copybook) |

Deliberate source details (all ordinary COBOL): `src/ORDERS.cbl` line 34-35 is a literal continued with `-` in column 7. Lines 3 and 56 are `*` comment lines, line 58 is a `D` debug line holding a `CALL`, line 45 has an inline `*>` comment holding a `PERFORM`. `COPY NOCOPY1.` on line 38 names a copybook that does not exist.

## 2. Expected nodes

### Files

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `file::src/ORDERS.cbl` | `ORDERS.cbl` | - | - |
| `file::src/PRICING.cbl` | `PRICING.cbl` | - | - |
| `file::src/AUDITLOG.cbl` | `AUDITLOG.cbl` | - | - |
| `file::copy/ORDREC.cpy` | `ORDREC.cpy` | - | - |
| `file::copy/DATES.cpy` | `DATES.cpy` | - | - |
| `file::copy/CUSTREC.cpy` | `CUSTREC.cpy` | - | - |
| `file::copy/SQLINC.cpy` | `SQLINC.cpy` | - | - |

File nodes have no span. Their facets are not specified by the contract: tests assert id, kind and name only.

### Programs

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS` | `ORDERS` | `cobol.kind=program` | `src/ORDERS.cbl:2:20-2:26` |
| `cobol::src/PRICING.cbl#PRICING` | `PRICING` | `cobol.kind=program` | `src/PRICING.cbl:2:20-2:27` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG` | `AUDITLOG` | `cobol.kind=program` | `src/AUDITLOG.cbl:2:20-2:28` |

### Sections

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `MAIN-SECTION` | `cobol.kind=section` | `src/ORDERS.cbl:43:8-43:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | `DB-SECTION` | `cobol.kind=section` | `src/ORDERS.cbl:72:8-72:18` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION` | `CICS-SECTION` | `cobol.kind=section` | `src/ORDERS.cbl:92:8-92:20` |

### Paragraphs

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `MAIN-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:44:8-44:17` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:INIT-PARA` | `INIT-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:55:8-55:17` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-A` | `STEP-A` | `cobol.kind=paragraph` | `src/ORDERS.cbl:60:8-60:14` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-B` | `STEP-B` | `cobol.kind=paragraph` | `src/ORDERS.cbl:62:8-62:14` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-C` | `STEP-C` | `cobol.kind=paragraph` | `src/ORDERS.cbl:64:8-64:14` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CALC-PARA` | `CALC-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:66:8-66:17` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CHECK-PARA` | `CHECK-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:68:8-68:18` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:DONE-PARA` | `DONE-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:70:8-70:17` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-SELECT-PARA` | `DB-SELECT-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:73:8-73:22` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-INSERT-PARA` | `DB-INSERT-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:79:8-79:22` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-UPDATE-PARA` | `DB-UPDATE-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:83:8-83:22` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-DELETE-PARA` | `DB-DELETE-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:88:8-88:22` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` | `CICS-PARA` | `cobol.kind=paragraph` | `src/ORDERS.cbl:93:8-93:17` |
| `cobol::src/PRICING.cbl#PRICING/P:PRICE-PARA` | `PRICE-PARA` | `cobol.kind=paragraph` | `src/PRICING.cbl:26:8-26:18` |
| `cobol::src/PRICING.cbl#PRICING/P:SCAN-PARA` | `SCAN-PARA` | `cobol.kind=paragraph` | `src/PRICING.cbl:31:8-31:17` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG/P:LOG-PARA` | `LOG-PARA` | `cobol.kind=paragraph` | `src/AUDITLOG.cbl:26:8-26:16` |

### Data items (kind `field`)

Program `ORDERS` (27 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC` | `ORDER-REC` | `cobol.level=1`, `cobol.area=file` | `src/ORDERS.cbl:16:12-16:21` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC/D:FD-ORD-KEY` | `FD-ORD-KEY` | `cobol.level=5`, `cobol.pic=X(10)`, `cobol.area=file` | `src/ORDERS.cbl:17:16-17:26` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC/D:FD-ORD-DATA` | `FD-ORD-DATA` | `cobol.level=5`, `cobol.pic=X(70)`, `cobol.area=file` | `src/ORDERS.cbl:18:16-18:27` |
| `cobol::src/ORDERS.cbl#ORDERS/D:REPORT-LINE` | `REPORT-LINE` | `cobol.level=1`, `cobol.pic=X(132)`, `cobol.area=file` | `src/ORDERS.cbl:20:12-20:23` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-COUNT` | `WS-COUNT` | `cobol.level=77`, `cobol.pic=9(4)`, `cobol.area=working-storage` | `src/ORDERS.cbl:22:12-22:20` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-PROG-NAME` | `WS-PROG-NAME` | `cobol.level=77`, `cobol.pic=X(8)`, `cobol.area=working-storage` | `src/ORDERS.cbl:23:12-23:24` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` | `WS-FLAGS` | `cobol.level=1`, `cobol.area=working-storage` | `src/ORDERS.cbl:24:12-24:20` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS` | `WS-STATUS` | `cobol.level=5`, `cobol.pic=X`, `cobol.area=working-storage` | `src/ORDERS.cbl:25:16-25:25` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS/D:ORD-OPEN` | `ORD-OPEN` | `cobol.level=88`, `cobol.area=working-storage` | `src/ORDERS.cbl:26:20-26:28` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS/D:ORD-CLOSED` | `ORD-CLOSED` | `cobol.level=88`, `cobol.area=working-storage` | `src/ORDERS.cbl:27:20-27:30` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:FILLER#1` | `FILLER` | `cobol.level=5`, `cobol.pic=X(3)`, `cobol.area=working-storage` | `src/ORDERS.cbl:28:16-28:22` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA` | `WS-TOTAL-AREA` | `cobol.level=5`, `cobol.area=working-storage` | `src/ORDERS.cbl:29:16-29:29` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA/D:WS-TOTAL` | `WS-TOTAL` | `cobol.level=10`, `cobol.pic=S9(7)V99`, `cobol.usage=COMP-3`, `cobol.area=working-storage` | `src/ORDERS.cbl:30:20-30:28` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA/D:WS-TOTAL-X` | `WS-TOTAL-X` | `cobol.level=10`, `cobol.pic=X(5)`, `cobol.redefines=WS-TOTAL`, `cobol.area=working-storage` | `src/ORDERS.cbl:31:20-31:30` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TABLE` | `WS-TABLE` | `cobol.level=5`, `cobol.pic=9(3)`, `cobol.occurs=5`, `cobol.area=working-storage` | `src/ORDERS.cbl:32:16-32:24` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-MESSAGE` | `WS-MESSAGE` | `cobol.level=1`, `cobol.pic=X(60)`, `cobol.area=working-storage` | `src/ORDERS.cbl:33:12-33:22` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC` | `ORD-REC` | `cobol.level=1`, `cobol.area=working-storage`, `cobol.copybook=copy/ORDREC.cpy` | `copy/ORDREC.cpy:2:12-2:19` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-ID` | `ORD-ID` | `cobol.level=5`, `cobol.pic=9(8)`, `cobol.area=working-storage`, `cobol.copybook=copy/ORDREC.cpy` | `copy/ORDREC.cpy:3:16-3:22` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-AMOUNT` | `ORD-AMOUNT` | `cobol.level=5`, `cobol.pic=S9(7)V99`, `cobol.usage=COMP-3`, `cobol.area=working-storage`, `cobol.copybook=copy/ORDREC.cpy` | `copy/ORDREC.cpy:4:16-4:26` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE` | `ORD-DATE` | `cobol.level=5`, `cobol.area=working-storage`, `cobol.copybook=copy/DATES.cpy` | `copy/DATES.cpy:1:16-1:24` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-YYYY` | `ORD-YYYY` | `cobol.level=10`, `cobol.pic=9(4)`, `cobol.area=working-storage`, `cobol.copybook=copy/DATES.cpy` | `copy/DATES.cpy:2:20-2:28` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-MM` | `ORD-MM` | `cobol.level=10`, `cobol.pic=99`, `cobol.area=working-storage`, `cobol.copybook=copy/DATES.cpy` | `copy/DATES.cpy:3:20-3:26` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-DD` | `ORD-DD` | `cobol.level=10`, `cobol.pic=99`, `cobol.area=working-storage`, `cobol.copybook=copy/DATES.cpy` | `copy/DATES.cpy:4:20-4:26` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC` | `ORD-CUST-REC` | `cobol.level=1`, `cobol.area=working-storage`, `cobol.copybook=copy/CUSTREC.cpy` | `copy/CUSTREC.cpy:2:12-2:26` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC/D:ORD-CUST-ID` | `ORD-CUST-ID` | `cobol.level=5`, `cobol.pic=9(6)`, `cobol.area=working-storage`, `cobol.copybook=copy/CUSTREC.cpy` | `copy/CUSTREC.cpy:3:16-3:29` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC/D:ORD-CUST-NAME` | `ORD-CUST-NAME` | `cobol.level=5`, `cobol.pic=X(30)`, `cobol.area=working-storage`, `cobol.copybook=copy/CUSTREC.cpy` | `copy/CUSTREC.cpy:4:16-4:31` |
| `cobol::src/ORDERS.cbl#ORDERS/D:DFHCOMMAREA` | `DFHCOMMAREA` | `cobol.level=1`, `cobol.pic=X(100)`, `cobol.area=linkage` | `src/ORDERS.cbl:41:12-41:23` |

Program `PRICING` (4 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/PRICING.cbl#PRICING/D:WS-I` | `WS-I` | `cobol.level=77`, `cobol.pic=9(2)`, `cobol.usage=COMP`, `cobol.area=working-storage` | `src/PRICING.cbl:20:12-20:16` |
| `cobol::src/PRICING.cbl#PRICING/D:WS-RATES` | `WS-RATES` | `cobol.level=1`, `cobol.area=working-storage` | `src/PRICING.cbl:21:12-21:20` |
| `cobol::src/PRICING.cbl#PRICING/D:WS-RATES/D:WS-RATE` | `WS-RATE` | `cobol.level=5`, `cobol.pic=9V99`, `cobol.occurs=5`, `cobol.area=working-storage` | `src/PRICING.cbl:22:16-22:23` |
| `cobol::src/PRICING.cbl#PRICING/D:LS-TOTAL` | `LS-TOTAL` | `cobol.level=1`, `cobol.pic=S9(7)V99`, `cobol.usage=COMP-3`, `cobol.area=linkage` | `src/PRICING.cbl:24:12-24:20` |

Program `AUDITLOG` (3 items, listed in expansion order):

| Id | Name | Facets | Span |
| --- | --- | --- | --- |
| `cobol::src/AUDITLOG.cbl#AUDITLOG/D:WS-AUDIT-LINE` | `WS-AUDIT-LINE` | `cobol.level=1`, `cobol.pic=X(80)`, `cobol.area=working-storage` | `src/AUDITLOG.cbl:20:12-20:25` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG/D:LS-WORK` | `LS-WORK` | `cobol.level=1`, `cobol.pic=X(10)`, `cobol.area=local-storage` | `src/AUDITLOG.cbl:22:12-22:19` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG/D:LS-DATA` | `LS-DATA` | `cobol.level=1`, `cobol.pic=X(80)`, `cobol.area=linkage` | `src/AUDITLOG.cbl:24:12-24:19` |

### External nodes

No span, no facets.

| Id | Name |
| --- | --- |
| `ext::cobol:program:MISSING1` | `MISSING1` |
| `ext::cobol:program:WS-PROG-NAME` | `WS-PROG-NAME` |
| `ext::cobol:file:ORDDD` | `ORDDD` |
| `ext::cobol:file:RPTDD` | `RPTDD` |
| `ext::sql:table:ORDERS_T` | `ORDERS_T` |
| `ext::sql:table:CUSTOMERS_T` | `CUSTOMERS_T` |
| `ext::cics:program:ORDERS2` | `ORDERS2` |
| `ext::cics:file:ORDFILE` | `ORDFILE` |
| `ext::cics:transid:ORD2` | `ORD2` |
| `ext::cics:queue:AUDQ` | `AUDQ` |


## 3. Expected edges

### `contains` (all Exact, span = span of the `To` node)

| From | To |
| --- | --- |
| `file::src/ORDERS.cbl` | `cobol::src/ORDERS.cbl#ORDERS` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:INIT-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-A` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-B` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-C` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CALC-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CHECK-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:DONE-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-SELECT-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-INSERT-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-UPDATE-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-DELETE-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION` | `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` |
| `file::src/PRICING.cbl` | `cobol::src/PRICING.cbl#PRICING` |
| `cobol::src/PRICING.cbl#PRICING` | `cobol::src/PRICING.cbl#PRICING/P:PRICE-PARA` |
| `cobol::src/PRICING.cbl#PRICING` | `cobol::src/PRICING.cbl#PRICING/P:SCAN-PARA` |
| `file::src/AUDITLOG.cbl` | `cobol::src/AUDITLOG.cbl#AUDITLOG` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG` | `cobol::src/AUDITLOG.cbl#AUDITLOG/P:LOG-PARA` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC/D:FD-ORD-KEY` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORDER-REC/D:FD-ORD-DATA` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:REPORT-LINE` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-COUNT` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-PROG-NAME` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS/D:ORD-OPEN` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-STATUS/D:ORD-CLOSED` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:FILLER#1` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA/D:WS-TOTAL` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TOTAL-AREA/D:WS-TOTAL-X` |
| `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-FLAGS/D:WS-TABLE` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:WS-MESSAGE` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-ID` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-AMOUNT` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-YYYY` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-MM` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-REC/D:ORD-DATE/D:ORD-DD` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC/D:ORD-CUST-ID` |
| `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC` | `cobol::src/ORDERS.cbl#ORDERS/D:ORD-CUST-REC/D:ORD-CUST-NAME` |
| `cobol::src/ORDERS.cbl#ORDERS` | `cobol::src/ORDERS.cbl#ORDERS/D:DFHCOMMAREA` |
| `cobol::src/PRICING.cbl#PRICING` | `cobol::src/PRICING.cbl#PRICING/D:WS-I` |
| `cobol::src/PRICING.cbl#PRICING` | `cobol::src/PRICING.cbl#PRICING/D:WS-RATES` |
| `cobol::src/PRICING.cbl#PRICING/D:WS-RATES` | `cobol::src/PRICING.cbl#PRICING/D:WS-RATES/D:WS-RATE` |
| `cobol::src/PRICING.cbl#PRICING` | `cobol::src/PRICING.cbl#PRICING/D:LS-TOTAL` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG` | `cobol::src/AUDITLOG.cbl#AUDITLOG/D:WS-AUDIT-LINE` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG` | `cobol::src/AUDITLOG.cbl#AUDITLOG/D:LS-WORK` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG` | `cobol::src/AUDITLOG.cbl#AUDITLOG/D:LS-DATA` |

### `depends_on`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `file::src/ORDERS.cbl` | `file::copy/ORDREC.cpy` | Exact | `cobol.copy=ORDREC` | `src/ORDERS.cbl:36:8-36:19` |
| `file::src/ORDERS.cbl` | `file::copy/CUSTREC.cpy` | Exact | `cobol.copy=CUSTREC` | `src/ORDERS.cbl:37:8-37:51` |
| `file::src/ORDERS.cbl` | `file::copy/SQLINC.cpy` | Exact | `cobol.copy=SQLINC` | `src/ORDERS.cbl:39:12-39:44` |
| `file::copy/ORDREC.cpy` | `file::copy/DATES.cpy` | Exact | `cobol.copy=DATES` | `copy/ORDREC.cpy:5:12-5:22` |

### `calls`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:INIT-PARA` | Exact | `cobol.perform=simple` | `src/ORDERS.cbl:45:12-45:29` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-A` | Exact | `cobol.perform=thru` | `src/ORDERS.cbl:46:12-46:38` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-B` | Exact | `cobol.perform=thru` | `src/ORDERS.cbl:46:12-46:38` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:STEP-C` | Exact | `cobol.perform=thru` | `src/ORDERS.cbl:46:12-46:38` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CALC-PARA` | Exact | `cobol.perform=times` | `src/ORDERS.cbl:47:12-47:29` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:CHECK-PARA` | Exact | `cobol.perform=until` | `src/ORDERS.cbl:48:12-48:30` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION` | Exact | `cobol.perform=simple` | `src/ORDERS.cbl:49:12-49:30` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION` | Exact | `cobol.perform=simple` | `src/ORDERS.cbl:50:12-50:32` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/PRICING.cbl#PRICING` | Exact | `cobol.call=static` | `src/ORDERS.cbl:51:12-51:26` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `ext::cobol:program:MISSING1` | Unresolved | `cobol.call=static` | `src/ORDERS.cbl:52:12-52:27` |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `ext::cobol:program:WS-PROG-NAME` | Unresolved | `cobol.call=dynamic` | `src/ORDERS.cbl:53:12-53:29` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` | `cobol::src/AUDITLOG.cbl#AUDITLOG` | Exact | `cobol.call=static` | `src/ORDERS.cbl:94:12-95:46` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` | `ext::cics:program:ORDERS2` | Exact | `cobol.call=static` | `src/ORDERS.cbl:96:12-96:54` |
| `cobol::src/PRICING.cbl#PRICING/P:PRICE-PARA` | `cobol::src/PRICING.cbl#PRICING/P:SCAN-PARA` | Exact | `cobol.perform=varying` | `src/PRICING.cbl:27:12-27:29` |
| `cobol::src/PRICING.cbl#PRICING/P:PRICE-PARA` | `cobol::src/AUDITLOG.cbl#AUDITLOG` | Exact | `cobol.call=static` | `src/PRICING.cbl:29:12-29:27` |

### `references`

| From | To | Confidence | Facets | Span |
| --- | --- | --- | --- | --- |
| `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:MAIN-PARA` | `cobol::src/ORDERS.cbl#ORDERS/S:MAIN-SECTION/P:DONE-PARA` | Exact | `cobol.goto=true` | `src/ORDERS.cbl:54:12-54:27` |
| `cobol::src/ORDERS.cbl#ORDERS` | `ext::cobol:file:ORDDD` | Exact | `cobol.select=ORDER-FILE`, `cobol.organization=INDEXED`, `cobol.access=DYNAMIC` | `src/ORDERS.cbl:7:12-10:40` |
| `cobol::src/ORDERS.cbl#ORDERS` | `ext::cobol:file:RPTDD` | Exact | `cobol.select=REPORT-FILE`, `cobol.organization=SEQUENTIAL` | `src/ORDERS.cbl:11:12-12:42` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-SELECT-PARA` | `ext::sql:table:ORDERS_T` | Exact | `cobol.sql=select` | `src/ORDERS.cbl:74:12-78:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-SELECT-PARA` | `ext::sql:table:CUSTOMERS_T` | Exact | `cobol.sql=select` | `src/ORDERS.cbl:74:12-78:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-INSERT-PARA` | `ext::sql:table:ORDERS_T` | Exact | `cobol.sql=insert` | `src/ORDERS.cbl:80:12-82:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-UPDATE-PARA` | `ext::sql:table:CUSTOMERS_T` | Exact | `cobol.sql=update` | `src/ORDERS.cbl:84:12-87:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:DB-SECTION/P:DB-DELETE-PARA` | `ext::sql:table:ORDERS_T` | Exact | `cobol.sql=delete` | `src/ORDERS.cbl:89:12-91:20` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` | `ext::cics:file:ORDFILE` | Exact | `cobol.cics=read` | `src/ORDERS.cbl:97:12-98:44` |
| `cobol::src/ORDERS.cbl#ORDERS/S:CICS-SECTION/P:CICS-PARA` | `ext::cics:transid:ORD2` | Exact | `cobol.cics=start` | `src/ORDERS.cbl:99:12-99:52` |
| `cobol::src/AUDITLOG.cbl#AUDITLOG/P:LOG-PARA` | `ext::cics:queue:AUDQ` | Exact | `cobol.cics=writeq` | `src/AUDITLOG.cbl:28:12-29:25` |


Notes: `PERFORM STEP-A THRU STEP-C` (line 46) gives 3 edges. The `COPY NOCOPY1` of line 38 gives NO edge (the member is missing). `EXEC SQL` of `DB-SELECT-PARA` gives two edges because of `FROM ORDERS_T O JOIN CUSTOMERS_T C`. The `EXEC SQL INCLUDE` is the first `EXEC SQL` of the file (line 39); it is a `depends_on`, never a table reference.

## 4. Expected diagnostics

| Code | File | Line | Note |
| --- | --- | --- | --- |
| `cobol.copy-missing` | `src/ORDERS.cbl` | 38 | message names `NOCOPY1` |

That is the only diagnostic (total 1). No `cobol.syntax`, no `cobol.format-detected`, no `cobol.exec-skipped`, no `cobol.literal-unterminated`. The `D` line and the comments are not errors. No `isolation.*` diagnostic.

## 5. No fact expected (constructs without a defined fact)

`MOVE`, `ADD`, `OPEN`, `GOBACK`, `PROCEDURE DIVISION USING`, `COMMAREA(...)`, `INTO(...)`, `RIDFLD(...)`, `VALUE` clauses, `RECORD KEY`, the literal of the continued `VALUE` (no fact about its content), `88` values, host variables in `EXEC SQL` (`:WS-COUNT` and the others), table aliases `O` and `C`, the column names of the SQL.

## 6. Facts that MUST NOT exist

- Any node or edge for `DEBUGPGM` (line 58 is a `D` debug line) or `NOWHERE-PARA` (line 45, after `*>`).
- `file::copy/NOCOPY1.cpy`, `ext::cobol:program:NOCOPY1`, or any `depends_on` for `NOCOPY1`.
- `ext::cics:program:AUDITLOG` (the program is in the repo, the edge goes to its program node), `ext::cobol:program:PRICING`, `ext::cobol:program:AUDITLOG`.
- `ext::cobol:file:ORDER-FILE`, `ext::cobol:file:REPORT-FILE` (the logical names are only facets), `ext::cobol:file:ORDFILE` (the CICS file is `ext::cics:file:ORDFILE`).
- Any data item from `copy/SQLINC.cpy` (`SQL-HOST`, `SQL-ORD-ID`) and any id containing `:TAG:`.
- Any edge from `file::src/ORDERS.cbl` to `file::copy/DATES.cpy` (no transitive edge), and any `depends_on` edge from a paragraph or program node.
- An edge from `ORDERS` to `PRICING` by way of `WS-PROG-NAME` or the value `'PRICING'`.
- A `calls` edge to `ext::cics:*` for `READ`, `START` or `WRITEQ`; a `calls` edge for `GO TO`.
- A paragraph node that is not in the paragraph table, a section node for `PRICING` or `AUDITLOG`.
- Any diagnostic other than the one in section 4.

## 7. Totals

| Item | Count |
| --- | --- |
| nodes | 73 (file 7, program 3, section 3, paragraph 16, data item 34, external 10) |
| edges | 86 (contains 56, depends_on 4, calls 15, references 11) |
| diagnostics | 1 |
