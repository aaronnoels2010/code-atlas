# Scan roots, directory links and the pre-scan report

How to scan more than one directory, how to scan through directory links and UNC shares, and how to see the cost of a scan before it starts. Code: `src/CodeAtlas.Scanner/RepositoryScanner.cs`, `RepoConfig.cs`, `PreScanReport.cs`; `src/CodeAtlas.Cli/CliApp.cs`.

## Extra scan roots

The `<repo>` argument is the main root. Each extra root is read in place. No copy and no link is needed. A root can be a local folder, a mapped drive or a UNC share (`\\server\share\dir`).

Two ways to name a root. Both add to the same list, and a name may not repeat (CFG009 in the file, usage error 2 on the command line):

```
codeatlas scan <repo> --out <dir> --root billing=\\srv\share\billing --root D:\code\shared
```

```json
{ "roots": [ { "name": "billing", "path": "\\\\srv\\share\\billing" } ] }
```

- `--root <name>=<dir>`, or `--root <dir>` when the folder name is a valid root name. A name has 1 to 64 letters, digits, `.`, `_` or `-` and starts with a letter or digit.
- In the file, `path` must be absolute (CFG009 otherwise). At most 32 roots.
- The files of root `billing` appear as `billing/<path>` in the graph. `WorkOrder.ResolvePath` maps them back to the root directory, and `WorkOrder.Roots` carries the map to worker processes.
- Each root has its own `.gitignore`. The `ignore` rules of `.codeatlas.json` apply to every root. A `.csproj` is parsed inside its own root; a project reference to another root is dropped (SCAN004).
- COBOL copybook folders are graph paths, so a root named `copy` is found by the default `copybookPaths`. Otherwise add the root name to `copybookPaths`.
- A missing root stops `scan` with exit 1 and writes nothing, so a share that is down cannot give a snapshot that silently lacks its files. The scanner itself reports SCAN014 and goes on.
- A root name equal to a top-level entry of the main root is SCAN015, and that root is skipped.
- `frontend-ts` reads the main root only. TypeScript, Vue and Angular files of extra roots get `frontend.extra-root-skipped`. The other analyzers read extra roots.
- The roots enter the config hash with their absolute paths, so the snapshot ID of the same code differs when a root path differs.

## Directory links

A directory link (symbolic link or junction) is not scanned by default. It is reported as SCAN003 with the text "Ignored a directory link...", listed in `ScanResult.IgnoredLinks`, and `scan` prints `Ignored N directory link(s)` on stderr.

To scan a link, list it in `.codeatlas.json`:

```json
{ "followLinks": ["shared/lib", "billing/ext"] }
```

- A path is a graph path (an extra root's links start with the root name). `*` follows every directory link.
- The target is walked as a folder at the link path. The target may be outside the root: a followed link is an external root.
- A loop ends the walk of that link with SCAN012. A link loops when its target is a directory being walked, or contains one.
- A missing target is SCAN013. The scan goes on.
- File links, non-link reparse points and other non-regular files are still skipped (SCAN003).
- `frontend-ts` cannot be expected to read files that a followed link brings from outside the main root: its compiler host stays inside the root (not tested).

## Reading speed (network I/O)

The walk lists each directory once and collects the files. A bounded pool then opens, reads and hashes them. This hides the wait of each network read.

- `--io-threads <n>` (1 to 64) sets how many files are read at once. Default: the CPU count (at most 8) for a local root, 8 for a UNC or mapped-drive root. Lower it for a share that throttles.
- Reads use 128 KiB blocks and `SequentialScan` on Windows. The attributes of an entry come from the directory listing, and the scanner opens an entry to read a link target only when the listing says it is a reparse point.
- The result does not depend on the thread count: results are added in walk order, then sorted. A file that cannot be read gives SCAN005 and the other files are kept. The snapshot ID is the same for any `--io-threads`.
- Measured (6,000 files of 20 KiB, this Windows machine, loopback SMB `\\localhost\C$`): UNC 94 s with 1 thread, 13 s with 8 (7x). Local 1.9 s with 1 thread, 0.65 s with 8. Listing alone takes 0.44 s on both. The plateau at 8 to 16 threads is probably the limit of the loopback server. Measure on the real remote share.
- Not done: parallel directory listing (listing was 0.44 s here, but a high-latency share lists slower), asynchronous file APIs (threads give the same overlap), caching copybook content by path and hash (part of the COBOL analyzer, with items 2 and 7).

## Long paths and UNC

.NET adds the `\\?\` prefix when a Windows path is longer than 260 characters, so paths of 300 or more characters scan and read. A project include that is too long to be a path (`PathTooLongException`) is treated as unresolvable instead of stopping the scan. `\\server\share` paths work for `<repo>`, `--root` and `roots`.

## Pre-scan report

`codeatlas scan <repo> --prescan [--root ...] [--in-process]` lists directories and file sizes only. It reads no file content, runs no analyzer and writes nothing, and `--out` is not needed. It prints:

| Line | Meaning |
| --- | --- |
| Files, Total size | every scanned file |
| Roots, Network location | each root with `local`, `network share` (UNC) or `network drive` (mapped drive, Windows only), path, files, bytes. Mounted network folders on Linux and macOS look local |
| Selected extensions | extensions with a known language: language, files, bytes |
| Files read by analyzers | files with a known language, and their bytes |
| Workers | analyzer processes that will run (one at a time), or 0 with `--in-process` |
| Estimated memory | ~96 MiB + 2 KiB per file + 48 MiB for one worker + 6 bytes per analyzed byte. A rough rule, not measured |
| Expected output size | ~6 KB + 1 KB per analyzed file + 3 bytes per analyzed byte. Within about 2x on the fixtures; check it on a large repo |

## Not built (user scope on 2026-12-14)

Parallel COBOL parsing, network I/O batching and caching, progress reports, incremental snapshots, resumable scans and a copybook cache were left out. The brief was items 1, 8 and 9 of the improvement list.
