# Contract for phase 2 (extends runs/20261207-phase0-csharp-skeleton/CONTRACT.md)

Every slice codes against this file and the phase 0 contract. If they disagree, this file wins. A slice that needs a change stops and reports it; it does not edit the contract. The source in `src/` wins over any sketch for signatures that already exist.

## 1. Schema `ucg/1`

- Manifest schema string: `ucg/1`. `SnapshotReader` accepts only `ucg/1`. A `ucg/0` snapshot gives `SnapshotCorruptException` with a message that names both versions.
- New node kinds: `endpoint`, `callsite`. New edge kinds: `exposes`, `consumes`. The kind lists in `NodeKinds` and `EdgeKinds` are the complete allowed sets (`NodeKinds.All`, `EdgeKinds.All` expose them as `IReadOnlySet<string>`).
- Facet keys: `<namespace>.<name>`, regex `^[a-z][a-z0-9]*\.[A-Za-z][A-Za-z0-9_.-]*$`. Namespaces in use: `core` (language-neutral), `dotnet`, `webforms`, `http`, `js`. Renames (all existing facet keys):

| Old | New |
| --- | --- |
| `language` | `core.language` |
| `projectKind` | `dotnet.projectKind` |
| `legacy` | `dotnet.legacy` |
| `typeKind` | `dotnet.typeKind` |
| `accessibility` | `dotnet.accessibility` |
| `methodKind` | `dotnet.methodKind` |
| `synthesized` | `dotnet.synthesized` |
| `dispatch` | `dotnet.dispatch` |
| `targetFramework` | `dotnet.targetFramework` |
| `sdk` | `dotnet.sdk` |
| `control` | `webforms.control` |
| `event` | `webforms.event` |

  Scanner owns `dotnet.targetFramework` and `dotnet.sdk` (it writes them into `ProjectInfo.Facets`). Analyzers own the rest.
- `SchemaValidator` (Core): `static IReadOnlyList<SchemaIssue> Validate(Graph graph)` and `Validate(GraphFragment fragment)`; `record SchemaIssue(string Code, string Message, string Subject)`. The fragment overload skips `UCG002`. Result is sorted by (Code, Subject, Message), ordinal. Codes:

| Code | Rule |
| --- | --- |
| UCG001 | duplicate node Id |
| UCG002 | edge `From` or `To` is not a node Id (graph only) |
| UCG003 | node kind not in `NodeKinds.All` |
| UCG004 | edge kind not in `EdgeKinds.All` |
| UCG005 | a path (span file path, or the path in a `file::` or `proj::` Id) is absolute, has `\`, has a `.` or `..` segment, is empty, or is not NFC |
| UCG006 | span with a line or column below 1, or end before start |
| UCG007 | facet key does not match the regex |
| UCG008 | empty or whitespace Id, Name, Extractor, or edge kind |
| UCG009 | `Confidence` value not defined |

- `SnapshotWriter.Write` does not validate. `scan` (CLI) validates the merged graph before writing; any issue prints one line per issue to stderr as `<code> <subject>: <message>`, exits 1, and writes no snapshot.

## 2. Symbol identity (ADR-002)

- Parameter types in callable IDs are fully qualified: namespace, containing types, generic arguments, arrays, pointers, tuples, `ref/out/in` prefix kept. C# keyword names stay for the special types (`int`, `string`, `object` and the others), so primitive-only IDs do not change (`cs:Lib:Lib/Calculator/Add(int,int)` stays). No `global::` prefix. Nullable annotations are not part of the ID (as today).
- Example: `void Take(A.Foo f)` and `void Take(B.Foo f)` give `.../Take(A.Foo)` and `.../Take(B.Foo)`.
- Both `CSharpAnalyzer` and `WebFormsAnalyzer` build IDs through `SymbolIds`. The WebForms syntax path qualifies a parameter type through its semantic model when it binds, and keeps the written text only when it does not bind (error type). The count and the confidence of `handles_event` edges on `fixtures/csharp-mixed` must not drop.
- `csharp.id-collision` stays for real collisions only.

## 3. Endpoints and call sites (L0 facts)

Shared helper, in Core, written in slice S0: `HttpPaths`.

```csharp
public static class HttpPaths
{
    public static string Normalize(string template);            // see rules
    public static string NormalizeMethod(string? method);        // upper-case; null or empty -> "GET"
    public static bool IsDynamic(string template);               // true when the text has no literal path start
    public static PathMatch Match(string endpointPath, string callPath);
}
public enum PathMatch { None, Exact, Heuristic }
```

Normalize rules, in order: cut at the first `?` or `#`; trim; remove a leading `~/`; replace `\` with nothing special (a `\` makes the template invalid: return the input unchanged and let the caller report); split on `/`; drop empty segments; in every segment replace each `{...}` group (ASP.NET: `{id}`, `{id:int}`, `{id?}`, `{*rest}`) and each `${...}` group (JavaScript template) with `{}` (nesting of `{` inside a `${...}` group is balanced by count, depth cap 8, an unbalanced group stays literal); lower-case all other characters (invariant); join with `/`; prefix `/`. The root path is `/`. Examples: `Api/Orders/{id:int}/` gives `/api/orders/{}`; `/api/orders/${id}/items` gives `/api/orders/{}/items`; `file-{name}.json` gives `/file-{}.json`.

`Match(endpointPath, callPath)`: both inputs are already normalized. Different segment counts give `None`. Per segment pair: equal text gives equal; a segment that is exactly `{}` on either side matches any segment (wildcard); otherwise `None` for the whole path. Result is `Exact` when every pair is equal text; `Heuristic` when at least one pair matched by wildcard against a different text; a pair where both sides are `{}` counts as equal text.

Endpoint node (emitted by `CSharpAnalyzer`):

- Id `endpoint::<METHOD> <normalized path>`, Kind `endpoint`, Name `<METHOD> <normalized path>`, Span null, Extractor `csharp-roslyn`, ExtractorVersion the analyzer version, Facets `http.method`, `http.path` (normalized). Two actions with the same method and normalized path share one node (identical content, so the builder merges it).
- Edge `exposes` from the action's callable Id to the endpoint Id, Confidence Exact, Span = the attribute's span, Facets `http.template` = the composed template before normalization.
- Route composition: `[Route("t")]` on the class and `[HttpGet|HttpPost|HttpPut|HttpDelete|HttpPatch("t")]` or `[Route("t")]` on the action. Class and action templates join with `/`. An action template that starts with `/` or `~/` ignores the class template. A verb attribute without a template uses the class template (or `/` if none). `[Route]` on the action together with a verb attribute: the verb gives the method and the template of the verb attribute, else the `[Route]` template. An action with `[Route]` and no verb attribute gives no endpoint (method unknown) and no diagnostic. Tokens: `[controller]` is the class name without a `Controller` suffix, `[action]` the method name. Applies to public instance methods of classes whose name ends in `Controller` or that carry `[ApiController]`. Attribute matching is by the attribute class name only (with or without the `Attribute` suffix); no binding to ASP.NET types is needed.
- Not in this run: minimal APIs (`MapGet`), `[AcceptVerbs]`, `[HttpGet("t", Name=...)]` named arguments beyond the template, areas, versioning, conventional routing. They are deferred and listed in decisions.md.

Call-site node (emitted by `CodeAtlas.Analyzers.Web`, analyzer Id `js-http-stub`):

- File node `file::<path>` Kind `file` Name = file name, Span null, Facets `core.language` = `javascript`. Edge `contains` from the file to each call site, Exact.
- Call-site Id `callsite::<path>#<line>:<column>` (1-based, of the start of the call expression), Kind `callsite`, Name `<METHOD> <normalized path>`, or `<METHOD> <dynamic>` when the URL is not a literal, Span = the call expression, Facets `http.method`, `http.path` (normalized; `<dynamic>` when dynamic), `http.dynamic` (`true` or `false`), `core.language` = `javascript`. `http.method` is `*` when the method option is present but not a string literal.
- Recognised patterns (everything else is ignored, never guessed): `fetch("lit")`, `` fetch(`tpl ${x}`) ``, `fetch("lit", { method: "POST" })` (a `method:` property with a string literal, any quote style, in the first object literal of the second argument, found by a bounded scan of that argument), `axios.get|post|put|delete|patch("lit" or `tpl`)`. A first argument that is not a string or template literal gives a dynamic call site. An absolute URL (`http://host/path`, `https://...`) uses its path part. A URL that starts with something other than `/` or a scheme (for example `api/x` or a variable) is relative: it is normalized as written (a leading `/` is added).
- Linear-time scanner with a string, template literal, regex-free comment and line-comment state machine; cap 1 MiB per file (diagnostic `web.source-too-large`, file skipped); cap 20,000 call sites per file (diagnostic `web.too-many-calls`, the rest skipped). Template literal `${` nesting depth cap 16 (deeper means dynamic). Only `.js` and `.mjs` files (Scanner language `javascript`) are read. `.ts` files get language `typescript` and are not read.
- Analyzer `Id = "js-http-stub"`, `Version = "0.1.0"`. `CanAnalyze` is true when the work order has a `javascript` file.

## 4. Linker framework and `HttpRouteLinker`

```csharp
public interface ILinker
{
    string Id { get; }
    string Version { get; }
    GraphFragment Link(Graph graph, CancellationToken cancellationToken = default);
}
public static class LinkerRunner
{
    // Runs the linkers in the given order over `graph`; each linker sees the original merged graph plus the fragments of the earlier linkers.
    public static Graph Run(Graph graph, IReadOnlyList<ILinker> linkers, CancellationToken cancellationToken = default);
}
```

- `LinkerRunner.Run` returns a new `Graph` (original plus all fragments, built with `GraphBuilder`). Linker `Id` and `Version` enter the snapshot inputs as `link.<Id>` = `<Version>` next to the analyzer versions (CLI wiring).
- `HttpRouteLinker` (new project `CodeAtlas.Linkers`, namespace `CodeAtlas.Linkers`, `Id = "http-routes"`, `Version = "0.1.0"`, parameterless constructor). Input: nodes of kind `endpoint` (facets `http.method`, `http.path`) and `callsite` (facets `http.method`, `http.path`, `http.dynamic`). Output nodes and edges use Extractor `link:http-routes`.
- For each call site, in Id order:
  - dynamic call site: edge `consumes` to `ext::http <dynamic>` (node kind `external`, created once), Unresolved, Span = the call site's span, diagnostic `link.http-dynamic`.
  - otherwise candidates = endpoints whose method equals the call method (a call method `*` equals any), with `HttpPaths.Match` not `None`.
  - exactly one candidate, `Match` Exact, and call method not `*`: one `consumes` edge to it, Exact.
  - one candidate otherwise, or several candidates: one `consumes` edge to each, Heuristic, Facets `http.candidates` = count.
  - no candidate: edge to `ext::http <METHOD> <normalized path>` (node kind `external`), Unresolved, diagnostic `link.http-no-endpoint`.
  - every `consumes` edge has Span = the call site's span and Facets `http.method` and `http.path` of the call.
- Diagnostic Span = the call site's span; Extractor `link:http-routes`.
- A graph without endpoints and call sites gives an empty fragment.
- Deterministic: iterate nodes in Id order; no clock, no randomness.

## 5. Snapshot diff

```csharp
public sealed record DiffResult(
    IReadOnlyList<string> AddedNodes, IReadOnlyList<string> RemovedNodes,
    IReadOnlyList<NodeChange> ChangedNodes, IReadOnlyList<string> MovedNodes,
    IReadOnlyList<EdgeKey> AddedEdges, IReadOnlyList<EdgeKey> RemovedEdges, IReadOnlyList<EdgeKey> MovedEdges,
    IReadOnlyList<string> AddedDiagnostics, IReadOnlyList<string> RemovedDiagnostics)
{ public bool IsEmpty(bool ignoreMoves); }
public sealed record NodeChange(string Id, IReadOnlyList<string> Fields);   // field names: kind, name, extractor, extractorVersion, facets
public sealed record EdgeKey(string From, string Kind, string To);
public static class SnapshotDiff { public static DiffResult Compare(Graph before, Graph after); }
```

- Node: same Id in both. Content equal ignoring `Span` means unchanged, or `moved` when only the span differs. Else `changed` with the names of the differing fields.
- Edges: group by (From, Kind, To). In each group compare the edges as multisets of their content without span (confidence, extractor, facets). Surplus in `after` are added, surplus in `before` are removed, in order of the content's canonical line. Matched edges whose spans differ are `moved`.
- Diagnostics: keyed by `code|message|extractor`; multiset surplus gives added or removed; span-only differences are ignored (not reported).
- Every list is sorted ordinally; no duplicates inside an EdgeKey list (an edge key appears once per surplus edge).
- `IsEmpty(ignoreMoves)`: every list empty, ignoring `MovedNodes` and `MovedEdges` when `ignoreMoves`.
- CLI `diff <snapshotA> <snapshotB> [--ignore-moves]`: reads both with `SnapshotReader`; prints one line per entry to stdout, in this order of sections and lines: `+ node <id>`, `- node <id>`, `~ node <id> <field,field>`, `> node <id>`, `+ edge <from> <kind> <to>`, `- edge <from> <kind> <to>`, `> edge <from> <kind> <to>`, `+ diag <code|message|extractor>`, `- diag ...`. Exit 0 when empty (after `--ignore-moves`), 1 when a difference exists, 2 for usage errors (the two positionals are required, so the CLI parser accepts two positionals for this command). A snapshot that cannot be read gives exit 1 with a message, no output on stdout.

## 6. Scanner

- `Languages.ForPath`: `.js` and `.mjs` give `javascript`; `.ts` and `.tsx` give `typescript`. Nothing else changes. `.js` files under `node_modules`, `bin`, `obj`, `.git`, `.vs` stay ignored (as today). A JavaScript file is not part of any `ProjectInfo`.
- Scanner facet keys: see the rename table.

## 7. Wiring and order (CLI slice)

- Analyzer list: `CSharpAnalyzer`, `WebFormsAnalyzer`, `JsHttpAnalyzer` (new, in `CodeAtlas.Analyzers.Web`). Linkers: `HttpRouteLinker`. Order in `scan`: scan, analyzers, merge, linkers (`LinkerRunner.Run`), validate, write.
- Existing commands (`search`, `callers`, `callees`, `mcp`) work on `ucg/1`. No new MCP tool.
- Strings stay in the per-project text classes (`CliTexts`, `CoreTexts`, `ScannerTexts`, `Resources`; new projects get their own text class: `WebTexts`, `LinkerTexts`).

## 8. Fixture `fixtures/web-js/` (scaffold slice, read-only afterwards)

- `Api/Api.csproj` (`Microsoft.NET.Sdk.Web`), `Api/Controllers/OrdersController.cs` with `[Route("api/[controller]")]`: `GET` list (`[HttpGet]`), `GET {id:int}` (`[HttpGet("{id:int}")]`), `POST` (`[HttpPost]`), `DELETE {id}` (`[HttpDelete("{id}")]`), `GET new` (`[HttpGet("new")]`, to create a literal-versus-parameter ambiguity with `GET {id:int}`); `Api/Controllers/HealthController.cs` with `[Route("health")]`, `[HttpGet]`; a class `Api/Types/Overloads.cs` with `A.Foo` and `B.Foo` and two `Take` overloads (identity test).
- `web/app.js`: a matched `fetch("/api/orders")`, `` fetch(`/api/orders/${id}`) `` (matches `GET {id:int}`; literal `new` also matches: Heuristic), `fetch("/api/orders", { method: "POST" })`, `axios.delete("/api/orders/" + id)` (dynamic), `fetch("/api/missing")` (unmatched), `fetch("/api/orders/new")` (two candidates, Heuristic), `fetch(url)` (dynamic), plus a call in a comment and in a string (must be ignored).
- A copy of the fixture in another directory must give the same snapshot ID.

## Rules for every slice

- TDD: failing test first, show the failing assertion, smallest code, pass, refactor. Report red and green output.
- Touch only the paths listed in your slice. Do not edit `CodeAtlas.slnx`, `global.json`, `Directory.Build.props` or `fixtures/**`.
- `TreatWarningsAsErrors` is on. No pragma without a written reason.
- New parsing code is linear time and size-capped from the start. Test one hostile input per scanner you write (long line, 100,000 `${`, 100,000 quotes) in under 2 s.
- Return an Output block: slice id, files changed, test command and result, open problems. Do not edit RUN.md.

## Amendments (orchestrator, before group G1)

1. `HttpPaths.Normalize` (as built in S0): the cut at the first `?` or `#` ignores a `?` or `#` inside a balanced `{...}` or `${...}` group, so `{id?}` becomes `{}`. A `\` outside a balanced group returns the input unchanged. A group scan stops at `/` and aborts at nesting depth 9 (the text then stays literal). `Match` treats only an exact `{}` segment as a wildcard (`{}x` against `{}y` is `None`). `IsDynamic` is case-insensitive for the scheme. `NormalizeMethod` trims whitespace; blank gives `GET`.
2. JavaScript call sites: the first argument counts as a literal URL only when the string or template literal is the whole argument. After the closing quote, the next non-whitespace token must be `,` or `)`. Otherwise (for example `"/api/orders/" + id`) the call site is dynamic. `fixtures/web-js/README.md` lists the expected result for every call site; slice D and E tests must match it.
3. Analyzer versions change because normal output changes: `CSharpAnalyzer` and `WebFormsAnalyzer` `Version` becomes `0.2.0+rt<Environment.Version>`. The new regression anchor is recorded by the orchestrator after group G2.
4. The placeholder `AssemblyInfo.cs` files in `src/CodeAtlas.Analyzers.Web` and `src/CodeAtlas.Linkers` may be deleted by slices D and E.
5. Slice A owns `src/CodeAtlas.Core/Model.cs` from now on (S0 is finished). `HttpPaths.cs` and `HttpPathsTests.cs` are frozen.
6. A slice that tests against `fixtures/**` reads them through a path found by walking up from the test assembly to the repo root (see `tests/CodeAtlas.Analyzers.CSharp.Tests/FixtureWorkOrder.cs` for the existing helper pattern). It never writes into `fixtures/**`; it copies the fixture to a temp directory first when a test needs to change a file.

## Fix round 1 decisions (orchestrator, after the quality verdict `block`; findings F1 to F4 reproduced by the orchestrator)

1. `SchemaValidator.IsValidRepoPath(string)` is public (orchestrator edit, already done). It is the single rule for a graph path.
2. Scanner: a file or directory whose repo-relative NFC path fails `IsValidRepoPath` (for example a name with `\` or a `C:x` name on a POSIX file system) is skipped. One diagnostic `SCAN011` per skipped entry, with NO span (the path is not representable) and a message that carries the path text (messages are not validated). Skipping a directory skips its subtree (one diagnostic). The scan continues.
3. CLI `scan`: validator issues are split. Every `UCG002` (dangling edge) is a defect of an analyzer, not of the repository: the edge is dropped and one diagnostic `scan.dangling-edge-dropped` (Extractor `codeatlas-cli`, no span, message names the edge ends) is added per dropped edge, capped at 100 diagnostics (after the cap one extra diagnostic `scan.dangling-edge-dropped-more` carries the number dropped). Any other issue code still prints the issue lines, exits 1 and writes nothing. The validator runs again after the repair and must be clean.
4. C# analyzers: (a) a local function (or any member) whose parent symbol has no emitted node gets its edges from the nearest emitted ancestor (the containing type), never a dangling edge; event accessors are the known case. (b) Route templates: a template argument that is a string literal is used as today; a template argument that is not a literal is resolved with the semantic model (`GetConstantValue`, string constants only); if it still has no value, the attribute gives no endpoint and the diagnostic `csharp.route-nonliteral` (span = the attribute). The same rule applies to a class-level `[Route]`: if a class `[Route]` template cannot be resolved, no endpoint of that class is emitted (one diagnostic per class). (c) Abstract classes and actions with `[NonAction]` give no endpoints. Inheritance of class routes from base controllers is deferred. (d) A `\` anywhere in the composed template gives `csharp.route-invalid` and no endpoint (the earlier rule only checked the start).
5. Linker: at most 16 candidates per call site. A call site with more than 16 candidates gets one Unresolved `consumes` edge to `ext::http <METHOD> <normalized path>` and the diagnostic `link.http-too-many-candidates` (span = the call site). The `http.candidates` facet is not set on that edge.
6. JS stub: a second argument that is present but is not an object literal makes the method `*` (it is unknown), not GET. A `//` or `/* */` comment between the first argument and the options object is skipped.
7. Core: `SnapshotReader` checks the manifest schema string before it reads any other manifest field, so an old `ucg/0` manifest always gives the message that names both versions.
8. CLI nits: a token that starts with a single `-` and is not `-` alone is an unknown option (exit 2, message names that token); the doubled prefix "Cannot read snapshot ...: Cannot read snapshot: ..." is shortened to one prefix, for `diff` and `search`.
9. Deferred and recorded (not in this round): F6 regex desync, F7 `function fetch` shapes, F8 versioned and catch-all routes, F9 stricter path rules, F11 resolver by typed parameter list and callers over `consumes`/`exposes`, inherited controller routes, two conversion operators with the same ID.

## Fix round 2 decisions (orchestrator, after the second quality verdict `block`)

Principle: a scan of untrusted code never aborts because of one graph element. The validator stays the definition of a valid graph; the CLI repairs instead of exiting 1 (this replaces "Fix round 1" item 3 for non-UCG002 codes: UCG003 to UCG009 no longer abort).

1. Core `GraphRepair`:
```csharp
public sealed record RepairNote(string Kind /* "dangling-edge" | "element-dropped" | "element-repaired" */, string Code /* UCG code */, string Subject, string Message);
public static class GraphRepair { public static (Graph Graph, IReadOnlyList<RepairNote> Notes) Repair(Graph graph); }
```
   Rules, per element (use the same per-element checks as `SchemaValidator`; share the code, do not duplicate the rules):
   - node with empty Id, Name, Extractor or Kind (UCG008), unknown kind (UCG003), or a bad path in a `file::` or `proj::` Id (UCG005): drop the node, `element-dropped`.
   - edge with empty kind or Extractor (UCG008), unknown kind (UCG004), undefined Confidence (UCG009), or an endpoint that is not a remaining node (UCG002, checked after the node drops): drop the edge; UCG002 gives `dangling-edge`, the others `element-dropped`.
   - a bad span (UCG005 path or UCG006 range) on a node, edge or diagnostic: keep the element, set `Span` to null, `element-repaired`.
   - a bad facet key (UCG007): remove that facet only, `element-repaired`.
   - diagnostics with empty Code, Message or Extractor (UCG008): drop, `element-dropped`.
   - Result must satisfy `SchemaValidator.Validate(result) == []`. Deterministic: notes sorted by (Kind, Code, Subject, Message), ordinal. One note per element and rule; a repaired element with two problems gives two notes.
   - An edge dropped because its endpoint node was dropped is `dangling-edge`.
2. Core `GraphBuilder.BuildLenient()` returns `(Graph Graph, IReadOnlyList<string> ConflictedIds)`: for a node Id that was added twice with different content, the FIRST added node is kept and the Id is listed once (sorted). `Build()` keeps throwing `GraphConflictException`. The CLI uses `BuildLenient`.
3. CLI `scan`: merge with `BuildLenient`, run linkers, run `GraphRepair.Repair`, convert notes to diagnostics (Extractor `codeatlas-cli`, null span, no machine data): Kind `dangling-edge` gives `scan.dangling-edge-dropped`, `element-dropped` gives `scan.element-dropped`, `element-repaired` gives `scan.element-repaired`, a conflicted node Id gives `scan.node-conflict`. Each of these four categories is capped at 100 diagnostics, then one extra `<code>-more` diagnostic carries the number beyond the cap. Add them to the graph, validate again; a validator issue after repair is a bug: print the issues to stderr, exit 1, write nothing. When at least one note exists, print one stderr line `Repaired N element(s); see diagnostics scan.*.` (text in CliTexts). The existing UCG003 abort test changes (UCG003 now gives `scan.element-dropped` and exit 0); no other CLI behaviour changes. The fixture end-to-end tests (csharp-mixed, web-js) assert that NO `scan.*` repair diagnostic exists.
4. C# analyzers:
   a. C# 14 extension blocks: an implicit extension container type (`INamedTypeSymbol.IsExtension`, or an empty `Name`) gets no type node. Its members are emitted as members of the containing static class (ID `cs:<P>:<Ns>/<StaticClass>/<Member>`), through `SymbolIds.Member` (use the container's `ContainingType` when `member.ContainingType.IsExtension`). Calls to such members resolve to those IDs. A collision (same member name on two receivers) uses the existing `csharp.id-collision`.
   b. Project node Name: when the csproj stem is blank, use the file name (for example `.csproj`); never empty.
   c. WebForms `Inherits` and any external name: when the last segment after `.` is blank, the node Name is the whole external name; Name is never empty (fallback `<unnamed>`).
   d. External nodes (`ext::<name>`) are created by ONE shared helper used by both analyzers, with identical Extractor (`csharp-roslyn`), ExtractorVersion (the C# analyzer version), Name and facets, so two analyzers never conflict. The WebForms analyzer keeps its own extractor ID only for nodes and edges it owns.
   e. Call targets without a node: when the bound target of a call is a method symbol for which the analyzer emits no node (delegate `Invoke`, synthesized record members such as `Equals(R)`, `PrintMembers`, compiler-generated members, anything not declared in source of the analyzed projects), the edge goes to an `ext::` node named by the symbol's fully qualified display string, Confidence Exact, as for other framework members (rule 2 of the phase 0 contract). A delegate invocation `d(1)` and `d.Invoke(1)` give the same edge. No call edge to a nodeless in-project target may remain; test with a sweep over delegates, records, enums, tuples, local functions, extension members and accessors, asserting no dangling edge.
   f. A route template containing a lone surrogate (invalid UTF-16) gives `csharp.route-invalid` and no endpoint.
   g. Controllers: only public, non-nested, non-generic, non-abstract classes, and not `[NonController]`, give endpoints (nits 2 of the review).
5. JS stub: an options object with a computed key (`{["method"]: ...}`) or with a spread AFTER the `method` key (`{method:"POST", ...rest}`) gives method `*`; a spread BEFORE the `method` key keeps the literal method (as today).
6. Deferred and recorded (not in this round): size amplification at the candidate cap, regex constraint with `/`, `[[` escapes, `x-{id}` partial segments, `{**rest}`, `this.axios.get` and `$.get`, area tokens, case-insensitive duplicate file names on macOS.
