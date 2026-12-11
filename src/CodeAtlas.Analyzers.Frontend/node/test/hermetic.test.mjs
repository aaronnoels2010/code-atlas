import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import path from "node:path";
import { analyze, makeRepo, rmRepo, run, buildRequest, ids, diag, edge } from "./helpers.mjs";
import { createCompilerHost } from "../lib/compiler-host.mjs";
import ts from "typescript";

test("a node_modules/typescript of the scanned repo is never loaded or read", () => {
  const { json } = analyze({
    "node_modules/typescript/package.json": '{"name":"typescript","version":"0.0.1","main":"index.js"}',
    "node_modules/typescript/index.js": "throw new Error('hostile toolchain was executed')",
    "node_modules/typescript/index.ts": "export const hostile = 1\n",
    "node_modules/@vue/compiler-sfc/index.js": "throw new Error('hostile sfc was executed')",
    "src/a.ts": "import ts from 'typescript'\nexport const a = 1\n",
  });
  assert.equal(json.typescript, "5.9.3");
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "ext::npm:typescript"), "stays an external, not a repo file");
  assert.ok(!ids(json).some((i) => i.includes("node_modules")));
});

test("a symlink to a file outside the repo is refused", () => {
  const outside = makeRepo({ "secret.ts": "export const secret = 1\n" });
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n" });
  try {
    fs.symlinkSync(path.join(outside, "secret.ts"), path.join(repo, "src/link.ts"));
    const r = run(buildRequest(repo, ["src/a.ts", "src/link.ts"]), { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    assert.deepEqual(ids(r.json), ["file::src/a.ts"]);
    const d = diag(r.json, "frontend.file-unreadable");
    assert.equal(d.length, 1);
    assert.equal(d[0].path, "src/link.ts");
    assert.ok(!r.stdout.includes("secret"));
  } finally {
    rmRepo(repo);
    rmRepo(outside);
  }
});

test("a symlink inside the repo to another repo file is allowed", () => {
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n" });
  try {
    fs.symlinkSync(path.join(repo, "src/a.ts"), path.join(repo, "src/alias.ts"));
    const r = run(buildRequest(repo, ["src/a.ts", "src/alias.ts"]), { cwd: repo });
    assert.deepEqual(ids(r.json).filter((i) => i.startsWith("file::")), ["file::src/a.ts", "file::src/alias.ts"]);
  } finally {
    rmRepo(repo);
  }
});

test("a symlinked directory that points outside the repo is refused", () => {
  const outside = makeRepo({ "x.ts": "export const x = 1\n" });
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n" });
  try {
    fs.symlinkSync(outside, path.join(repo, "linked"));
    const r = run(buildRequest(repo, ["src/a.ts", "linked/x.ts"]), { cwd: repo });
    assert.deepEqual(ids(r.json), ["file::src/a.ts"]);
    assert.equal(diag(r.json, "frontend.file-unreadable").length, 1);
  } finally {
    rmRepo(repo);
    rmRepo(outside);
  }
});

test("compiler host: reads only files of the request, virtual sources and the root tsconfig", () => {
  const repo = makeRepo({
    "src/a.ts": "export const a = 1\n",
    "src/other.ts": "export const other = 1\n",
    "src/legacy.js": "module.exports = 1\n",
    "node_modules/foo/index.ts": "export const foo = 1\n",
    "node_modules/foo/package.json": '{"name":"foo"}',
    "tsconfig.json": "{}",
  });
  try {
    const host = createCompilerHost({
      ts,
      repoRoot: repo,
      files: new Map([[path.join(repo, "src/a.ts"), "export const a = 1\n"]]),
    });
    const abs = (p) => path.join(repo, p);
    assert.equal(host.fileExists(abs("src/a.ts")), true);
    assert.equal(host.readFile(abs("src/a.ts")), "export const a = 1\n");
    assert.equal(host.readFile(abs("src/other.ts")), undefined, "not in the request");
    assert.equal(host.fileExists(abs("src/other.ts")), false);
    assert.equal(host.readFile(abs("node_modules/foo/index.ts")), undefined);
    assert.equal(host.fileExists(abs("node_modules/foo/index.ts")), false);
    assert.equal(host.directoryExists(abs("node_modules/foo")), false);
    assert.equal(host.readFile(abs("node_modules/foo/package.json")), undefined);
    assert.equal(host.readFile(abs("src/legacy.js")), undefined, "content of a plain js file is never read");
    assert.equal(host.fileExists(abs("src/legacy.js")), true, "existence is visible so the import is not reported as unresolved");
    assert.equal(host.readFile(abs("tsconfig.json")), "{}");
    assert.equal(host.readFile("/etc/hosts"), undefined);
    assert.equal(host.fileExists("/etc/hosts"), false);
    assert.equal(host.getSourceFile("/lib.d.ts", ts.ScriptTarget.ESNext), undefined);
    assert.equal(host.getCurrentDirectory(), repo);
    assert.doesNotThrow(() => host.writeFile("/tmp/x", "y"));
    assert.equal(fs.existsSync("/tmp/x"), false, "writeFile is a no-op");
  } finally {
    rmRepo(repo);
  }
});
