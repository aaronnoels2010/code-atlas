import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

export const nodeDir = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "..");
export const script = path.join(nodeDir, "analyze.mjs");
export const toolchainDir = path.join(nodeDir, "node_modules");

/** Loads typescript from the toolchain. Fails every test file with the install command when it is missing. */
export function loadTypescript() {
  try {
    return createRequire(toolchainDir + "/")("typescript");
  } catch (e) {
    throw new Error(`Run: npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node (typescript cannot be loaded: ${e.message})`);
  }
}
export const ts = loadTypescript();

export const defaultLimits = { maxFileBytes: 1048576, maxFiles: 20000, maxCalls: 20000, maxDiagnosticsPerCode: 200 };

/** Creates a temp repo from a { relPath: content } map and returns its real path. */
export function makeRepo(files = {}) {
  const dir = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "ca-fe-")));
  for (const [rel, content] of Object.entries(files)) {
    const abs = path.join(dir, rel);
    fs.mkdirSync(path.dirname(abs), { recursive: true });
    fs.writeFileSync(abs, content);
  }
  return dir;
}

export function rmRepo(dir) {
  fs.rmSync(dir, { recursive: true, force: true });
}

export function languageOf(p) {
  return p.endsWith(".vue") ? "vue" : "typescript";
}

export function buildRequest(repoRoot, paths, limits = {}) {
  const sorted = [...paths].sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  return {
    protocol: 1,
    repoRoot,
    toolchainDir,
    files: sorted.map((p) => ({ path: p, language: languageOf(p) })),
    limits: { ...defaultLimits, ...limits },
  };
}

/** Runs analyze.mjs with a raw stdin text. */
export function runRaw(stdinText, { cwd, timeoutMs = 120000 } = {}) {
  const t0 = Date.now();
  const r = spawnSync(process.execPath, ["--max-old-space-size=3072", script], {
    input: stdinText,
    cwd: cwd ?? os.tmpdir(),
    encoding: "utf8",
    maxBuffer: 512 * 1024 * 1024,
    timeout: timeoutMs,
    env: { PATH: process.env.PATH, NO_COLOR: "1" },
  });
  return { status: r.status, signal: r.signal, stdout: r.stdout, stderr: r.stderr, ms: Date.now() - t0 };
}

export function run(request, opts) {
  const r = runRaw(JSON.stringify(request), opts);
  if (r.status === 0) r.json = JSON.parse(r.stdout);
  return r;
}

/** Analyzes a map of files in a temp repo. Returns { json, repo, run }. Throws when exit code is not 0. */
export function analyze(files, { limits, extraPaths = [], keep = false, paths } = {}) {
  const repo = makeRepo(files);
  try {
    const list = paths ?? [...Object.keys(files).filter((p) => /\.(ts|mts|cts|tsx|vue)$/.test(p) && !p.includes("node_modules")), ...extraPaths];
    const r = run(buildRequest(repo, list, limits), { cwd: repo });
    if (r.status !== 0) throw new Error(`analyze exit ${r.status}: ${r.stderr}`);
    return { json: r.json, repo, run: r };
  } finally {
    if (!keep) rmRepo(repo);
  }
}

export const ids = (json) => json.nodes.map((n) => n.id);
export const node = (json, id) => json.nodes.find((n) => n.id === id);
export const edges = (json, kind) => json.edges.filter((e) => !kind || e.kind === kind).map((e) => `${e.from} -> ${e.to} [${e.kind}/${e.confidence}]`);
export const edge = (json, from, kind, to) => json.edges.find((e) => e.from === from && e.kind === kind && e.to === to);
export const diag = (json, code) => json.diagnostics.filter((d) => d.code === code);
