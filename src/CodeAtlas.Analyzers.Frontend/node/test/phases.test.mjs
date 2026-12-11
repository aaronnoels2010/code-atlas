// Fix run B (CONTRACT section 12): J-N1 phases, J-N2 config hostility, J-N3 BOM, J-N4 chain, J-N5 vue virtual path.
import test from "node:test";
import assert from "node:assert/strict";
import { createRequire } from "node:module";
import { analyze as analyzeDirect } from "../lib/analysis.mjs";
import { parseRequest } from "../lib/request.mjs";
import { writeAnswer } from "../lib/answer.mjs";
import { analyze, diag, edge, ids, makeRepo, rmRepo, buildRequest, run, ts, toolchainDir } from "./helpers.mjs";

const sfc = createRequire(toolchainDir + "/")("@vue/compiler-sfc");

const SAMPLE = {
  "src/a.ts": "import { g } from './b';\nexport function f() { return g(); }\nexport async function h() { return fetch('/api/x'); }\n",
  "src/b.ts": "export function g() { return 1; }\n",
  "src/App.vue": "<script setup lang=\"ts\">\nimport { f } from './a';\nf();\n</script>\n<template><div/></template>\n",
};

function direct(files, hooks, paths) {
  const repo = makeRepo(files);
  try {
    const list = paths ?? Object.keys(files).filter((p) => /\.(ts|tsx|vue)$/.test(p));
    return analyzeDirect(parseRequest(JSON.stringify(buildRequest(repo, list))), { ts, sfc, hooks });
  } finally {
    rmRepo(repo);
  }
}
const boom = (phase) => ({ enter: (name) => { if (name === phase) throw new RangeError(`seam ${phase}`); } });

// ---- J-N1: one test per phase through the seam
const PHASES = {
  config: (j) => { assert.ok(edge(j, "ts::src/a.ts#f", "calls", "ts::src/b.ts#g"), "calls survive"); assert.ok(edge(j, "file::src/a.ts", "depends_on", "file::src/b.ts")); },
  read: (j) => assert.ok(Array.isArray(j.nodes) && Array.isArray(j.edges)),
  parse: (j) => { assert.ok(ids(j).includes("file::src/a.ts"), "file nodes stay"); assert.ok(ids(j).includes("vue::src/App.vue"), "component node stays"); },
  resolve: (j) => { assert.ok(ids(j).includes("ts::src/a.ts#f"), "declarations stay"); assert.ok(edge(j, "ts::src/a.ts#f", "calls", "ts::src/b.ts#g"), "calls stay"); assert.equal(j.edges.filter((e) => e.kind === "depends_on").length, 0); },
  program: (j) => { assert.ok(edge(j, "file::src/a.ts", "declares", "ts::src/a.ts#f")); assert.ok(edge(j, "file::src/a.ts", "depends_on", "file::src/b.ts")); assert.equal(j.edges.filter((e) => e.kind === "calls").length, 0); assert.equal(j.calls.length, 1, "http call sites stay"); },
  check: (j) => { assert.ok(edge(j, "file::src/a.ts", "depends_on", "file::src/b.ts")); assert.equal(j.edges.filter((e) => e.kind === "calls").length, 0); },
};
for (const [phase, assertFacts] of Object.entries(PHASES)) {
  test(`J-N1: phase ${phase} failing gives one frontend.phase-failed and the other facts`, () => {
    const j = direct(SAMPLE, boom(phase));
    const d = diag(j, "frontend.phase-failed");
    assert.equal(d.length, 1, JSON.stringify(j.diagnostics));
    assert.ok(d[0].message.includes(phase), d[0].message);
    assertFacts(j);
  });
}
test("J-N1: phase emit failing is the only one that throws", () => {
  assert.throws(() => direct(SAMPLE, boom("emit")), /seam emit/);
});

// ---- J-N2: hostile tsconfig and jsconfig
const withConfig = (name, text, extra = {}) => analyze({ [name]: text, "src/a.ts": "export function f() { return g(); }\nfunction g() { return 1; }\n", ...extra });
const assertInvalid = (json, file) => {
  assert.equal(diag(json, "frontend.tsconfig-invalid").length, 1, JSON.stringify(json.diagnostics));
  assert.equal(diag(json, "frontend.phase-failed").length, 0);
  assert.ok(ids(json).includes("ts::src/a.ts#f"));
  assert.ok(edge(json, "ts::src/a.ts#f", "calls", "ts::src/a.ts#g"));
  assert.equal(diag(json, "frontend.tsconfig-invalid")[0].path, file);
};
test("J-N2: tsconfig with 3,000 nested [ is refused, the answer stays", () => {
  assertInvalid(withConfig("tsconfig.json", "[".repeat(3000)).json, "tsconfig.json");
});
test("J-N2: jsconfig with 5,000 nested {\"a\": is refused, the answer stays", () => {
  assertInvalid(withConfig("jsconfig.json", '{"a":'.repeat(5000)).json, "jsconfig.json");
});
test("J-N2: paths with 60,000 substitutions and 200 imports finish in under 10 s", () => {
  const subs = Array.from({ length: 60000 }, (_, i) => `x/${i}/*`);
  const imports = Array.from({ length: 200 }, (_, i) => `import "pkg${i}";`).join("\n");
  const t0 = Date.now();
  const { json } = withConfig("tsconfig.json", JSON.stringify({ compilerOptions: { paths: { "@/*": subs } } }), { "src/b.ts": imports + "\n" });
  assert.ok(Date.now() - t0 < 10000, `took ${Date.now() - t0} ms`);
  assert.equal(diag(json, "frontend.tsconfig-invalid").length, 1);
  assert.equal(diag(json, "frontend.phase-failed").length, 0);
});
const oddConfigs = {
  "paths: 5": { compilerOptions: { paths: 5 } },
  "baseUrl: []": { compilerOptions: { baseUrl: [] } },
  "paths value a string": { compilerOptions: { paths: { "@/*": "src/*" } } },
  "paths value with a number": { compilerOptions: { paths: { "@/*": [1] } } },
  "compilerOptions: 7": { compilerOptions: 7 },
  "one 5,000 long substitution": { compilerOptions: { paths: { "@/*": ["s".repeat(5000)] } } },
  "300 keys": { compilerOptions: { paths: Object.fromEntries(Array.from({ length: 300 }, (_, i) => [`k${i}/*`, ["src/*"]])) } },
  "deep extends value": { extends: "[".repeat(100).split("").reduce((a) => [a], "x"), compilerOptions: { paths: 5 } },
  "references nested": { references: Array.from({ length: 3 }, () => ({ path: "." })), compilerOptions: { baseUrl: {} } },
};
for (const [name, cfg] of Object.entries(oddConfigs)) {
  test(`J-N2 extra: tsconfig ${name} gives tsconfig-invalid, never a failed answer`, () => {
    assertInvalid(withConfig("tsconfig.json", JSON.stringify(cfg)).json, "tsconfig.json");
  });
}
test("J-N2 extra: NUL bytes in tsconfig give tsconfig-invalid", () => {
  assertInvalid(withConfig("tsconfig.json", '{"compilerOptions":\u0000{"baseUrl":"."}}').json, "tsconfig.json");
});
test("J-N2 extra: a 900 KB tsconfig of one line gives an answer", () => {
  const { json } = withConfig("tsconfig.json", `{"compilerOptions":{},"include":[${'"src/**/*",'.repeat(70000)}"x"]}`);
  assert.ok(edge(json, "ts::src/a.ts#f", "calls", "ts::src/a.ts#g"));
  assert.equal(diag(json, "frontend.phase-failed").length, 0);
});
test("J-N2 extra: a tsconfig with a bracket inside a string is not nested", () => {
  const { json } = withConfig("tsconfig.json", JSON.stringify({ compilerOptions: { baseUrl: "." }, note: "[".repeat(500) }));
  assert.equal(diag(json, "frontend.tsconfig-invalid").length, 0);
});
test("J-N2 extra: NUL bytes and a 900 KB single line in a .ts file keep the answer", () => {
  const { json } = analyze({ "src/a.ts": "export function f() { return g(); }\nfunction g() { return 1; }\n// \u0000\u0000\n", "src/b.ts": "export const x = [" + "1,".repeat(450000) + "];\nexport function y() { return 1; }\n" });
  assert.ok(edge(json, "ts::src/a.ts#f", "calls", "ts::src/a.ts#g"));
  assert.ok(ids(json).includes("ts::src/b.ts#y"));
  assert.equal(diag(json, "frontend.phase-failed").length, 0);
});

// ---- J-N3: BOM
const BOM_SRC = "export function f() { return g(); }\nfunction g() { return 1; }\nexport const p = fetch('/x');\n";
test("J-N3: a .ts file with a BOM gives the same full answer as without", () => {
  const a = analyze({ "src/f.ts": "﻿" + BOM_SRC }).json;
  const b = analyze({ "src/f.ts": BOM_SRC }).json;
  assert.deepEqual(a, b);
  const fn = a.nodes.find((n) => n.id === "ts::src/f.ts#f");
  assert.deepEqual([fn.span.l1, fn.span.c1], [1, 1]);
  assert.ok(a.nodes.some((n) => n.id === "ts::src/f.ts#f"));
});
test("J-N3: the callsite id is the same with a BOM", () => {
  const a = analyze({ "src/f.ts": "﻿import x from './g'; export const q = 1;\n", "src/g.ts": "export default 1;\n" }).json;
  const b = analyze({ "src/f.ts": "import x from './g'; export const q = 1;\n", "src/g.ts": "export default 1;\n" }).json;
  assert.deepEqual(a, b);
});
test("J-N3: a .vue file with a BOM whose script starts on line 1", () => {
  const vue = "<script setup lang=\"ts\">\nexport function f() { return 1; }\n</script>\n";
  const a = analyze({ "src/C.vue": "﻿" + vue }).json;
  const b = analyze({ "src/C.vue": vue }).json;
  assert.deepEqual(a, b);
  const f = a.nodes.find((n) => n.id === "ts::src/C.vue#f");
  assert.ok(f, JSON.stringify(ids(a)));
  assert.equal(f.span.l1, 2);
});

// ---- J-N5
test("J-N5: a.vue and a real a.vue.ts in one repo give no checker failure", () => {
  const { json } = analyze({
    "src/a.vue": "<script setup lang=\"ts\">\nexport function inVue() { return other(); }\nfunction other() { return 1; }\ninVue();\n</script>\n",
    "src/a.vue.ts": "export function inTs() { return helper(); }\nfunction helper() { return 2; }\n",
    "src/use.ts": "import { inTs } from './a.vue';\nexport function u() { return inTs(); }\n",
  });
  assert.deepEqual(diag(json, "frontend.checker-failed"), []);
  assert.deepEqual(diag(json, "frontend.phase-failed"), []);
  assert.ok(ids(json).includes("ts::src/a.vue.ts#inTs"));
  assert.ok(ids(json).includes("ts::src/a.vue#inVue"));
  assert.ok(edge(json, "ts::src/a.vue.ts#inTs", "calls", "ts::src/a.vue.ts#helper"), "calls inside the real a.vue.ts survive");
  assert.ok(edge(json, "ts::src/a.vue#inVue", "calls", "ts::src/a.vue#other"), "calls inside the vue script survive");
});

// ---- J-N4: long chain keeps the calls edge of a.ts
function chainFiles(n) {
  const files = { "a.ts": "import './f1';\nexport function inner() { return 1; }\nexport function outer() { return inner(); }\n" };
  for (let i = 1; i <= n; i++) files[`f${i}.ts`] = `import './f${i + 1}'; export const v = ${i};\n`;
  files[`f${n + 1}.ts`] = "export const v = 0;\n";
  return files;
}
test("J-N4: a chain of 6,000 tiny files keeps the calls edge of a.ts", { timeout: 120000 }, () => {
  const { json } = analyze(chainFiles(6000));
  assert.ok(edge(json, "ts::a.ts#outer", "calls", "ts::a.ts#inner"), JSON.stringify(json.diagnostics.slice(0, 3)));
});
test("J-N4: a chain of 12,000 tiny files keeps the calls edge of a.ts", { timeout: 120000 }, () => {
  const { json } = analyze(chainFiles(12000));
  assert.ok(edge(json, "ts::a.ts#outer", "calls", "ts::a.ts#inner"), JSON.stringify(json.diagnostics.slice(0, 3)));
  assert.deepEqual(diag(json, "frontend.checker-failed"), []);
});

// ---- J-N1: one file failing inside parse or resolve costs that file only
for (const phase of ["parse", "resolve"]) {
  test(`J-N1: one file failing in ${phase} keeps the other files`, () => {
    const j = direct(SAMPLE, { enter: (name, p) => { if (name === `${phase}-file` && p === "src/b.ts") throw new RangeError("seam file"); } });
    const d = diag(j, "frontend.phase-failed");
    assert.equal(d.length, 1, JSON.stringify(j.diagnostics));
    assert.equal(d[0].path, "src/b.ts");
    assert.ok(ids(j).includes("ts::src/a.ts#f"));
    assert.ok(ids(j).includes("vue::src/App.vue"));
  });
}

// ---- J-N5: the fallback name when even the first choice is a real file
test("J-N5: a real file with the fallback name does not clash either", () => {
  const { json } = analyze({
    "src/a.vue": "<script setup lang=\"ts\">\nexport function inVue() { return 1; }\n</script>\n",
    "src/a.vue.ts": "export function t() { return 1; }\n",
    "src/a.vue.__vue_script_0__.ts": "export function u() { return 2; }\n",
  });
  assert.deepEqual(diag(json, "frontend.checker-failed"), []);
  for (const id of ["ts::src/a.vue#inVue", "ts::src/a.vue.ts#t", "ts::src/a.vue.__vue_script_0__.ts#u"]) assert.ok(ids(json).includes(id), id);
});
