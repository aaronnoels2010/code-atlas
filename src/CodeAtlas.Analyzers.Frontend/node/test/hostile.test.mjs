import test from "node:test";
import assert from "node:assert/strict";
import { analyze, ids, diag, node } from "./helpers.mjs";

const LIMIT_MS = 30000;

test("broken syntax everywhere never crashes", () => {
  const { json } = analyze({
    "src/a.ts": "class {{{ ))) export import from ;;; <<<>>> `unterminated\n",
    "src/b.ts": "export function ok() {}\n",
    "src/C.vue": "<script setup lang=\"ts\">\n}}}{{{\n</script>\n<template><div></template>\n",
    "src/D.vue": "<<<>>>",
  });
  assert.ok(node(json, "ts::src/b.ts#ok"));
  assert.ok(json.diagnostics.length >= 2);
});

test("a file over 1 MiB is skipped, the others stay", () => {
  const big = "export const x = 1\n" + "//" + "x".repeat(1024 * 1024) + "\n";
  const { json } = analyze({ "src/big.ts": big, "src/ok.ts": "export const y = 1\n" });
  assert.deepEqual(ids(json), ["file::src/ok.ts"]);
  assert.equal(diag(json, "frontend.source-too-large")[0].path, "src/big.ts");
});

test("an empty file and a file with only a BOM give a file node and no diagnostic", () => {
  const { json } = analyze({ "src/e.ts": "", "src/f.ts": "﻿" });
  assert.deepEqual(ids(json), ["file::src/e.ts", "file::src/f.ts"]);
  assert.deepEqual(json.diagnostics, []);
});

function deep(name, src, file = "src/deep.ts") {
  test(`deep expression: ${name} neither crashes nor runs for more than 30 s`, () => {
    const t0 = Date.now();
    const { json, run } = analyze({ [file]: src, "src/ok.ts": "export function ok() {}\n" });
    const ms = Date.now() - t0;
    console.log(`# timing ${name}: ${ms} ms`);
    assert.ok(ms < LIMIT_MS, `took ${ms} ms`);
    assert.ok(node(json, `file::${file}`), "file node stays");
    assert.ok(node(json, "ts::src/ok.ts#ok"), "other facts stay");
    assert.equal(run.status, 0);
  });
}

deep("5,000 nested parentheses", `export function before() {}\nexport const v = ${"(".repeat(5000)}1${")".repeat(5000)}\n`);
deep("50,000 chained calls", `export function before() {}\nexport const v = a${".b()".repeat(50000)}\n`);
deep("5,000 nested arrays", `export function before() {}\nexport const v = ${"[".repeat(5000)}${"]".repeat(5000)}\n`);
deep("5,000 nested template tags in a vue file", `<script setup lang="ts">\nfunction before() {}\n</script>\n<template>${"<div>".repeat(5000)}${"</div>".repeat(5000)}</template>\n`, "src/Deep.vue");

test("a file too deep to parse keeps its file node and gets frontend.too-deep", () => {
  const { json } = analyze({ "src/deep.ts": `export function before() {}\nexport const v = ${"(".repeat(5000)}1${")".repeat(5000)}\n` });
  assert.ok(node(json, "file::src/deep.ts"));
  assert.equal(diag(json, "frontend.too-deep").length, 1);
});

test("a deep but parsable file keeps its declarations and call sites, only checker edges are skipped", () => {
  const { json } = analyze({ "src/deep.ts": `export function before() {}\nexport function w() { return fetch("/x") && a${".b()".repeat(50000)} }\n` });
  assert.ok(node(json, "ts::src/deep.ts#w"));
  assert.equal(diag(json, "frontend.too-deep").length, 1);
  assert.equal(json.calls.length, 1);
});
