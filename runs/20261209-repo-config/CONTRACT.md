# Contract: repository config

## Scanner (project `src/CodeAtlas.Scanner`; tests in `tests/CodeAtlas.Scanner.Tests`; user-visible text in `ScannerTexts`)

```csharp
public sealed class RepoConfigException(string code, string message) : Exception(message) { public string Code { get; } = code; }

public sealed record RepoConfig(IReadOnlyList<string> Ignore, IReadOnlyDictionary<string, string> Languages)
{
    public const string FileName = ".codeatlas.json";
    public bool IsEmpty { get; }                 // no ignore rules and no languages
    public string Canonical();                   // "" when IsEmpty; else compact JSON {"ignore":[sorted distinct ordinal],"languages":{sorted by key ordinal}}, an empty section is omitted, no whitespace
    public static RepoConfig? Load(string repoRoot);   // null when the file does not exist; throws RepoConfigException
}

public sealed record ScanOptions(IReadOnlyList<string>? AdditionalIgnoredDirectories = null, RepoConfig? Config = null);
```

### File format
```json
{ "ignore": ["generated", "*.min.js", "/docs/api/**"], "languages": { ".vue": "vue", ".java": "java" } }
```
Both keys are optional. Any other key is an error.

### Rules (code, when it fires)
- CFG001: file is a symlink, not a regular file, or cannot be read.
- CFG002: file larger than 64 KiB.
- CFG003: not valid JSON (comments and trailing commas are not allowed; max depth 8), or the root is not an object, or a duplicate key at any level.
- CFG004: unknown top-level key (message names the key).
- CFG005: `ignore` is not an array of 1 to 200 strings, or an entry is empty after trim, longer than 256 chars, contains a control char or a backslash, or starts with `!` or `#`. Entries are trimmed. An empty array is allowed.
- CFG006: `languages` is not an object of at most 100 entries, a key is not `.` plus 1 to 16 chars of `[a-z0-9]`, a value does not match `^[a-z][a-z0-9-]{0,31}$`, the key is a built-in extension (.cs .js .mjs .ts .tsx .aspx .ascx .master .asax .svc .razor .cshtml .xaml .csproj), or the value is a built-in language name (csharp javascript typescript webforms-markup razor xaml msbuild unknown). An empty object is allowed.

The rule cap is not a config error: ignore rules share the existing cap of 1,000 rules with the root `.gitignore`, and the existing cap diagnostic fires.

### Scan behavior
- `RepositoryScanner.Scan(repo, options)`: when `options.Config` is not null, its `Ignore` entries are added as rules to the same `GitIgnore` instance as the root `.gitignore` rules (same semantics; the rule cap is shared; a rule that cannot compile gives the existing rule diagnostic with the file label `.codeatlas.json`). Refactor `GitIgnore` by extracting a method that adds one rule line with a source label; `Load` calls it. Existing behavior and diagnostics for `.gitignore` stay byte-equal.
- `Languages.ForPath(path, extra)`: the built-in switch first; for `unknown`, look up the lowercase extension in `Config.Languages`. Built-in results never change.
- Determinism: results do not depend on the order of the config entries.

## CLI (project `src/CodeAtlas.Cli`; texts in `CliTexts`)
- `scan`: call `RepoConfig.Load(repo)` before the scan. On `RepoConfigException`: write `CliTexts.ConfigInvalid(code, message)` to stderr, return exit 2, write nothing to `--out`. Pass `new ScanOptions(Config: config)` to `RepositoryScanner.Scan` (replace the `null`).
- Options hash: `CanonicalOptions` unchanged when the config is null or empty; else `CanonicalOptions + ";config=" + config.Canonical()`. The SHA-256 of that text is the config hash that already goes into the snapshot inputs.
- A directory named `.codeatlas.json` gives CFG001 (not a regular file).
- No new flag. Usage text gets no change except one line naming `.codeatlas.json` if the usage text lists scan details (check; otherwise none).

## Tests (red first, real failing assertions)
- Scanner: each CFG code with a case; valid file; `{}` and empty sections give `IsEmpty`; `Canonical()` is the same for reordered, duplicated and differently formatted input; ignore by directory name, name glob, anchored glob, and a file; languages map applies; no config gives the same `ScanResult` as before; the rule cap is shared with `.gitignore`.
- CLI: end to end on a copy of `fixtures/web-js`: no file gives the anchor; `{}` gives the anchor; ignore of `web` removes the JS call sites and the ID changes; reordered config gives the same ID; bad file gives exit 2, CFG code in stderr, the `--out` directory has no snapshot; same under `--in-process`.
