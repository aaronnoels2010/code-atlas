// Fix round 1 (CONTRACT section 9): F-N1 to F-N8.
import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { analyze, ids, diag, node, edge, edges, makeRepo, rmRepo, run, buildRequest, ts } from "./helpers.mjs";
import { analyze as analyzeDirect } from "../lib/analysis.mjs";
import { parseRequest } from "../lib/request.mjs";
import { startParentWatcher } from "../lib/parent-watcher.mjs";

const direct = (repo, paths, limits = {}) => analyzeDirect(parseRequest(JSON.stringify(buildRequest(repo, paths, limits))), { ts, sfc: null });
const DEEP = `export const x = ${"(".repeat(5000)}1${")".repeat(5000)}\n`;
const A_TS = "import { x } from './deep'\nexport function g() { return x }\nexport function h() { return g() }\n";

// ---- F-N1
test("F-N1: a file too deep to parse does not stop the checker for the other files", () => {
  const { json } = analyze({ "src/deep.ts": DEEP, "src/a.ts": A_TS });
  assert.ok(node(json, "file::src/deep.ts"), "file node of deep.ts");
  assert.ok(edge(json, "ts::src/a.ts#h", "calls", "ts::src/a.ts#g"), "calls edge h -> g");
  assert.equal(diag(json, "frontend.too-deep").filter((d) => d.path === "src/deep.ts").length, 1);
  assert.deepEqual(diag(json, "frontend.checker-failed"), []);
});

test("F-N1: a real checker start failure uses frontend.checker-failed", () => {
  const repo = makeRepo({ "src/a.ts": A_TS });
  try {
    const broken = new Proxy(ts, { get: (t, k) => (k === "createProgram" ? () => { throw new Error("boom"); } : t[k]) });
    const json = analyzeDirect(parseRequest(JSON.stringify(buildRequest(repo, ["src/a.ts"]))), { ts: broken, sfc: null });
    assert.equal(diag(json, "frontend.checker-failed").length, 1);
    assert.deepEqual(diag(json, "frontend.too-deep"), []);
  } finally {
    rmRepo(repo);
  }
});

// ---- F-N2
test("F-N2: asset imports give no edge and no diagnostic", () => {
  const { json } = analyze({
    "src/a.ts": "import './style.css'\nimport logo from './logo.svg'\nimport d from './data.json'\nimport s from './s.scss?inline'\nexport const x = 1\n",
    "src/style.css": "", "src/logo.svg": "", "src/data.json": "{}", "src/s.scss": "",
  });
  assert.deepEqual(edges(json, "depends_on"), []);
  assert.deepEqual(diag(json, "frontend.unresolved-import"), []);
  assert.deepEqual(ids(json), ["file::src/a.ts"]);
});

test("F-N2: an import of a skipped in-repo file gives no edge and says so", () => {
  const { json } = analyze({ "src/big.ts": "export const b = 1\n" + "// pad\n".repeat(30), "src/a.ts": "import { b } from './big'\nexport const a = b\n" }, { limits: { maxFileBytes: 100 } });
  assert.deepEqual(edges(json, "depends_on"), []);
  const d = diag(json, "frontend.unresolved-import");
  assert.equal(d.length, 1);
  assert.match(d[0].message, /does not resolve to an analyzed file/);
});

// ---- F-N3
for (const [name, src, kind] of [
  ["value first", "export const Foo = () => 1\nexport type Foo = ReturnType<typeof Foo>\n", "callable"],
  ["type first", "export type Foo = ReturnType<typeof Foo>\nexport const Foo = () => 1\n", "type"],
]) {
  test(`F-N3: same name for a type and a value (${name}): one node, no wrong-kind edge, one diagnostic`, () => {
    const { json } = analyze({ "src/a.ts": src, "src/b.ts": "import { Foo } from './a'\nexport function u() { return Foo() }\n" });
    const foos = json.nodes.filter((n) => n.id === "ts::src/a.ts#Foo");
    assert.equal(foos.length, 1);
    assert.equal(foos[0].kind, kind);
    const toFoo = json.edges.filter((e) => e.to === "ts::src/a.ts#Foo" && e.kind === "calls");
    assert.equal(toFoo.length, kind === "callable" ? 1 : 0, "a calls edge ends only at a callable node");
    for (const e of json.edges.filter((x) => x.kind === "calls")) assert.equal(json.nodes.find((n) => n.id === e.to).kind, "callable");
    assert.equal(diag(json, "frontend.duplicate-symbol").length, 1);
  });
}

// ---- F-N4
test("F-N4: specifiers that are not package names are unresolved, packages stay npm", () => {
  const { json } = analyze({ "src/a.ts": "import '~/x'\nimport '#imports'\nimport 'http://x'\nimport 'virtual:y'\nimport 'vue'\nimport '@scope/pkg/sub'\n" });
  for (const s of ["~/x", "#imports", "http://x", "virtual:y"]) {
    assert.equal(edge(json, "file::src/a.ts", "depends_on", `ext::module:${s}`)?.confidence, "unresolved", s);
  }
  assert.equal(diag(json, "frontend.unresolved-import").length, 4);
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::npm:vue")?.confidence, "exact");
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::npm:@scope/pkg")?.confidence, "exact");
});

// ---- F-N5
test("F-N5: implements only for an interface target", () => {
  const { json } = analyze({ "src/a.ts": "export class A {}\nexport interface I {}\nexport class B implements A {}\nexport class C implements I {}\n" });
  assert.equal(edge(json, "ts::src/a.ts#B", "implements", "ts::src/a.ts#A"), undefined);
  assert.ok(edge(json, "ts::src/a.ts#C", "implements", "ts::src/a.ts#I"));
});

// ---- F-N6
test("F-N6: deadlineMs 1 gives exit 0, a valid answer, the diagnostic once and partial facts", () => {
  const files = {};
  for (let i = 0; i < 300; i++) files[`src/f${String(i).padStart(3, "0")}.ts`] = `export function f${i}() { return ${i} }\n`;
  const { json } = analyze(files, { limits: { deadlineMs: 1 } });
  assert.equal(diag(json, "frontend.deadline-exceeded").length, 1);
  assert.equal(json.protocol, 1);
  assert.ok(json.nodes.length < 600, "partial facts");
});

test("F-N6: without deadlineMs and maxTotalBytes the defaults apply", () => {
  const l = parseRequest(JSON.stringify(buildRequest("/x", []))).limits;
  assert.equal(l.deadlineMs, 240000);
  assert.equal(l.maxTotalBytes, 8388608);
});

test("F-N6: maxTotalBytes skips the rest of the files once", () => {
  const files = { "src/a.ts": "export const a = 1\n", "src/b.ts": "export const b = 1\n", "src/c.ts": "export const c = 1\n" };
  const { json } = analyze(files, { limits: { maxTotalBytes: 30 } });
  assert.deepEqual(ids(json), ["file::src/a.ts"]);
  assert.equal(diag(json, "frontend.too-much-source").length, 1);
});

test("F-N6: more than 256 paths keys gives frontend.tsconfig-invalid", () => {
  const paths = {};
  for (let i = 0; i < 257; i++) paths[`k${i}/*`] = [`src/k${i}/*`];
  const { json } = analyze({ "tsconfig.json": JSON.stringify({ compilerOptions: { paths } }), "src/a.ts": "export const a = 1\n" });
  assert.equal(diag(json, "frontend.tsconfig-invalid").length, 1);
});

test("F-N6: import caps per file and in total give frontend.too-many-imports", () => {
  const many = Array.from({ length: 5003 }, (_, i) => `import 'pkg${i}'`).join("\n") + "\n";
  const { json } = analyze({ "src/a.ts": many });
  assert.equal(diag(json, "frontend.too-many-imports").length, 1);
  assert.equal(json.edges.filter((e) => e.kind === "depends_on").length, 5000);
});

test("F-N6: the total import cap (200,000) skips the rest", () => {
  const repo = makeRepo({ "src/a.ts": "import 'p1'\nimport 'p2'\n", "src/b.ts": "import 'p3'\nimport 'p4'\n" });
  try {
    const json = analyzeDirect(parseRequest(JSON.stringify(buildRequest(repo, ["src/a.ts", "src/b.ts"], { maxTotalImports: 3 }))), { ts, sfc: null });
    assert.equal(json.edges.filter((e) => e.kind === "depends_on").length, 3);
    assert.equal(diag(json, "frontend.too-many-imports").length, 1);
  } finally {
    rmRepo(repo);
  }
});

test("F-N6: slow case (30,000 paths keys, one 1 MB file with 50,000 imports) finishes fast", () => {
  const paths = {};
  for (let i = 0; i < 30000; i++) paths[`k${i}/*`] = [`src/k${i}/*`];
  let src = "";
  for (let i = 0; src.length < 1000000 && i < 50000; i++) src += `import 'k${i}/x'\n`;
  const repo = makeRepo({ "tsconfig.json": JSON.stringify({ compilerOptions: { paths } }), "src/a.ts": src });
  try {
    const r = run(buildRequest(repo, ["src/a.ts"]), { cwd: repo });
    console.log(`# slow case: ${r.ms} ms`);
    assert.equal(r.status, 0);
    assert.ok(r.ms < 10000, `took ${r.ms} ms`);
  } finally {
    rmRepo(repo);
  }
});

// ---- F-N7
test("F-N7 (replaced by G-N7): the ppid 1 rule is gone, the watcher only reacts to a change", () => {
  let n = 0;
  const w = startParentWatcher({ intervalMs: 10000, getPpid: () => 1, onOrphan: () => n++ });
  w.stop();
  assert.equal(n, 0);
});

// ---- F-N8
test("F-N8: typescript is exactly the pinned 5.9.3", () => {
  assert.equal(ts.version, "5.9.3");
});
