// Fix round 2 (CONTRACT section 10): G-N1 to G-N7 and G-T1, plus hostile repo text at Node level.
import test from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { analyze, ids, diag, node, edge, edges, makeRepo, rmRepo, run, runRaw, buildRequest, script, ts } from "./helpers.mjs";
import { analyze as analyzeDirect } from "../lib/analysis.mjs";
import { parseRequest } from "../lib/request.mjs";
import { verifyHost } from "../lib/parent-watcher.mjs";
import { createResolver } from "../lib/resolver.mjs";
import { createCompilerHost } from "../lib/compiler-host.mjs";
import { buildOptions } from "../lib/resolver.mjs";

const direct = (repo, paths, limits = {}, tsImpl = ts) => analyzeDirect(parseRequest(JSON.stringify(buildRequest(repo, paths, limits))), { ts: tsImpl, sfc: null });

/** Runs the analyzer and parses stdout the way the strict C# reader does: bytes -> fatal UTF-8 -> JSON. */
function runStrict(request, cwd) {
  const r = spawnSync(process.execPath, [script], { input: JSON.stringify(request), cwd, maxBuffer: 512 * 1024 * 1024, env: { PATH: process.env.PATH } });
  assert.equal(r.status, 0, `exit ${r.status}: ${r.stderr}`);
  const json = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(r.stdout));
  assertWellFormed(json);
  return { json, bytes: r.stdout.length };
}

function assertWellFormed(value, where = "$") {
  if (typeof value === "string") {
    assert.ok(!/[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/.test(value), `lone surrogate at ${where}: ${JSON.stringify(value.slice(0, 40))}`);
  } else if (Array.isArray(value)) {
    value.forEach((v, i) => assertWellFormed(v, `${where}[${i}]`));
  } else if (value && typeof value === "object") {
    for (const [k, v] of Object.entries(value)) {
      assertWellFormed(k, `${where}.key`);
      assertWellFormed(v, `${where}.${k}`);
    }
  }
}

function assertNoDangling(json) {
  const set = new Set(json.nodes.map((n) => n.id));
  assert.equal(set.size, json.nodes.length, "node ids are unique");
  const keys = new Set();
  for (const e of json.edges) {
    assert.ok(set.has(e.from), `dangling from ${e.from.slice(0, 60)}`);
    assert.ok(set.has(e.to), `dangling to ${e.to.slice(0, 60)}`);
    const k = `${e.from}\0${e.kind}\0${e.to}`;
    assert.ok(!keys.has(k), "duplicate edge");
    keys.add(k);
  }
}

// ---- G-N1
test("G-N1: lone surrogates in a fetch literal, an import specifier and a member name are made well formed", () => {
  const repo = makeRepo({
    "src/a.ts": 'fetch("/x\\ud800y")\nimport "./a\\udc00b"\nexport class C { "m\\ud800n"() {} }\nexport function ok() {}\n',
  });
  try {
    const { json } = runStrict(buildRequest(repo, ["src/a.ts"]), repo);
    assert.equal(json.calls[0].rawPath, "/x�y");
    assert.ok(json.nodes.some((n) => n.name === "m�n" && n.id.includes("m�n")), "member name carries U+FFFD");
    assert.ok(json.nodes.some((n) => n.id === "ext::module:./a�b"), "specifier carries U+FFFD");
    assert.ok(json.diagnostics.some((d) => d.message.includes("./a�b")));
    assert.ok(node(json, "ts::src/a.ts#ok"));
    assertNoDangling(json);
  } finally {
    rmRepo(repo);
  }
});

test("G-N1: a lone surrogate in a requested path stays well formed in the diagnostic", () => {
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n" });
  try {
    const { json } = runStrict(buildRequest(repo, ["src/a.ts", "src/b\ud800.ts"]), repo);
    assert.equal(diag(json, "frontend.file-unreadable")[0].path, "src/b�.ts");
  } finally {
    rmRepo(repo);
  }
});

test("G-N1: a lone surrogate in a component name and in a type name keeps the answer well formed", () => {
  const files = { "src/A.vue": '<script lang="ts">\nexport default { name: "n\\ud800x" }\n</script>\n<template><div/></template>\n', "src/a.ts": "export const a = 1\n" };
  const repo = makeRepo(files);
  try {
    const { json } = runStrict(buildRequest(repo, ["src/A.vue", "src/a.ts"]), repo);
    assertNoDangling(json);
  } finally {
    rmRepo(repo);
  }
});

// ---- G-N2
test("G-N2: new defaults and the maxAnswerBytes request field", () => {
  const l = parseRequest(JSON.stringify(buildRequest("/x", []))).limits;
  assert.equal(l.maxAnswerBytes, 50331648);
  assert.equal(l.maxTotalBytes, 8388608);
  assert.equal(parseRequest(JSON.stringify(buildRequest("/x", [], { maxAnswerBytes: 1000 }))).limits.maxAnswerBytes, 1000);
});

function denseFiles(nFiles, nFns) {
  const files = {};
  for (let f = 0; f < nFiles; f++) {
    let s = "";
    for (let i = 0; i < nFns; i++) s += `export function fn${f}_${i}() { return ${i > 0 ? `fn${f}_${i - 1}()` : "0"} }\n`;
    files[`src/d${String(f).padStart(3, "0")}.ts`] = s;
  }
  return files;
}

test("G-N2: a dense repo over a small maxAnswerBytes gives a valid partial answer, one diagnostic, no dangling edge, deterministic", () => {
  const repo = makeRepo(denseFiles(20, 300));
  try {
    const paths = Object.keys(denseFiles(20, 1));
    const req = buildRequest(repo, paths, { maxAnswerBytes: 200000 });
    const full = run(buildRequest(repo, paths), { cwd: repo }).json;
    const a = runRaw(JSON.stringify(req), { cwd: repo });
    const b = runRaw(JSON.stringify(req), { cwd: repo });
    assert.equal(a.status, 0);
    assert.equal(a.stdout, b.stdout, "two runs are byte equal");
    const json = JSON.parse(a.stdout);
    assert.equal(diag(json, "frontend.answer-too-large").length, 1);
    assert.deepEqual(diag(full, "frontend.answer-too-large"), []);
    assert.ok(json.nodes.length > 0 && json.nodes.length < full.nodes.length, "partial");
    assert.ok(a.stdout.length < 200000 * 1.3, `answer size ${a.stdout.length}`);
    assertNoDangling(json);
  } finally {
    rmRepo(repo);
  }
});

test("G-N2: huge HTTP call sites are bounded by the answer budget too", () => {
  const long = "x".repeat(20000);
  let src = "";
  for (let i = 0; i < 40; i++) src += `fetch("/${i}/${long}")\n`;
  const repo = makeRepo({ "src/a.ts": src });
  try {
    const json = run(buildRequest(repo, ["src/a.ts"], { maxAnswerBytes: 300000 }), { cwd: repo }).json;
    assert.ok(json.calls.length < 40 && json.calls.length > 0);
    assert.equal(diag(json, "frontend.answer-too-large").length, 1);
  } finally {
    rmRepo(repo);
  }
});

// ---- G-N3
test("G-N3: an import of a skipped .vue file behaves like a skipped .ts file", () => {
  const files = {
    "src/Big.vue": "<template><div/></template>\n<script setup lang=\"ts\">\nexport const b = 1\n</script>\n" + "<!-- pad -->\n".repeat(30),
    "src/a.ts": "import Big from './Big.vue'\nexport const a = Big\n",
  };
  const { json } = analyze(files, { limits: { maxFileBytes: 200 } });
  assert.deepEqual(edges(json, "depends_on"), []);
  assert.ok(!ids(json).some((i) => i.startsWith("ext::")), "no external node");
  const d = diag(json, "frontend.unresolved-import");
  assert.equal(d.length, 1);
  assert.match(d[0].message, /does not resolve to an analyzed file \(the file was skipped\)/);
});

// ---- G-N4
test("G-N4: a file deeper than 500 levels gets no inherits and no implements edge", () => {
  const body = "export class A {}\nexport interface I {}\nexport class B extends A implements I {}\n";
  const plain = analyze({ "src/a.ts": body }).json;
  assert.ok(edge(plain, "ts::src/a.ts#B", "inherits", "ts::src/a.ts#A"));
  assert.ok(edge(plain, "ts::src/a.ts#B", "implements", "ts::src/a.ts#I"));
  // c.ts imports the deep file, so the program holds it and the checker could resolve its heritage
  const deep = analyze({ "src/a.ts": body + `export const v = ${"(".repeat(700)}1${")".repeat(700)}\n`, "src/c.ts": "import './a'\n" }).json;
  assert.equal(deep.edges.filter((e) => e.kind === "inherits" || e.kind === "implements").length, 0);
  assert.equal(diag(deep, "frontend.too-deep").length, 1);
});

// ---- G-N5
test("G-N5: a checker exception on calls, new and heritage gives one frontend.checker-failed per file", () => {
  const repo = makeRepo({
    "src/a.ts": "export class A {}\nexport class B extends A {}\nexport function f() { return 1 }\nexport function g() { f(); f(); return new A() }\n",
    "src/b.ts": "export function h() { return 2 }\nexport function k() { return h() }\n",
  });
  try {
    const failing = new Proxy(ts, {
      get: (t, k) => (k === "createProgram"
        ? (o) => {
          const p = t.createProgram(o);
          return new Proxy(p, { get: (pt, pk) => (pk === "getTypeChecker" ? () => new Proxy(pt.getTypeChecker(), { get: (c, ck) => (ck === "getResolvedSignature" || ck === "getSymbolAtLocation" ? () => { throw new Error("stack"); } : c[ck].bind(c)) }) : pt[pk].bind(pt)) });
        }
        : t[k]),
    });
    const json = direct(repo, ["src/a.ts", "src/b.ts"], {}, failing);
    const d = diag(json, "frontend.checker-failed");
    assert.deepEqual(d.map((x) => x.path).sort(), ["src/a.ts", "src/b.ts"]);
    assert.match(d[0].message, /call|heritage|new/);
  } finally {
    rmRepo(repo);
  }
});

// ---- G-N6
test("G-N6: asset imports through an alias give no edge and no diagnostic", () => {
  const { json } = analyze({ "src/a.ts": "import l from '@/assets/logo.png'\nimport '~/x.svg'\nimport 'virtual:icons.css'\nexport const a = 1\n", "src/assets/logo.png": "" });
  assert.deepEqual(edges(json, "depends_on"), []);
  assert.deepEqual(diag(json, "frontend.unresolved-import"), []);
});

test("G-N6: an asset of an npm package keeps its npm edge", () => {
  const { json } = analyze({ "src/a.ts": "import 'vuetify/styles.css'\n" });
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::npm:vuetify")?.confidence, "exact");
});

test("G-N6: ./x.ts?raw resolves to x.ts, #hash too, and #imports stays a specifier", () => {
  const { json } = analyze({ "src/x.ts": "export const x = 1\n", "src/a.ts": "import r from './x.ts?raw'\nimport u from './x#frag'\nimport '#imports'\n" });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/x.ts"));
  assert.equal(edges(json, "depends_on").filter((e) => e.includes("file::src/x.ts")).length, 1);
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::module:#imports")?.confidence, "unresolved");
});

// ---- G-N7
test("G-N7: verifyHost with an injectable pid source", () => {
  assert.equal(verifyHost({ hostPid: undefined, getPpid: () => 1 }), true, "no hostPid: no check, no ppid 1 rule");
  assert.equal(verifyHost({ hostPid: 4242, getPpid: () => 4242 }), true);
  assert.equal(verifyHost({ hostPid: 4242, getPpid: () => 1 }), false);
  assert.equal(verifyHost({ hostPid: 4242, getPpid: () => 77 }), false);
});

test("G-N7: hostPid that is not the parent gives exit 5, the real parent pid works, a bad value is a bad request", () => {
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n" });
  try {
    const req = buildRequest(repo, ["src/a.ts"]);
    assert.equal(runRaw(JSON.stringify({ ...req, hostPid: process.pid + 100000 }), { cwd: repo }).status, 5);
    assert.equal(runRaw(JSON.stringify({ ...req, hostPid: process.pid }), { cwd: repo }).status, 0);
    assert.equal(runRaw(JSON.stringify(req), { cwd: repo }).status, 0);
    assert.equal(runRaw(JSON.stringify({ ...req, hostPid: "x" }), { cwd: repo }).status, 2);
  } finally {
    rmRepo(repo);
  }
});

// ---- G-T1
test("G-T1: the module resolution cache is used (a repeated specifier resolves once)", () => {
  const repo = makeRepo({ "src/a.ts": "export const a = 1\n", "src/b.ts": "export const b = 1\n" });
  try {
    const abs = (p) => path.join(repo, p);
    const files = new Map([[abs("src/a.ts"), ""], [abs("src/b.ts"), ""]]);
    const base = createCompilerHost({ ts, repoRoot: repo, files });
    let probes = 0;
    const host = { ...base, fileExists: (p) => { probes++; return base.fileExists(p); } };
    const fileByAbs = new Map([[abs("src/a.ts"), "src/a.ts"], [abs("src/b.ts"), "src/b.ts"]]);
    const resolve = createResolver({ ts, host, options: buildOptions(ts, repo, {}), pathOptions: {}, fileByAbs });
    assert.equal(resolve("./b", abs("src/a.ts")).path, "src/b.ts");
    const first = probes;
    assert.ok(first > 0);
    for (let i = 0; i < 20; i++) resolve("./b", abs("src/a.ts"));
    assert.equal(probes, first, "no file system probe after the first resolution");
  } finally {
    rmRepo(repo);
  }
});

test("G-T1: one ModuleResolutionCache is created and passed to every resolution", () => {
  let created = 0;
  const seen = new Set();
  const spy = new Proxy(ts, {
    get: (t, k) => {
      if (k === "createModuleResolutionCache") return (...a) => { created++; return t.createModuleResolutionCache(...a); };
      if (k === "resolveModuleName") return (...a) => { seen.add(a[4]); return t.resolveModuleName(...a); };
      return t[k];
    },
  });
  const repo = makeRepo({ "src/x.ts": "export const x = 1\n", "src/a.ts": "import './x'\nimport './x'\n", "src/b.ts": "import './x'\n" });
  try {
    direct(repo, ["src/a.ts", "src/b.ts", "src/x.ts"], {}, spy);
    assert.equal(created, 1);
    assert.equal(seen.size, 1);
    assert.ok(!seen.has(undefined));
  } finally {
    rmRepo(repo);
  }
});

// ---- Hostile repo text at Node level (design rule of round 2: repo text never makes the answer unusable)
const strictOf = (files, paths, limits) => {
  const repo = makeRepo(files);
  try {
    return runStrict(buildRequest(repo, paths ?? Object.keys(files), limits), repo).json;
  } finally {
    rmRepo(repo);
  }
};

test("hostile: control characters and U+2028 in file paths give distinct valid ids and keep a.ts", () => {
  const files = { "a.ts": "export function ok() {}\n", "a\u0001b.ts": "export const x = 1\n", "a\u0002b.ts": "export const y = 2\n", "c\u2028d.ts": "export const z = 3\n" };
  let json;
  try {
    json = strictOf(files);
  } catch (e) {
    if (e.code === "EINVAL" || e.code === "ENOENT") return; // the file system refuses the name
    throw e;
  }
  assertNoDangling(json);
  assert.ok(node(json, "ts::a.ts#ok"));
  assert.equal(json.nodes.filter((n) => n.kind === "file").length, 4);
});

test("hostile: two 600-character function names and two deep 600-character paths stay distinct", () => {
  const n1 = "f".repeat(599) + "a";
  const n2 = "f".repeat(599) + "b";
  const dir = Array.from({ length: 8 }, () => "d".repeat(70)).join("/");
  const json = strictOf({ "a.ts": `export function ok() {}\nexport function ${n1}() {}\nexport function ${n2}() {}\n`, [`${dir}/aaaa.ts`]: "export const p = 1\n", [`${dir}/bbbb.ts`]: "export const q = 1\n" });
  assertNoDangling(json);
  assert.ok(node(json, `ts::a.ts#${n1}`) && node(json, `ts::a.ts#${n2}`));
  assert.equal(json.nodes.filter((n) => n.kind === "file").length, 3);
  assert.ok(node(json, "ts::a.ts#ok"));
});

test("hostile: overloads, merged interfaces, class and interface merge, getter and setter, same-name members: unique ids", () => {
  const src = [
    "export function over(a: string): void\nexport function over(a: number): void\nexport function over(a: any) {}",
    "export interface M { a: number }\nexport interface M { b(): void; a: number }",
    "export class K { m() {} m(x: number) {} }\nexport interface K { extra: string }",
    "export class G { get v() { return 1 } set v(x: number) {} static s() {} s() {} 1 = 1; '1' = 2; constructor() {} 'constructor'() {} }",
    "export interface P { m(): void; m: number }",
    "export enum E { A }\nexport enum E { B = 1 }",
  ].join("\n") + "\n";
  const json = strictOf({ "a.ts": src, "b.ts": "import { over } from './a'\nexport function u() { over(1) }\n" });
  assertNoDangling(json);
  assert.ok(node(json, "ts::a.ts#over"));
});

test("hostile: a huge count of members is bounded by the answer budget, not by memory", () => {
  let src = "export class Big {\n";
  for (let i = 0; i < 40000; i++) src += `  m${i}() {}\n`;
  src += "}\n";
  const json = strictOf({ "a.ts": src }, ["a.ts"], { maxAnswerBytes: 400000 });
  assert.equal(diag(json, "frontend.answer-too-large").length, 1);
  assertNoDangling(json);
});

test("hostile: a very long import specifier and a very long literal keep messages bounded", () => {
  const spec = "./" + "s".repeat(100000);
  const json = strictOf({ "a.ts": `import '${spec}'\nexport const a = 1\n` });
  assert.ok(diag(json, "frontend.unresolved-import")[0].message.length <= 2048);
  assertNoDangling(json);
});

test("hostile: control characters in a specifier and in a fetch literal are escaped in valid JSON", () => {
  const json = strictOf({ "a.ts": "import './x\\u0000\\u0085\\u2028y'\nfetch('/p\\u0001q')\n" });
  assert.equal(json.calls[0].rawPath, "/p\u0001q");
  assertNoDangling(json);
});

test("hostile: an out of range line or a tsconfig with a lone surrogate does not break the answer", () => {
  const json = strictOf({ "tsconfig.json": '{"compilerOptions":{"paths":{"\\ud800/*":["src/*"]}}}', "src/a.ts": "import '\\ud800/x'\nexport const a = 1\n" });
  assertNoDangling(json);
});
