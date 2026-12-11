#!/usr/bin/env bash
# Publish CodeAtlas, scan a repository into the snapshots root, and print MCP config for an AI harness.
#
# Usage:
#   install-mcp.sh <repo> [snapshots-root] [harness]
#
#   harness: generic (default), claude, cursor, opencode, vscode, copilot
#
#   copilot is an alias for vscode (.vscode/mcp.json). Copilot in other
#   editors (JetBrains, Visual Studio) uses a different config file.
#
#   The repository is scanned into <snapshots-root>/<repo folder name>.
#   One MCP server serves every snapshot in the root. Run the script again
#   for each repository: the printed config stays the same.
#
# Environment:
#   CODEATLAS_INSTALL_DIR   publish directory (default: ~/.local/share/codeatlas)
#
# The script only prints the config. It does not change a harness config file.
set -euo pipefail

if [ "$#" -lt 1 ]; then
  sed -n '2,13p' "$0" | sed 's/^# \{0,1\}//'
  exit 2
fi

repo="$1"

if [ ! -d "$repo" ]; then
  echo "Not a directory: $repo" >&2
  exit 2
fi

repo_abs="$(cd "$repo" && pwd)"
install_dir="${CODEATLAS_INSTALL_DIR:-$HOME/.local/share/codeatlas}"
snapshots="${2:-$install_dir/snapshots}"
harness="${3:-generic}"
root="$(cd "$(dirname "$0")/.." && pwd)"

command -v dotnet >/dev/null 2>&1 || {
  echo "dotnet not found. Install the .NET 10 SDK." >&2
  exit 1
}

echo "Publishing CodeAtlas to $install_dir" >&2
dotnet publish "$root/src/CodeAtlas.Cli" -c Release -o "$install_dir" --nologo >/dev/null
dll="$install_dir/CodeAtlas.Cli.dll"

echo "Scanning $repo into $snapshots/$(basename "$repo_abs")" >&2
CODEATLAS_SNAPSHOTS="$snapshots" dotnet "$dll" scan "$repo" >&2

echo "MCP config:" >&2

case "$harness" in
  generic|cursor)
    cat <<JSON
{
  "mcpServers": {
    "codeatlas": {
      "command": "dotnet",
      "args": ["$dll", "mcp", "--snapshot", "$snapshots"]
    }
  }
}
JSON
    ;;
  claude)
    cat <<JSON
{
  "mcpServers": {
    "codeatlas": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["$dll", "mcp", "--snapshot", "$snapshots"]
    }
  }
}
JSON
    ;;
  opencode)
    cat <<JSON
{
  "mcp": {
    "codeatlas": {
      "type": "local",
      "command": ["dotnet", "$dll", "mcp", "--snapshot", "$snapshots"],
      "enabled": true
    }
  }
}
JSON
    ;;
  vscode|copilot)
    cat <<JSON
{
  "servers": {
    "codeatlas": {
      "type": "stdio",
      "command": "dotnet",
      "args": ["$dll", "mcp", "--snapshot", "$snapshots"]
    }
  }
}
JSON
    ;;
  *)
    echo "Unknown harness: $harness (use generic, claude, cursor, opencode, vscode or copilot)" >&2
    exit 2
    ;;
esac
