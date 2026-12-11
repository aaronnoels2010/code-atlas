// Fix run 20261209-frontend-analyzer-fix (CONTRACT section 11): H-N1 to H-N5 and the Node part of H-T1.
import test from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { analyze, ids, diag, node, edge, edges, makeRepo, rmRepo, run, buildRequest, ts, script, toolchainDir } from "./helpers.mjs";
import { writeAnswer } from "../lib/answer.mjs";
import { parseRequest } from "../lib/request.mjs";
import { createResolver } from "../lib/resolver.mjs";
import { createCompilerHost } from "../lib/compiler-host.mjs";

const LONE_ANY = /[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/;
const LONE_HI = "\ud800";
const LONE_LO = "\udc00";

/** Every string (values AND object keys) of a parsed answer. */
function allStrings(v, out = []) {
  if (typeof v === "string") out.push(v);
  else if (Array.isArray(v)) v.forEach((x) => allStrings(x, out));
  else if (v && typeof v === "object") for (const [k, x] of Object.entries(v)) { out.push(k); allStrings(x, out); }
  return out;
}
/** What a strict UTF-8 JSON reader sees: the text survives an encode/decode round trip and holds no lone surrogate. */
function assertStrict(jsonText) {
  const parsed = JSON.parse(jsonText);
  for (const s of allStrings(parsed)) assert.ok(!LONE_ANY.test(s), `lone surrogate left in ${JSON.stringify(s)}`);
  assert.equal(Buffer.from(jsonText, "utf8").toString("utf8"), jsonText);
  return parsed;
}

// ---- H-N1
test("H-N1: writeAnswer makes a lone surrogate in EVERY string field kind well formed", () => {
  const bad = (s) => `${s}${LONE_HI}x${LONE_LO}`;
  const answer = {
    protocol: 1,
    typescript: bad("5.9.3"),
    vueSfc: bad("3.5"),
    nodes: [{ id: bad("ts::a.ts#n"), kind: "callable", name: bad("name"), span: { path: bad("a.ts"), l1: 1, c1: 1, l2: 1, c2: 2 }, facets: { [bad("facetKey")]: bad("facetValue") } }],
    edges: [{ from: bad("from"), to: bad("to"), kind: "calls", confidence: bad("exact"), facets: { [bad("ek")]: bad("ev") } }],
    calls: [{ path: bad("a.ts"), span: { l1: 1, c1: 1, l2: 1, c2: 2 }, method: bad("POST"), rawPath: bad("/x"), language: bad("typescript") }],
    diagnostics: [{ code: bad("frontend.x"), message: bad("message"), path: bad("p.ts"), line: 1, column: 1 }],
  };
  const parsed = assertStrict(writeAnswer(answer));
  assert.equal(parsed.calls[0].method, "POST�x�");
  assert.equal(Object.keys(parsed.nodes[0].facets)[0], "facetKey�x�");
  assert.equal(parsed.diagnostics[0].path, "p.ts�x�");
});

test("H-N1: writeAnswer keeps valid pairs, escaped quotes and text that only looks like an escape", () => {
  const answer = { s: ["😀", "a\\ud800b", 'q"\\"', "\u0000\u001f", " "] };
  const parsed = assertStrict(writeAnswer(answer));
  assert.deepEqual(parsed, answer);
  // a pair split by a valid char is two lone halves
  assert.equal(assertStrict(writeAnswer({ s: "\ud83dX\ude00" })).s, "�X�");
  // reversed pair is two lone halves
  assert.equal(assertStrict(writeAnswer({ s: "\ude00\ud83d" })).s, "��");
});

test("H-N1: real source, fetch with a lone surrogate in method keeps every other fact (CLI)", () => {
  const { json, run: r } = analyze({ "src/a.ts": 'export function ok() { return 1 }\nexport function f() { return fetch("/x", { method: "P\\ud800" }) }\n' });
  assert.equal(r.status, 0);
  assert.ok(node(json, "ts::src/a.ts#ok"));
  assert.equal(diag(json, "frontend.node-protocol").length, 0);
  assert.equal(json.calls.length, 1);
  assert.equal(json.calls[0].method, "P�");
  assertStrict(r.stdout);
});

test("H-N1: real source, a lone surrogate in every kind of repo text keeps the answer", () => {
  const src = [
    'import "./gone\\ud800";',
    'import { q } from "./b\\udc00";',
    'export class C { "m\\ud800"() { return 1 } "p\\udfff": number = 1 }',
    "export function ok() { return 1 }",
    'export function f() { fetch("/a\\ud800"); fetch(`/t\\udc00/${1}\\ud800`); axios.get("/ax\\ud800"); fetch("/x", { method: "\\ud800" }); fetch("/y", { "method": "g\\ud83d" }); }',
    'export default { name: "Nm\\ud800" };',
  ].join("\n") + "\n";
  const vue = '<script lang="ts">\nexport default { name: "V\\ud800" }\n</script>\n<template><div/></template>\n';
  const { json, run: r } = analyze({ "src/a.ts": src, "src/V\\ud800.ts": "export const w = 1\n", "src/c.vue": vue });
  assert.equal(r.status, 0);
  assert.ok(node(json, "ts::src/a.ts#ok"));
  assert.equal(diag(json, "frontend.node-protocol").length, 0);
  assert.ok(json.calls.length >= 5);
  assert.ok(node(json, "vue::src/c.vue"));
  assertStrict(r.stdout);
});

test("H-N1: a lone surrogate in a file path of the request (word-for-word) keeps the answer", () => {
  const repo = makeRepo({ "src/ok.ts": "export const ok = 1\n" });
  try {
    const req = buildRequest(repo, ["src/ok.ts", "src/missing\ud800.ts"]);
    const r = run(req, { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    assert.ok(node(r.json, "file::src/ok.ts"));
    assertStrict(r.stdout);
  } finally {
    rmRepo(repo);
  }
});

test("hostile names: __proto__, constructor, toString and hasOwnProperty as member and facet names", () => {
  const src = 'export class C { __proto__() { return 1 } constructor() {} toString() { return 1 } hasOwnProperty = 1 "__proto__x"() {} }\nexport function constructor() {}\nexport const __proto__ = () => 1\nexport function caller() { return __proto__() + constructor() }\n';
  const { json } = analyze({ "src/a.ts": src });
  assert.ok(node(json, "ts::src/a.ts#caller"));
  assert.ok(node(json, "ts::src/a.ts#C.toString"));
  assert.ok(edge(json, "ts::src/a.ts#caller", "calls", "ts::src/a.ts#__proto__"));
});

// ---- H-N2
// The checker is not safe on a file deeper than MAX_DEPTH (500) in the checker; 5,000 chained calls are far over it.
const CHAIN = (n) => `export const d = x${".b()".repeat(n)}\ndeclare const x: any\n`;
const CHAIN_A = 'import "./deep"\nexport function f() { return 1 }\nexport function g() { return f() }\n';

test("H-N2: a parseable file deeper than the limit that another file imports keeps the calls edge", () => {
  const { json } = analyze({ "src/deep.ts": CHAIN(5000), "src/a.ts": CHAIN_A });
  assert.equal(diag(json, "frontend.too-deep").length, 1);
  assert.equal(diag(json, "frontend.checker-failed").length, 0, JSON.stringify(diag(json, "frontend.checker-failed")));
  assert.ok(edge(json, "ts::src/a.ts#g", "calls", "ts::src/a.ts#f"));
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/deep.ts"));
});

test("H-N2: a deep file reached only through a re-export or a dynamic import does not stop the checker", () => {
  const a = 'export * from "./deep"\nexport const lazy = () => import("./deep")\nexport function f() { return 1 }\nexport function g() { return f() }\n';
  const { json } = analyze({ "src/deep.ts": CHAIN(5000), "src/a.ts": a });
  assert.equal(diag(json, "frontend.checker-failed").length, 0);
  assert.ok(edge(json, "ts::src/a.ts#g", "calls", "ts::src/a.ts#f"));
});

test("H-N2: a deep .vue script that another file imports does not stop the checker", () => {
  const vue = `<script setup lang="ts">\ndeclare const x: any\nexport const d = x${".b()".repeat(5000)}\n</script>\n`;
  const { json } = analyze({ "src/D.vue": vue, "src/a.ts": 'import "./D.vue"\nexport function f() { return 1 }\nexport function g() { return f() }\n' });
  assert.equal(diag(json, "frontend.checker-failed").length, 0);
  assert.ok(edge(json, "ts::src/a.ts#g", "calls", "ts::src/a.ts#f"));
});

// ---- H-N3
for (const ext of ["ts", "tsx"]) {
  test(`H-N3 (${ext}): export default <identifier> gives ts.exported=true for const arrow, function and class`, () => {
    const files = {
      [`src/c.${ext}`]: "const Comp = () => 1\nexport default Comp\nconst Other = () => 2\n",
      [`src/f.${ext}`]: "function Svc() { return 1 }\nexport default Svc\n",
      [`src/k.${ext}`]: "class Klass { m() {} }\nexport default Klass\nclass Hidden {}\n",
    };
    const { json } = analyze(files);
    assert.equal(node(json, `ts::src/c.${ext}#Comp`).facets["ts.exported"], "true");
    assert.equal(node(json, `ts::src/c.${ext}#Other`).facets["ts.exported"], "false");
    assert.equal(node(json, `ts::src/f.${ext}#Svc`).facets["ts.exported"], "true");
    assert.equal(node(json, `ts::src/k.${ext}#Klass`).facets["ts.exported"], "true");
    assert.equal(node(json, `ts::src/k.${ext}#Hidden`).facets["ts.exported"], "false");
  });

  test(`H-N3 (${ext}): export = and export default <call> stay unchanged`, () => {
    const files = {
      [`src/e.${ext}`]: "const Eq = () => 1\nexport = Eq\n",
      [`src/d.${ext}`]: "const Wrapped = () => 1\nfunction wrap(x: any) { return x }\nexport default wrap(Wrapped)\n",
    };
    const { json } = analyze(files);
    assert.equal(node(json, `ts::src/e.${ext}#Eq`).facets["ts.exported"], "false");
    assert.equal(node(json, `ts::src/d.${ext}#Wrapped`).facets["ts.exported"], "false");
    assert.equal(node(json, `ts::src/d.${ext}#wrap`).facets["ts.exported"], "false");
  });
}

// ---- H-N4
test("H-N4: a decorator gives no calls edge owned by its method, property, parameter or class", () => {
  const src = [
    "function dec(..._a: any[]): any { return () => {} }",
    "function pdec(..._a: any[]): any { return () => {} }",
    "function cdec(..._a: any[]): any { return () => {} }",
    "function mdec(..._a: any[]): any { return () => {} }",
    "function helper() { return 1 }",
    "@cdec()",
    "export class C {",
    "  @dec() prop = 1",
    "  @mdec() meth(@pdec() p: number) { return helper() }",
    "  other(@pdec(helper()) p: number) { return 1 }",
    "}",
    "",
  ].join("\n");
  const { json } = analyze({ "src/a.ts": src });
  const calls = json.edges.filter((e) => e.kind === "calls").map((e) => `${e.from} -> ${e.to}`);
  assert.deepEqual(calls, ["ts::src/a.ts#C.meth -> ts::src/a.ts#helper"]);
});

// ---- H-N5
test("H-N5: the default maxTotalBytes is 8 MiB", () => {
  assert.equal(parseRequest(JSON.stringify(buildRequest("/x", []))).limits.maxTotalBytes, 8388608);
});

test("H-N5: the reviewer case (32 files of 1 MiB with dense calls, default limits) does not run out of memory", { timeout: 300000 }, () => {
  const line = "a(1);b(2,3);c.d(e);new F(x);fetch(\"/a\");\n";
  const body = "function a(x:number){return x}function b(x:number,y:number){return x}declare const c:any;declare const e:any;class F{constructor(x:any){}}declare const x:any;\n" + line.repeat(Math.ceil(1048000 / line.length));
  const files = {};
  for (let i = 0; i < 32; i++) files[`src/f${String(i).padStart(2, "0")}.ts`] = body;
  const repo = makeRepo(files);
  try {
    const r = run(buildRequest(repo, Object.keys(files)), { cwd: repo, timeoutMs: 280000 });
    console.log(`# 32 MiB case: exit ${r.status}, ${r.ms} ms`);
    assert.equal(r.status, 0, r.stderr.slice(0, 500));
    assert.equal(diag(r.json, "frontend.too-much-source").length, 1);
  } finally {
    rmRepo(repo);
  }
});

// ---- H-T1: the resolution cache
function countingHost(repo, files) {
  const host = createCompilerHost({ ts, repoRoot: repo, files: new Map(files) });
  const counts = { fileExists: 0, directoryExists: 0 };
  const wrap = (name) => {
    const orig = host[name].bind(host);
    host[name] = (p) => { counts[name]++; return orig(p); };
  };
  wrap("fileExists");
  wrap("directoryExists");
  return { host, counts };
}

function resolverCost(repo, specs, resolverFactory) {
  const abs = `${repo}/src/a.ts`;
  const { host, counts } = countingHost(repo, [[abs, ""], [`${repo}/src/k1/x.ts`, ""]]);
  const paths = {};
  for (let i = 0; i < 200; i++) paths[`k${i}/*`] = [`src/k${i}/*`];
  const options = { target: ts.ScriptTarget.ESNext, module: ts.ModuleKind.ESNext, moduleResolution: ts.ModuleResolutionKind.Bundler, noLib: true, baseUrl: repo, paths, pathsBasePath: repo };
  const resolve = resolverFactory({ ts, host, options, pathOptions: { paths }, fileByAbs: new Map() });
  for (const s of specs) resolve(s, abs);
  return counts.fileExists + counts.directoryExists;
}

test("F-N6: the resolution cache makes a repeated specifier cost no host calls (fails when the cache is removed)", () => {
  const repo = "/virtual-repo";
  const once = resolverCost(repo, ["k1/x"], createResolver);
  const many = resolverCost(repo, Array(500).fill("k1/x"), createResolver);
  assert.ok(once > 0, "the host is used at all");
  assert.equal(many, once, "500 repeats cost the same host calls as one");
  // The same measurement without the cache scales with the repeats, which proves the test can fail.
  const withoutCache = resolverCost(repo, Array(50).fill("k1/x"), (args) => (spec, from) => ts.resolveModuleName(spec, from, { ...args.options, allowJs: true }, args.host, undefined));
  assert.ok(withoutCache > once * 10, `without a cache 50 repeats cost ${withoutCache} (one costs ${once})`);
});

test("F-N6: slow case (200 paths keys, one 1 MB file with 50,000 imports over them) finishes fast", () => {
  const paths = {};
  for (let i = 0; i < 200; i++) paths[`k${i}/*`] = [`src/k${i}/*`];
  let src = "";
  for (let i = 0; src.length < 1000000 && i < 50000; i++) src += `import 'k${i % 200}/x${i % 7}'\n`;
  const repo = makeRepo({ "tsconfig.json": JSON.stringify({ compilerOptions: { paths } }), "src/a.ts": src });
  try {
    const r = run(buildRequest(repo, ["src/a.ts"]), { cwd: repo });
    console.log(`# slow case (200 keys): ${r.ms} ms`);
    assert.equal(r.status, 0);
    assert.equal(diag(r.json, "frontend.tsconfig-invalid").length, 0);
    assert.ok(r.ms < 10000, `took ${r.ms} ms`);
  } finally {
    rmRepo(repo);
  }
});
