# Install CodeAtlas in an AI harness

CodeAtlas gives an AI harness two things: a snapshot of a repository, and an MCP server that answers questions about that snapshot. The server is `codeatlas-query` on stdio. It is a local process: it uses no network and no account.

The harness starts the server. The server reads a snapshot directory that you made first. So the install has three steps: publish, scan, register.

## 1. Publish the CLI

```sh
dotnet publish src/CodeAtlas.Cli -c Release -o "$HOME/.local/share/codeatlas"
```

The result is `CodeAtlas.Cli.dll` plus the runtime files. Use the `.dll` path with `dotnet`, or the apphost `CodeAtlas.Cli` when the publish made one.

Requirements: .NET 10 SDK (`global.json` pins 10.0.300). Check the tree first with `dotnet test CodeAtlas.slnx`.

## 2. Scan a repository

Use one snapshots root for all repositories. Each repository gets its own folder in the root, named after the repository folder.

```sh
export CODEATLAS_SNAPSHOTS="$HOME/.local/share/codeatlas/snapshots"
dotnet "$HOME/.local/share/codeatlas/CodeAtlas.Cli.dll" scan /path/to/repo
```

- Without `--out`, `scan` writes to `$CODEATLAS_SNAPSHOTS/<repo folder name>`. With `--out <dir>`, it writes to `<dir>`.
- Two repositories with the same folder name use the same snapshot folder. Use `--out` for one of them.
- `scan` prints the snapshot ID alone on stdout and a summary on stderr.
- The snapshot holds `graph.jsonl` and `manifest.json`.
- Run `scan` again after the code changes. The server reads snapshots, not the live repository. It reads a rescanned snapshot at the next tool call, so you do not restart the harness.
- The same repo, the same analyzer versions and the same options give the same snapshot ID (`knowledge/workspace.md`, Invariants).

Useful flags: `--in-process` (debug only, no child processes) and `--deadline <seconds>` (1 to 86400, default 300 per analyzer worker).

### References for C# projects

The C# analyzers bind each project against assembly files. Missing assemblies are the main cause of `csharp.unresolved-call` and `csharp.unresolved-base-type` noise. Two things reduce it.

1. Legacy .NET Framework projects (`TargetFrameworkVersion`, for example `v4.8`) bind against the reference assemblies of that framework, not against the .NET runtime that runs the scan. `scan` looks in this order and uses the first folder that holds `mscorlib.dll`:
   - the folder in `CODEATLAS_FRAMEWORK_REFERENCES` (a folder that holds `v4.8`, `v4.7.2` and so on);
   - on Windows, `Program Files (x86)\Reference Assemblies\Microsoft\Framework\.NETFramework`;
   - the NuGet cache, package `microsoft.netframework.referenceassemblies.net48` (and the same for other versions).

   Set `CODEATLAS_FRAMEWORK_REFERENCES=off` to turn this off. When no folder is found, `scan` prints one note on stderr and the framework types stay unresolved.
2. `--references <dir|file>` adds the assemblies of a folder (not its subfolders), or one assembly file, to every C# project. Repeat the option for more. Use it for assemblies that are not in the repository, for example the `bin` folder of a built sibling project. Files that are not .NET assemblies are skipped. A file with the same name as a framework assembly is skipped.

```sh
dotnet CodeAtlas.Cli.dll scan /path/to/repo --references /path/to/bin --references /path/to/Fortis.Framework.dll
```

- The snapshot ID depends on the names and the content hashes of these files, not on their paths. The same files give the same ID on any machine. Without references, the ID is unchanged.
- For each project and each `<Reference Include="...">` that no reference provides, `scan` writes one diagnostic `csharp.reference-not-available`. It names the assembly. Use `list_diagnostics` with this code to see which assemblies to supply. Framework assemblies (`System.*`, `Microsoft.*` and similar) are not reported.
- Measured on a real legacy repository (12 projects, .NET Framework 4.8): 7,684 diagnostics without references, 5,992 with the framework reference assemblies, and 262 when the `bin` folder of a related project is also given.

Optional frontend toolchain. The `frontend-ts` analyzer needs Node and its packages:

```sh
npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node
```

When the CLI directory has no `node/node_modules` copy, set `CODEATLAS_NODE` and `CODEATLAS_NODE_MODULES` in the environment of the harness. Without them the scan still succeeds, but TypeScript and Vue files give `frontend.toolchain-missing` and no facts (`src/CodeAtlas.Analyzers.Frontend/FrontendTexts.cs`).

## 3. Register the MCP server

Register one server for all repositories. The harness must start this command:

```text
dotnet /path/to/CodeAtlas.Cli.dll mcp --snapshot /path/to/snapshots-root
```

The path after `--snapshot` is a directory. It is one of these:

- A snapshots root: every subfolder that holds a `manifest.json` is a snapshot. The snapshot name is the folder name.
- One snapshot directory (it holds `manifest.json` itself). The server serves only that snapshot.

Instead of `--snapshot`, you can set the environment variable `CODEATLAS_SNAPSHOT` or `CODEATLAS_SNAPSHOTS` (`src/CodeAtlas.Cli/CliApp.cs`).

When the root holds more than one snapshot, every tool except `list_snapshots` needs the `snapshot` argument. Call `list_snapshots` first to get the names. When the root holds one snapshot, the argument is optional.

Use absolute paths. The harness may have a different working directory.

Generic stdio config (`mcpServers` shape):

```json
{
  "mcpServers": {
    "codeatlas": {
      "command": "dotnet",
      "args": [
        "/Users/you/.local/share/codeatlas/CodeAtlas.Cli.dll",
        "mcp",
        "--snapshot",
        "/Users/you/.local/share/codeatlas/snapshots"
      ]
    }
  }
}
```

Harness-specific file and key names. Check the harness documentation: these shapes change.

| Harness | File | Key |
| --- | --- | --- |
| OpenCode | `opencode.json` | `mcp` with `type: "local"` and `command` as an array |
| Claude Code | `.mcp.json` or `claude mcp add` | `mcpServers` |
| Cursor | `~/.cursor/mcp.json` | `mcpServers` |
| VS Code / Copilot | `.vscode/mcp.json` | `servers` with `type: "stdio"` |

In the script, `copilot` is an alias for `vscode`. Copilot in JetBrains, Visual Studio and Xcode uses a different config file. Check the Copilot documentation for those editors.

OpenCode example:

```json
{
  "mcp": {
    "codeatlas": {
      "type": "local",
      "command": ["dotnet", "/path/CodeAtlas.Cli.dll", "mcp", "--snapshot", "/path/snapshots"],
      "enabled": true
    }
  }
}
```

The script `scripts/install-mcp.sh` does steps 1 to 3 for you and prints the config. It scans the repository into the snapshots root:

```sh
scripts/install-mcp.sh /path/to/repo [snapshots-root] opencode
```

Run it again for each repository. The printed config is the same each time.

## 4. Verify

1. Start the harness and look for the `codeatlas` server.
2. Call `list_snapshots`. It must show one entry for each scanned repository.
3. Call one more tool, for example `list_entry_points`, `search_symbols` or `get_callers`, with the `snapshot` argument.

The 12 tools are `list_snapshots`, `search_symbols`, `get_symbol`, `get_callers`, `get_callees`, `impact_analysis`, `get_dependencies`, `list_diagnostics`, `diff_snapshots`, `list_entry_points`, `trace_flow` and `find_path` (verified against server version `0.2.0`).

You can also test without a harness:

```sh
printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}' \
  | dotnet /path/CodeAtlas.Cli.dll mcp --snapshot /path/snapshots
```

## Limits and notes

- The server is read-only. It does not change a snapshot and it does not scan. Run `scan` from the CLI.
- The server keeps each snapshot that it has read in memory until it stops.
- List tools page with `limit` (1 to 200, default 50) and `offset`.
- `diff_snapshots` compares the selected snapshot with a second snapshot. Give the second snapshot as a name from `list_snapshots` or as a directory path.
- Analyzer settings come from `.codeatlas.json` at scan time, not at query time. Re-scan after a config change.
- Isolation: `scan` runs each analyzer in a child process. A hang or crash loses only that analyzer's output and gives an `isolation.*` diagnostic. The scan still exits 0 (`knowledge/flows/scan.md`).
