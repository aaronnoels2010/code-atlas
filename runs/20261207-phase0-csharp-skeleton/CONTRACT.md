# Contract between slices (phase 0)

Every slice codes against this file. If this file and a slice prompt disagree, this file wins. A slice that needs a change stops and reports it; it does not edit the contract.

## CodeAtlas.Core (namespace `CodeAtlas.Core`)

All public types are immutable records. No timestamps, no absolute paths and no machine data inside graph types.

```csharp
public enum Confidence { Exact, Heuristic, Unresolved }

public sealed record SourceSpan(string FilePath /* repo-relative, '/' separators */, int StartLine, int StartColumn, int EndLine, int EndColumn);

public static class NodeKinds { public const string Repository="repository", Project="project", File="file", Namespace="namespace", Type="type", Callable="callable", Field="field", Property="property", External="external"; }
public static class EdgeKinds { public const string Contains="contains", Declares="declares", Inherits="inherits", Implements="implements", Calls="calls", References="references", DependsOn="depends_on", CodeBehind="code_behind", HandlesEvent="handles_event"; }

public sealed record Node(string Id, string Kind, string Name, SourceSpan? Span, string Extractor, string ExtractorVersion, IReadOnlyDictionary<string,string> Facets);
public sealed record Edge(string From, string To, string Kind, SourceSpan? Span, string Extractor, Confidence Confidence, IReadOnlyDictionary<string,string> Facets);
public sealed record Diagnostic(string Code, string Message, SourceSpan? Span, string Extractor);
public sealed record GraphFragment(IReadOnlyList<Node> Nodes, IReadOnlyList<Edge> Edges, IReadOnlyList<Diagnostic> Diagnostics);
```

- `SymbolId.Create(string scheme, string package, params string[] descriptors)` returns `"{scheme}:{package}:{d1}/{d2}/..."`. Scheme for C# is `cs`; for repo files `file`; for projects `proj`; for external (unresolved) symbols `ext`. File IDs are `file::<repo-relative-path>`. Method IDs include the parameter type list, for example `cs:Lib:Lib/Calculator/Add(int,int)`.
- `GraphBuilder`: `Add(GraphFragment)`, `Build()` returns `Graph`. Same Id with equal content is merged. Same Id with different content throws `GraphConflictException`. `Graph` exposes `Nodes` and `Edges` sorted by (Id) and (From, Kind, To, Span) with ordinal comparison, and `Diagnostics` sorted.
- `Snapshot`: `SnapshotWriter.Write(Graph graph, SnapshotInputs inputs, string directory)` returns `SnapshotId`. `SnapshotInputs(IReadOnlyDictionary<string,string> AnalyzerVersions, string ConfigHash, string? CommitSha)`. Files written: `graph.jsonl` (canonical: one JSON object per line, nodes then edges then diagnostics, keys in fixed order, facets sorted by key, UTF-8 without BOM, LF) and `manifest.json` (snapshot ID, schema version `ucg/0`, analyzer versions, config hash, commit, node and edge counts; no timestamps). `SnapshotId` = SHA-256 hex of (canonical `graph.jsonl` bytes + `\n` + canonical analyzer versions and config hash string). Commit SHA is NOT part of the ID. `SnapshotReader.Read(directory)` returns `(Graph, SnapshotManifest)` and verifies the ID, else throws `SnapshotCorruptException`.
- `IGraphQuery` (in-memory implementation `InMemoryGraphQuery(Graph)`): `Node? GetNode(string id)`, `IReadOnlyList<Node> Search(string text, string? kind = null, int limit = 50)` (case-insensitive substring on Name and Id, ordered by Id), `IReadOnlyList<Edge> Callers(string id)`, `IReadOnlyList<Edge> Callees(string id)` (edges of kind `calls`, ordered), `IReadOnlyList<Edge> EdgesFrom(string id, string? kind = null)`, `EdgesTo(string id, string? kind = null)`.
- Analyzer contract: `IAnalyzer { string Id { get; } string Version { get; } bool CanAnalyze(WorkOrder order); GraphFragment Analyze(WorkOrder order); }`, `WorkOrder(string RepoRoot, IReadOnlyList<ScannedFile> Files, IReadOnlyList<ProjectInfo> Projects)`, `ScannedFile(string Path /* repo-relative */, string Language, string ContentHash /* sha256 hex */, long Size)`, `ProjectInfo(string Path /* repo-relative csproj */, string Name, string Kind /* ProjectKinds.* */, bool Legacy, IReadOnlyList<string> SourceFiles, IReadOnlyList<string> ProjectReferences, IReadOnlyList<string> PackageReferences, IReadOnlyDictionary<string,string> Facets)`. `ProjectKinds` holds string constants for the kinds in BRIEF.md.

## CodeAtlas.Scanner (namespace `CodeAtlas.Scanner`)

`RepositoryScanner.Scan(string repoRoot, ScanOptions? options = null)` returns `ScanResult(IReadOnlyList<ScannedFile> Files, IReadOnlyList<ProjectInfo> Projects, IReadOnlyList<Diagnostic> Diagnostics)`, both lists sorted by path (ordinal). Output must not depend on the absolute root path or the file system enumeration order. Language detection by extension (`.cs`->`csharp`, `.aspx/.ascx/.master/.asax/.svc`->`webforms-markup`, `.razor`->`razor`, `.cshtml`->`razor`, `.xaml`->`xaml`, `.csproj`->`msbuild`, others -> `unknown`). Ignored directories: `bin`, `obj`, `node_modules`, `.git`, `.vs`.

## CodeAtlas.Analyzers.CSharp (namespace `CodeAtlas.Analyzers.CSharp`)

`CSharpAnalyzer : IAnalyzer` with `Id = "csharp-roslyn"`. It builds one Roslyn compilation per `ProjectInfo` from its `SourceFiles`. References: the running runtime's core assemblies, plus a `CompilationReference` to the compilation of every project in `ProjectReferences` (build in dependency order; a cycle gives a diagnostic and no crash). No NuGet resolution in phase 0, so types from NuGet or from `System.Web` stay unbound.

Call rules (all deterministic):

1. A call that binds to a method inside the analyzed projects gives a `calls` edge to that method, `Confidence.Exact`.
2. A call that binds to a framework method from the core assemblies (for example `System.Math.Sqrt`) gives a `calls` edge to an `ext:` node, `Confidence.Exact`.
3. A call through an interface member or a virtual or abstract member gives an Exact edge to the declared member, plus one `Heuristic` edge to each implementing or overriding member found in the analyzed projects (class hierarchy analysis).
4. A call that does not bind (missing reference, for example a `System.Web` type) gives a `calls` edge to an `ext:` node named from the syntax text, `Confidence.Unresolved`, and a diagnostic. Never drop it.
5. A top-level-statements program uses the synthesized entry method as the caller; its ID is `cs:<project>:Program/<Main>$(string[])`.

`WebFormsAnalyzer : IAnalyzer` with `Id = "webforms-markup"` handles `webforms-markup` files and adds `code_behind` and `handles_event` edges.

## CodeAtlas.Cli and CodeAtlas.Mcp

CLI commands: `scan <repo> --out <dir>` (prints the snapshot ID alone on stdout, one line), `search <text> --snapshot <dir>`, `callers <id-or-name> --snapshot <dir>`, `callees <id-or-name> --snapshot <dir>`. A name that matches one symbol resolves to it; many matches print the candidates and exit 2. `CodeAtlas.Mcp` exposes `McpQueryServer` over stdio with the tools named in BRIEF.md. It reads a snapshot directory given by `--snapshot` or by the `CODEATLAS_SNAPSHOT` environment variable. Tool results are JSON text, bounded to 50 items, with stable IDs and spans.

## Rules for every slice

- TDD: write a failing test, see it fail, write the smallest code, see it pass, then refactor. Report the red and green output as evidence.
- Touch only the paths listed in your slice. Do not edit `CodeAtlas.slnx`, `global.json` or `Directory.Build.props`.
- Keep user-visible strings (CLI messages, tool descriptions) in one `Resources`-style static class per project, not scattered.
- `TreatWarningsAsErrors` is on. Do not suppress warnings with pragmas without a written reason.
- Return an Output block: slice id, files changed, test command and result, open problems.

## Core as built (orchestrator addendum, 2026-12-07; the source in src/CodeAtlas.Core wins over the sketch above)

- `SnapshotId` is `readonly record struct SnapshotId(string Value)`; `ToString()` returns the hex string.
- `Graph` is a sealed class with `Graph(IEnumerable<Node>, IEnumerable<Edge>, IEnumerable<Diagnostic>)`; it sorts its input. `GraphBuilder.Add` records, and `Build()` throws `GraphConflictException` on conflicting node Ids. Edges with identical full content are de-duplicated; edges that differ in any field are all kept.
- `SnapshotWriter.Write(Graph, SnapshotInputs, string directory)` returns `SnapshotId`. `SnapshotReader.Read(directory)` returns `(Graph, SnapshotManifest)`.
- `IGraphQuery`: `GetNode`, `Search(text, kind?, limit=50)`, `Callers`, `Callees`, `EdgesFrom`, `EdgesTo`. `InMemoryGraphQuery(Graph)`.
- All other types as in the sketch. Read the source for exact signatures.

## Symbol ID convention (shared by all slices)

- Project node: `proj::<repo-relative csproj path>`. File node: `file::<repo-relative path>`.
- Namespace: `cs:<Project>:<A>/<B>` for `A.B`. Type: `cs:<Project>:<A>/<B>/<Type>` (nested types add a segment). Member: `<type id>/<Name>`; methods add `(<param types>)` using Roslyn `MinimallyQualifiedFormat` names with C# keywords, joined by `,` with no spaces, for example `cs:Lib:Lib/Calculator/Add(int,int)`.
- `<Project>` is `ProjectInfo.Name` (the csproj file name without extension).
- External symbol: `ext::<fully qualified display name>`.

## Name resolution (S4 owns it, S5 reuses it)

`CodeAtlas.Mcp.SymbolResolver.Resolve(IGraphQuery query, string text)` returns `IReadOnlyList<Node>`. Rule: if `text` equals a node Id, return that node. Otherwise strip a trailing parameter list from `text`, split on `.`, and return the callable, type and field nodes whose descriptor path (the Id after the second `:`, split on `/`, parameter list removed) ends with those segments. Result is ordered by Id. Example: `Lib.Calculator.Add` resolves to `cs:Lib:Lib/Calculator/Add(int,int)`.

## Fix round 1 decisions (orchestrator, 2026-12-07, after the code-quality review verdict `block`)

- Method IDs now include generic arity and parameter modifiers: `M`1(int)` for `M<T>(int)`; `R(ref int)` for a `ref` parameter (`out `, `in ` likewise). Primitive-only IDs do not change, so the exit-test IDs stay the same. Namespace-qualified parameter types stay minimally qualified in phase 0; an ID collision of different symbols gives the diagnostic `csharp.id-collision` and keeps the first in sorted order. Full qualification is an ADR-002 question.
- Two projects with the same `ProjectInfo.Name`: the project segment of the later one (ordinal path order) becomes `<Name>@<repo-relative dir, '/' replaced by '.'>`, plus the diagnostic `csharp.duplicate-project-name`.
- The analyzer `Version` string carries the runtime core-library version: `0.1.0+rt<Environment.Version>`, so the snapshot ID changes when the binding runtime changes.
- Scanner: never follow symlinks or reparse points, never read non-regular files (diagnostic `SCAN003` per skipped entry); paths are NFC-normalized; XML is loaded with DTD processing prohibited; a ProjectReference that leaves the repo root is dropped with a diagnostic; diagnostic messages never contain absolute paths.
- MCP: one message line is capped at 1 MiB; an oversize line gives JSON-RPC error -32600 and the server skips to the next newline.
- CLI: `mcp` falls back to the `CODEATLAS_SNAPSHOT` environment variable when `--snapshot` is absent. Ctrl+C must stop `scan` at once (no swallowed cancel).
- Deferred, recorded, not fixed now: cancellation inside analyzers (needs `IAnalyzer.Analyze(order, ct)` in Core, an interface change); extra kind signals (Designer, xaml, System.Web, Controllers) go to phase 3; Scanner string class; overload narrowing by a typed parameter list in the resolver.

## Fix round 2 decisions (orchestrator, after the re-review verdict `block`)

- Disk paths. All repo-relative paths in the graph are NFC. On a file system that keeps NFD names the real name differs. `ScanResult` (Scanner) gets `IReadOnlyDictionary<string,string> DiskPaths`: key = NFC repo-relative path, value = on-disk repo-relative path, only for entries where they differ. `WorkOrder` (Core) gets a new LAST optional parameter `IReadOnlyDictionary<string,string>? DiskPaths = null` and a method `string ResolvePath(string repoRelative)` that returns `Path.Combine(RepoRoot, DiskPaths?.GetValueOrDefault(repoRelative) ?? repoRelative)` (with '/' converted for the OS). Both analyzers read every file through `order.ResolvePath(rel)`. The CLI wiring (`new WorkOrder(root, files, projects, scan.DiskPaths)`) is done by the orchestrator after both slices finish.
- Two on-disk entries that normalize to the same NFC path: keep the first (ordinal on the on-disk name), skip the later one, diagnostic `SCAN006`.
- The Scanner must treat `.gitignore` like any other input: not a symlink, a regular file only, size cap 256 KiB, glob regexes built with `RegexOptions.NonBacktracking` plus a match timeout; a timeout means "not ignored" and a diagnostic. Directory enumeration errors (access denied, path too long) give a diagnostic (`SCAN005`, or a new code) and the scan continues.
- Regular-file check: no hard-coded flag values without a fallback. Keep the libc `open` only if every failure (`DllNotFoundException`, `EntryPointNotFoundException`, unknown OS or CPU architecture) falls back to a safe path: read on a worker thread with a 5 s timeout, skip with `SCAN005` on timeout. Constants per OS and architecture (unverified, treat as a hint): macOS O_NONBLOCK 0x4, O_NOFOLLOW 0x100; Linux x86/x64 O_NONBLOCK 0x800, O_NOFOLLOW 0x20000; Linux arm/arm64 O_NONBLOCK 0x800, O_NOFOLLOW 0x8000. Add O_NOFOLLOW where the constants are known.
- Snapshot writing is atomic: write to temp names in the same directory, graph first and manifest last, then rename into place.
- Deferred, recorded: handler recall for `System.Web` event args (phase 3), WebForms compilation cost and shared parse (needs the IAnalyzer change), manifest `commit` and schema bump to `ucg/1`, Windows cloud placeholders, MCP BOM tolerance.
