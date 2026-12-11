# Contract: frontend analyzer

Layers: **C#** (`src/CodeAtlas.Analyzers.Frontend`) starts one Node process per analyze run, sends a JSON request on stdin, reads one JSON answer on stdout, maps it to UCG nodes and edges. **Node** (`src/CodeAtlas.Analyzers.Frontend/node/analyze.mjs`) parses with the TypeScript compiler API and `@vue/compiler-sfc` and answers in the shape below. ID scheme and fact rules live in Node (one place). Path normalization of HTTP paths lives in C# (`HttpPaths`).

## 1. Files and toolchain

```
src/CodeAtlas.Analyzers.Frontend/
  CodeAtlas.Analyzers.Frontend.csproj   (references Core only; content copy of node/analyze.mjs and node/lib/**/*.mjs to the output dir under node/; NOT node_modules)
  FrontendAnalyzer.cs, NodeRunner.cs, FrontendMapper.cs, FrontendTexts.cs, ToolchainLocator.cs
  node/package.json, node/package-lock.json, node/.gitignore (node_modules), node/analyze.mjs, node/lib/*.mjs, node/test/*.test.mjs
tests/CodeAtlas.Analyzers.Frontend.Tests/
fixtures/vue-ts/
```
`node/package.json`: `"private": true`, `"type": "module"`, dependencies EXACT `typescript` 5.9.3 and `@vue/compiler-sfc` 3.5.47, `"scripts": {"test": "node --test test/"}`. Install: `npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node`. Create the lockfile with `npm install --package-lock-only --ignore-scripts`.

Toolchain order (C#, `ToolchainLocator`): env `CODEATLAS_NODE_MODULES`; `<AppContext.BaseDirectory>/node/node_modules`; `<dir of node binary>/../lib/node_modules`. A candidate counts when `typescript/package.json` exists in it and has a `version`. `@vue/compiler-sfc` is optional (same folder). NEVER look in the scanned repo. Node binary: env `CODEATLAS_NODE`, else `node` on PATH (resolve by scanning PATH, no shell). Minimum Node 18 (`node --version` parsed in C#, run once per process and cached).

## 2. Process protocol (protocol 1)

Command: `<node> --max-old-space-size=3072 <script> ` with the working directory = repo root, environment = host environment plus `NODE_OPTIONS` removed, `NO_COLOR=1`. Stdin: the request, then closed. Stdout: one JSON document, UTF-8, no BOM, `\n` ends it. Stderr: ignored except a capped tail (4 KiB) for diagnostics.

Request:
```json
{ "protocol": 1, "repoRoot": "/abs/path", "toolchainDir": "/abs/node_modules",
  "files": [ { "path": "src/a.ts", "language": "typescript" }, { "path": "src/A.vue", "language": "vue" } ],
  "limits": { "maxFileBytes": 1048576, "maxFiles": 20000, "maxCalls": 20000, "maxDiagnosticsPerCode": 200 } }
```
`files` are the repo-relative NFC paths of the work order whose language is `typescript` or `vue`, sorted ordinally. Node reads the files itself with `repoRoot`.

Answer:
```json
{ "protocol": 1, "typescript": "5.9.3", "vueSfc": "3.5.47",
  "nodes": [ { "id": "...", "kind": "file|type|callable|field|property|external|callsite", "name": "...",
               "span": { "path": "src/a.ts", "l1": 1, "c1": 1, "l2": 3, "c2": 2 } | null, "facets": { "ts.kind": "class" } } ],
  "edges": [ { "from": "...", "to": "...", "kind": "contains|declares|inherits|implements|calls|references|depends_on",
               "confidence": "exact|heuristic|unresolved", "facets": {} } ],
  "calls": [ { "path": "src/a.ts", "span": { "l1": 6, "c1": 9, "l2": 6, "c2": 30 }, "method": "GET", "rawPath": "/api/orders/{}" | null, "language": "typescript|vue" } ],
  "diagnostics": [ { "code": "frontend.xxx", "message": "...", "path": "src/a.ts" | null, "line": 1, "column": 1 } ] }
```
Spans are 1-based line and column, `c2` exclusive, in the ORIGINAL file (for a `.vue` file, positions inside the script block map to the original file because Node pads everything outside the script blocks with spaces and newlines). `vueSfc` is null when `@vue/compiler-sfc` is missing. Node never prints anything else on stdout. Exit code 0 on success; any other exit code is a crash.

`calls` carries raw HTTP call sites. `rawPath` is the text of a string literal or a no-substitution or substituted template literal where every `${...}` is replaced by `{}`; null when the first argument is anything else (concatenation, variable, call). `method`: `fetch(url, { method: "POST" })` with a string literal gives that text, otherwise `GET`; `axios.get|post|put|delete|patch` gives the upper-case verb; a `fetch` options object whose `method` is not a literal gives `GET`. Recognized callees: `fetch(...)` and `axios.<verb>(...)` (type arguments allowed, as in `axios.get<Order>("/x")`). `window.fetch`, `$http` and other forms are out of scope. C# turns each into a `callsite` node.

## 3. ID scheme and facts (Node)

| Fact | Node id | kind | name | Facets |
| --- | --- | --- | --- | --- |
| file | `file::<path>` | file | base name | `core.language` = `typescript` or `vue` |
| Vue component (one per `.vue` file) | `vue::<path>` | type | component name: `defineComponent({name})` or `export default { name }` string, else the file base name without extension | `vue.component=true`, `vue.setup=true|false` (has `<script setup>`), `core.language=vue` |
| class, interface, type alias, enum (top level or exported) | `ts::<path>#<Name>` | type | `Name` | `ts.kind=class|interface|type|enum`, `ts.exported=true|false` |
| function declaration, arrow or function expression assigned to a top-level `const`/`let`/`var` | `ts::<path>#<name>` | callable | `name` | `ts.kind=function`, `ts.exported`, `ts.async` |
| method, constructor, method signature | `ts::<path>#<Type>.<name>` (constructor: `<Type>.constructor`) | callable | `<name>` | `ts.kind=method|constructor|signature`, `ts.static`, `ts.async` |
| property or property signature | `ts::<path>#<Type>.<name>` | field | `<name>` | `ts.kind=property` |
| external module | `ext::npm:<package>` (scoped `@a/b`; subpath removed) | external | package | - |
| unresolved import | `ext::module:<specifier>` | external | specifier | - |

- In a `.vue` file the declarations of `<script>` and `<script setup>` use `ts::<path-of-the-.vue-file>#...` with spans in the original file; the component node is `vue::<path>`. A top-level function of `<script setup>` is a callable of the same scheme.
- Overload signatures of one function or method give ONE node (the implementation, or the first signature when there is none). Duplicate ids inside one file (for example a class and a namespace with the same name) are emitted once (first declaration wins).
- Only top-level declarations and members of top-level classes and interfaces are nodes. Local functions, object literal methods and nested classes are not.
- Default export without a name: id fragment `default`.
- `.d.ts` files are skipped (no file node, no diagnostic).

Edges:
- `declares`: for a `.ts` file: file → each top-level type or callable. For a `.vue` file: file → its component `vue::<path>` ONLY; the component → each top-level type and callable of its script (the file does not also declare them). type → each member. All Exact.
- `contains`: file → each `callsite` (C# adds this edge, not Node).
- `depends_on`: file → imported file (static `import`, `export ... from`, dynamic `import("./x")` with a literal; Exact) or file → `ext::npm:<package>` (bare specifier that is not resolved to a repo file; Exact) or file → `ext::module:<specifier>` (relative or alias specifier that does not resolve; Unresolved, plus one diagnostic `frontend.unresolved-import`). `import type` counts. Imports of a `.vue` file resolve to that file.
- `calls`: callable → callable, Exact, when `checker.getResolvedSignature(call).declaration` is a node we emit (also across files). The `from` is the nearest enclosing emitted callable (top-level only); a call at file or script-setup top level has no `from` and gives no edge. Repeated edges are emitted once.
- `references`: callable → type, Exact, for `new X(...)` when the checker resolves `X` to an emitted type. Component tree: component → component, Exact when the tag resolves through an import in the script (`<OrderList/>`, `<order-list/>` and `<orderList/>` all match the identifier `OrderList` by case-insensitive comparison with dashes removed), Heuristic when the tag matches the base name of exactly one other `.vue` file in the repo (facet `vue.resolved=name`), Heuristic edges to every file when several match (facet `vue.candidates=N`). Tags that match nothing (library components, `RouterView`, `el-button`, Vue built-ins) give no edge and no diagnostic.
- `inherits`: class → class, `implements`: class → interface; Exact when the checker resolves the heritage type to an emitted node, otherwise no edge.

Import resolution: the TypeScript module resolution with `moduleResolution: bundler`, `allowJs`, `resolveJsonModule: false`, `paths` and `baseUrl` from the root `tsconfig.json` or `jsconfig.json` (parsed with `ts.parseConfigFileTextToJson`, only these two options; `extends` ignored; an invalid file gives `frontend.tsconfig-invalid` and the defaults). Without `paths`, the alias `@/` maps to `src/`. Plain `.js` files are not in `files` (they stay with the stub), so an import that resolves to a `.js` file gives no edge and no diagnostic.

Compiler options (hermetic): `{ target: ESNext, module: ESNext, moduleResolution: Bundler, noLib: true, noResolve: false, skipLibCheck: true, allowJs: false, checkJs: false, strict: false, noEmit: true, types: [], jsx: Preserve, allowArbitraryExtensions: true, isolatedModules: true }` plus the two options from the tsconfig. The compiler host reads only: files in `files`, the virtual `.vue` script sources, the root `tsconfig.json`/`jsconfig.json`. Every other read (including `node_modules` and lib files) returns "not found". It never reads a path outside `repoRoot` (resolve and check with a `startsWith(repoRoot + sep)` after `realpath`); symlinks to outside files are refused.

## 4. Limits and diagnostics (hostile input)

Node enforces `limits`. A diagnostic has a code, a message in English (texts are data in Node here; C# does NOT translate them), and the path.
| Code | When |
| --- | --- |
| `frontend.source-too-large` | file over `maxFileBytes`: skipped (no file node) |
| `frontend.too-many-files` | more than `maxFiles`: the first `maxFiles` in sorted order are analyzed, one diagnostic |
| `frontend.syntax-error` | the parser reports errors in a file: the file is still analyzed (TypeScript is error tolerant); one diagnostic per file with the first error line and the error count |
| `frontend.vue-parse-error` | `@vue/compiler-sfc` reports errors for a file: facts from the parts that parsed are kept |
| `frontend.vue-no-script` | a `.vue` file has no script block: component node exists, no declarations |
| `frontend.unresolved-import` | see above, capped by `maxDiagnosticsPerCode` then one `frontend.unresolved-import-more` |
| `frontend.too-many-calls` | more than `maxCalls` call sites: the first ones in source order are kept |
| `frontend.tsconfig-invalid` | see above |
| `frontend.file-unreadable` | a file cannot be read (race, permission, outside the repo) |
Every cap has the same pattern: at most `maxDiagnosticsPerCode` diagnostics per code, then one `<code>-more` with the count.
C#-side diagnostics (`FrontendTexts`): `frontend.node-missing`, `frontend.node-too-old`, `frontend.toolchain-missing`, `frontend.vue-compiler-missing` (when `vueSfc` is null or the toolchain has no compiler-sfc and `.vue` files exist: `.vue` files then give file and component nodes only, no declarations), `frontend.node-failed` (exit code not 0 or killed, with the capped stderr tail), `frontend.node-protocol` (stdout not valid JSON, wrong `protocol`, a node or edge that breaks the shape, or over `MaxOutputBytes` = 64 MiB, see section 9 F-C4), `frontend.node-cancelled` is NOT a diagnostic: cancel throws `OperationCanceledException`. On any of these the fragment holds the diagnostic only (plus file nodes only for `frontend.vue-compiler-missing`).

## 5. C# API

```csharp
public sealed record FrontendOptions(string? NodePath = null, string? ToolchainDir = null, string? ScriptPath = null, long MaxOutputBytes = 64L * 1024 * 1024);

public sealed class FrontendAnalyzer : IAnalyzer
{
    public FrontendAnalyzer();                       // default options: locator
    internal FrontendAnalyzer(FrontendOptions options);   // InternalsVisibleTo the test project
    public string Id => "frontend-ts";  public string Version => "0.1.0";
    public bool CanAnalyze(WorkOrder order);         // any file with language typescript or vue
    public GraphFragment Analyze(WorkOrder order, CancellationToken ct = default);
}
```
- `Analyze`: locate node and toolchain (diagnostics when missing), build the request, run `NodeRunner` (stdout and stderr read concurrently, stdin closed after the request, whole process tree killed on cancel and on any early exit path, wait up to 5 s), parse the answer with `System.Text.Json` (strict: reject unknown `kind` and `confidence` values; a bad element makes the whole answer `frontend.node-protocol`), map nodes with `Extractor = "frontend-ts"` and `ExtractorVersion = "0.1.0+ts<typescript>[+vue<vueSfc>]"`, map edges with `Extractor = "frontend-ts"`, add one `callsite` node per `calls` entry with id `callsite::<path>#<l1>:<c1>`, name `<METHOD> <normalized path>`, span, facets `http.method` (`HttpPaths.NormalizeMethod`), `http.path` (`HttpPaths.Normalize(rawPath)`, or the same dynamic text the stub uses when `rawPath` is null or `HttpPaths.IsDynamic`, see `WebTexts.DynamicPath`), `http.dynamic` (`true|false`), `core.language`; plus a `contains` edge file → callsite (Exact). Node and edge lists are sorted by the Core builder; no ordering work in C#.
- Texts in `FrontendTexts`. No literal user-visible string elsewhere in C#.
- Determinism: same repo, same toolchain versions give byte-equal fragments (Node sorts all arrays by id, then by position).

## 6. Node safety

- The main thread starts a `worker_threads` Worker that does the analysis. The main thread polls `process.ppid` every 500 ms and exits the process (code 5) when the parent changed (parent died), so a SIGKILL of the host leaves no node process. The main thread also exits when the Worker ends.
- The Worker has `resourceLimits: { maxOldGenerationSizeMb: 3072 }`. An out-of-memory in the Worker gives exit code 7 with a message on stderr.
- No `eval`, no `child_process`, no network, no `fs` write, no `process.env` read other than `NO_COLOR`.
- `analyze.mjs` loads `typescript` and `@vue/compiler-sfc` with `createRequire(toolchainDir + "/")` only.
- A file that makes the checker run away is stopped by the isolation deadline of the host (worker kill); there is no analyzer-level timeout.

## 7. Fixture `fixtures/vue-ts` (read-only after S0)

See the slice S0 text in RUN.md. Layout: `package.json` (dependencies listed, `"type": "module"`), `tsconfig.json` (`baseUrl: "."`, `paths: {"@/*": ["src/*"]}`), `Api/` (verbatim copy of `fixtures/web-js/Api`), `src/main.ts`, `src/App.vue`, `src/components/OrderList.vue`, `OrderRow.vue` (options API), `OrderDetail.vue`, `src/api/orders.ts`, `src/types.ts`, `src/util/format.ts`, `src/types.d.ts` (skipped), `README.md` with expected facts. The call sites in `src/api/orders.ts` have the same seven calls as `fixtures/web-js/web/app.js` (same expected linker result).

## 8. Tests (red first, real failing assertions)

- Node (`node --test`): each fact rule, each limit and diagnostic, request validation, ppid watcher (spawn the script under a short-lived parent, kill the parent, node gone within 3 s), determinism (two runs byte-equal), hermetic host (a repo containing `node_modules/typescript` is not read; a symlink to an outside file is refused).
- C# unit (no Node needed): `FrontendMapper` with canned JSON answers (every kind, confidence, bad shape cases), `ToolchainLocator` order, `NodeRunner` with a fake node (shell script) for: crash, garbage, oversize, hang killed on cancel, process tree killed (pid check), stderr tail cap.
- C# E2E (real Node; S4): fixture graph equals the README; linker result equals `web-js`; missing toolchain diagnostics (env points to an empty dir); hostile inputs through the real CLI (`scan`, default isolated; the hang case uses `--deadline 5` and a fake node binary named by `CODEATLAS_NODE` that sleeps).

## 9. Amendments after review round 1 (authoritative over sections 1 to 8)

Codes and exits added by the writers (accepted): `frontend.too-deep` (parse stack overflow keeps the file node and skips its declarations; AST over 500 levels skips call, new and heritage edges; a file that fails to parse must NOT stop the type checker for other files, see F-N1). Node exit codes: 1 crash, 2 bad request, 3 missing typescript, 5 parent gone, 7 out of memory. Facets are strings (the C# mapper also accepts bool and number and writes them as text). `property` is an accepted node kind. `frontend.vue-compiler-missing` (C#): TypeScript files are analyzed; each `.vue` file gives ONE `file::<path>` node (`core.language=vue`) and no component node and no declarations (this replaces the two contradicting sentences of section 4). The Node host reports the EXISTENCE (never the content) of `.js`, `.jsx`, `.d.ts` files inside the repo to the module resolver; such imports give no edge and no diagnostic. A node answer holds no duplicate node id and no duplicate edge; the mapper refuses an answer that does.

Changes demanded by review round 1:
- F-N1 (spec, proven): a file that fails to parse (stack overflow) must give an EMPTY source file to the program, so the checker starts and all other files keep their `calls`, `references` and heritage edges. The failing file keeps its file node and gets `frontend.too-deep`. The checker-start failure uses its OWN code `frontend.checker-failed`.
- F-N2 (quality, proven): relative imports of non-code assets (`.css .scss .sass .less .styl .svg .png .jpg .jpeg .gif .webp .avif .ico .bmp .woff .woff2 .ttf .eot .otf .mp3 .mp4 .webm .ogg .wav .json .txt .md .html .wasm .vue?` NO: `.vue` stays code) give NO edge and NO diagnostic. An import that resolves to a repo file that was skipped (too large, too many files, unreadable) gives no edge and the diagnostic message must say so (message text: "does not resolve to an analyzed file"), not "does not resolve to a file of the repository".
- F-N3 (quality, proven): a type and a value with the same name in one file (`export const Foo = ...; export type Foo = ...`) share the id `ts::<path>#Foo`; the first declaration in source order wins, the other is dropped, and the dropped declaration must NOT be registered in the declaration-to-id map (no `calls` edge may end at a node of the wrong kind). Add the diagnostic `frontend.duplicate-symbol` (one per file and id, capped by `maxDiagnosticsPerCode`).
- F-N4 (quality, proven): a bare specifier that does not start with a letter, digit or `@` (`~/x`, `#imports`, `http://x`, `virtual:y`) is NOT an npm package: Unresolved `ext::module:<spec>` plus `frontend.unresolved-import`.
- F-N5 (spec, proven): `implements` only when the target resolves to an INTERFACE node; a class target gives no edge.
- F-N6 (security, proven): budgets inside Node. `limits.deadlineMs` (new request field, default 240000 when absent, C# sends 240000): the worker checks the deadline between files in every phase (parse, import resolution, call and heritage walk); when exceeded it stops, returns what it has and adds `frontend.deadline-exceeded` (once). `paths` in the tsconfig: at most 256 keys (more: ignored with `frontend.tsconfig-invalid`). At most 5,000 imports per file and 200,000 in total (more: skipped, one `frontend.too-many-imports` diagnostic, cap pattern as in section 4). Total source bytes read at most 256 MiB (`limits.maxTotalBytes`, default 268435456; the rest of the files in sorted order are skipped with `frontend.too-much-source`, once). Use one `ts.ModuleResolutionCache` for all resolutions.
- F-N7 (security, nit): `parent-watcher` exits at once when the parent pid at start is 1.
- F-N8 (spec): Node tests that need the toolchain fail with the message `Run: npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node` when typescript cannot be loaded. A Node test asserts `typescript` version equals the pinned `5.9.3` (the code reads the internal `sourceFile.parseDiagnostics`; a version bump must fail loudly).
- F-C1 (security, proven): the node binary path must be absolute. `ToolchainLocator.FindNode` skips non-rooted PATH entries; a relative `CODEATLAS_NODE` is treated as missing; `Process.Start` receives `Path.GetFullPath`. Test: a repo (working directory) with a planted `bin/node` script and `PATH=bin:...` must never run it (marker file absent).
- F-C2 (security, proven): `FrontendMapper` strips control characters (C0, C1, DEL, and U+2028/2029) from every id, name, path, facet key and value, and message (replace each by U+FFFD), and truncates ids and names to 512 chars, messages to 2,048, using ONE helper applied to ids on nodes AND edge ends so references stay consistent. The same helper cleans the stderr tail in `frontend.node-failed`. (`codeatlas diff` printing raw text of other analyzers is a separate follow-up.)
- F-C3 (quality): `ToolchainLocator.MajorVersion` must not cache a failed or timed-out result.
- F-C4 (security): default `MaxOutputBytes` is 64 MiB (not 256 MiB); update the contract text of section 4 accordingly: `frontend.node-protocol` over `MaxOutputBytes`.
- F-C5: `FrontendOptions` gets `NodeDeadlineMs` (default 240000), sent as `limits.deadlineMs`.
- F-T1 (quality, nit): the E2E test `Twenty_thousand_and_one_files...` time limit becomes 180 s (still a failure when exceeded).
Out of scope for this round (recorded as follow-ups): getters and setters and static/instance same-name members; `export default` anonymous and `defineOptions({name})`; namespaces; mixed `lang` values in one `.vue`; a cooperative time check inside a single checker call; Windows tests.

## 10. Amendments after review round 2 (authoritative over sections 1 to 9)

Root cause of both round 2 blocks: ONE dirty name, a long path or a lone surrogate could make the C# mapper refuse the WHOLE answer, so a hostile repo erased every frontend fact. Design rule from now on: **repo text can never make the answer unusable.** The mapper refuses an answer only for protocol breakage that repo text cannot cause (not JSON, wrong `protocol`, a wrong top-level shape, an unknown `kind` or `confidence`, a duplicate id in the RAW Node output).

- G-C1 (both reviews, proven): ONE id helper `Id(text)` in the mapper, applied to every node id, edge end and callsite id. If the text has control characters (C0, C1, DEL, U+2028, U+2029) they become U+FFFD; if the cleaned text is longer than 2,048 chars it is cut to 2,039 chars. In BOTH cases (changed by cleaning or by cutting) the helper appends `~` plus the first 8 hex digits of the SHA-256 of the ORIGINAL text (UTF-8), so two different originals never collide. Unchanged text passes untouched (no suffix). A callsite id keeps its `#<line>:<col>` tail intact: apply the helper to the path part only. Names and messages: cleaned and cut as before (names 512, messages 2,048) without a hash. After cleaning, a duplicate node id or duplicate edge (same text from two different originals cannot happen now) is impossible; a duplicate in the RAW answer still refuses the answer.
- G-C2 (security, proven): the mapper catches `InvalidOperationException` and `ArgumentException` from `GetString` and friends and treats the answer as `frontend.node-protocol` (never a crash). Node must prevent it: G-N1.
- G-N1: every string in the Node answer is made well formed before it is written: lone UTF-16 surrogates become U+FFFD (a small function, no `toWellFormed`, because the minimum Node is 18). Test: `fetch("/x\ud800y")`, a member name and an import specifier with a lone surrogate; the answer parses with a strict UTF-8 JSON reader.
- G-N2 (security, proven): output bounds in Node. `limits.maxAnswerBytes` (new request field; default 50331648 = 48 MiB; C# sends 75 percent of its `MaxOutputBytes`): Node keeps a running estimate of the answer size (id, name and facet lengths plus a fixed overhead per node and edge); when the estimate passes the limit it stops adding nodes and edges, adds ONE `frontend.answer-too-large` diagnostic ("the answer is partial") and, at the end, removes every edge whose `from` or `to` is not in the node set. Also lower `limits.maxTotalBytes` default to 33554432 (32 MiB), in Node and in C# (`FrontendOptions`). Test: a repo of dense generated declarations that exceeds a small `maxAnswerBytes` gives a valid partial answer with the diagnostic and no dangling edge, exit 0.
- G-N3 (spec, proven): an import of a skipped `.vue` file behaves like an import of a skipped `.ts` file (no edge, no external node, the "analyzed file (the file was skipped)" message).
- G-N4 (spec, proven): heritage edges (`inherits`, `implements`) are NOT emitted for a file that is deeper than 500 levels (same rule as calls).
- G-N5 (spec): an exception while resolving ONE call or heritage item in a file adds one `frontend.checker-failed` diagnostic per file (message names the item kind; capped like all codes), not silence.
- G-N6 (security): asset imports are ignored also for alias specifiers (`@/assets/logo.png`, `~/x.svg`); a `?query` or `#hash` suffix is stripped BEFORE resolution for all specifiers (`./x.ts?raw` resolves to `x.ts`, an edge to that file).
- G-N7 (security): the request has `hostPid` (the C# process id of the process that starts Node). At start, Node exits with code 5 when `process.ppid !== hostPid` (parent already gone); without `hostPid` no start check is done. Remove the `ppid === 1` rule. C# sends `Environment.ProcessId`.
- G-C3 (nit): `ToolchainLocator` and `NodeRunner` use `Path.IsPathFullyQualified` instead of `Path.IsPathRooted`.
- G-T1 (spec): fix the vacuous assertion of the F-N3 "type first" test (assert the real edge target kind); add a test that proves the `ModuleResolutionCache` is used (count resolution calls with and without, or assert repeated specifiers resolve once).
- G-E2E (both reviews): E2E tests through the real CLI with real Node, hostile NAMES: two files `a\x01b.ts` and `a\x02b.ts` (create with Python or the shell; if the file system refuses the name, test the path with U+2028 instead); two nested paths longer than 600 chars that differ only after char 512; two 600-char function names in one file; a `.ts` with a lone surrogate in a string literal and in an import specifier; a type and a value with the same name. Each: exit 0, snapshot written, NO `frontend.node-protocol`, no `isolation.worker-crashed`, the unrelated `a.ts` facts present, and the ids still unique. Also a C# unit test per colliding case in `FrontendMapper` (direct canned JSON).
- Follow-ups recorded, not done in this round: a cooperative time check inside one checker call or inside `createProgram`; getters, setters and same-name static and instance members; anonymous default exports; namespaces; mixed `lang` values in one `.vue`; `codeatlas diff` printing raw text from other analyzers.
