import fs from "node:fs";
import test from "node:test";
import assert from "node:assert/strict";
import { runRaw, run, buildRequest, makeRepo, rmRepo, toolchainDir } from "./helpers.mjs";

function expectRejected(text, label) {
  const r = runRaw(text);
  assert.notEqual(r.status, 0, `${label}: must fail`);
  assert.equal(r.stdout, "", `${label}: stdout must stay empty`);
  assert.ok(r.stderr.length > 0, `${label}: stderr must explain`);
  return r;
}

test("empty or invalid JSON on stdin is refused with exit code 2", () => {
  assert.equal(expectRejected("", "empty").status, 2);
  assert.equal(expectRejected("{nope", "garbage").status, 2);
  assert.equal(expectRejected("[]", "array").status, 2);
});

test("wrong protocol number is refused", () => {
  const repo = makeRepo();
  try {
    const req = buildRequest(repo, []);
    assert.equal(expectRejected(JSON.stringify({ ...req, protocol: 2 }), "protocol 2").status, 2);
    const { protocol, ...rest } = req;
    assert.equal(expectRejected(JSON.stringify(rest), "no protocol").status, 2);
  } finally {
    rmRepo(repo);
  }
});

test("missing or invalid required fields are refused", () => {
  const repo = makeRepo();
  try {
    const good = buildRequest(repo, []);
    for (const field of ["repoRoot", "toolchainDir", "files"]) {
      const bad = { ...good };
      delete bad[field];
      assert.equal(expectRejected(JSON.stringify(bad), `missing ${field}`).status, 2, field);
    }
    assert.equal(expectRejected(JSON.stringify({ ...good, repoRoot: "relative/path" }), "relative repoRoot").status, 2);
    assert.equal(expectRejected(JSON.stringify({ ...good, toolchainDir: "relative" }), "relative toolchainDir").status, 2);
    assert.equal(expectRejected(JSON.stringify({ ...good, files: "x" }), "files not array").status, 2);
    assert.equal(expectRejected(JSON.stringify({ ...good, files: [{ path: "a.ts", language: "csharp" }] }), "bad language").status, 2);
    assert.equal(expectRejected(JSON.stringify({ ...good, files: [{ language: "typescript" }] }), "file without path").status, 2);
    assert.equal(expectRejected(JSON.stringify({ ...good, limits: { ...good.limits, maxFiles: -1 } }), "negative limit").status, 2);
  } finally {
    rmRepo(repo);
  }
});

test("missing typescript in the toolchain directory fails with exit code 3 and no stdout", () => {
  const repo = makeRepo();
  const empty = makeRepo();
  try {
    const r = expectRejected(JSON.stringify({ ...buildRequest(repo, []), toolchainDir: empty }), "no typescript");
    assert.equal(r.status, 3);
  } finally {
    rmRepo(repo);
    rmRepo(empty);
  }
});

test("a valid empty request answers protocol 1 with the toolchain versions and one JSON line", () => {
  const repo = makeRepo();
  try {
    const r = run(buildRequest(repo, []), { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    assert.ok(r.stdout.endsWith("}\n"));
    assert.equal(r.stdout.split("\n").length, 2, "exactly one line plus the terminator");
    assert.equal(r.stdout.charCodeAt(0), "{".charCodeAt(0), "no BOM");
    assert.equal(r.json.protocol, 1);
    assert.equal(r.json.typescript, "5.9.3");
    assert.equal(r.json.vueSfc, "3.5.47");
    assert.deepEqual(r.json.nodes, []);
    assert.deepEqual(r.json.edges, []);
    assert.deepEqual(r.json.calls, []);
    assert.deepEqual(r.json.diagnostics, []);
  } finally {
    rmRepo(repo);
  }
});

test("missing @vue/compiler-sfc gives vueSfc null and file plus component nodes only", () => {
  // toolchain dir that only links typescript
  const repo = makeRepo({ "A.vue": "<script setup>\nfunction f() {}\n</script>\n" });
  const tc = makeRepo();
  try {
    fs.mkdirSync(`${tc}/node_modules`, { recursive: true });
    fs.symlinkSync(`${toolchainDir}/typescript`, `${tc}/node_modules/typescript`);
    const req = { ...buildRequest(repo, ["A.vue"]), toolchainDir: `${tc}/node_modules` };
    const r = run(req, { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    assert.equal(r.json.vueSfc, null);
    assert.deepEqual(r.json.nodes.map((n) => n.id), ["file::A.vue", "vue::A.vue"]);
  } finally {
    rmRepo(repo);
    rmRepo(tc);
  }
});
