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

```sh
dotnet "$HOME/.local/share/codeatlas/CodeAtlas.Cli.dll" scan /path/to/repo --out /path/to/snapshot
```

- `scan` prints the snapshot ID alone on stdout and a summary on stderr.
- The snapshot holds `graph.jsonl` and `manifest.json`.
- Run `scan` again after the code changes. The server reads the snapshot, not the live repository.
- The same repo, the same analyzer versions and the same options give the same snapshot ID (`knowledge/workspace.md`, Invariants).

Useful flags: `--in-process` (debug only, no child processes) and `--deadline <seconds>` (1 to 86400, default 300 per analyzer worker).

Optional frontend toolchain. The `frontend-ts` analyzer needs Node and its packages:

```sh
npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node
```

When the CLI directory has no `node/node_modules` copy, set `CODEATLAS_NODE` and `CODEATLAS_NODE_MODULES` in the environment of the harness. Without them the scan still succeeds, but TypeScript and Vue files give `frontend.toolchain-missing` and no facts (`src/CodeAtlas.Analyzers.Frontend/FrontendTexts.cs`).

## 3. Register the MCP server

The harness must start this command:

```text
dotnet /path/to/CodeAtlas.Cli.dll mcp --snapshot /path/to/snapshot
```

Instead of `--snapshot`, you can set the environment variable `CODEATLAS_SNAPSHOT` (`src/CodeAtlas.Cli/CliApp.cs`).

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
        "/Users/you/snapshots/my-repo"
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
      "command": ["dotnet", "/path/CodeAtlas.Cli.dll", "mcp", "--snapshot", "/path/snapshot"],
      "enabled": true
    }
  }
}
```

The script `scripts/install-mcp.sh` does steps 1 to 3 for you and prints the config:

```sh
scripts/install-mcp.sh /path/to/repo /path/to/snapshot opencode
```

## 4. Verify

1. Start the harness and look for the `codeatlas` server.
2. Call one tool, for example `list_entry_points`, `search_symbols` or `get_callers`.

The 12 tools are `list_snapshots`, `search_symbols`, `get_symbol`, `get_callers`, `get_callees`, `impact_analysis`, `get_dependencies`, `list_diagnostics`, `diff_snapshots`, `list_entry_points`, `trace_flow` and `find_path` (verified against server version `0.2.0`).

You can also test without a harness:

```sh
printf '%s\n' '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}' \
  | dotnet /path/CodeAtlas.Cli.dll mcp --snapshot /path/snapshot
```

## Limits and notes

- The server is read-only. It does not change the snapshot.
- List tools page with `limit` (1 to 200, default 50) and `offset`.
- `diff_snapshots` compares the served snapshot with a second snapshot directory.
- Analyzer settings come from `.codeatlas.json` at scan time, not at query time. Re-scan after a config change.
- Isolation: `scan` runs each analyzer in a child process. A hang or crash loses only that analyzer's output and gives an `isolation.*` diagnostic. The scan still exits 0 (`knowledge/flows/scan.md`).
