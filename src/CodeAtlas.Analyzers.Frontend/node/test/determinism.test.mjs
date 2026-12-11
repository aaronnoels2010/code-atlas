import test from "node:test";
import assert from "node:assert/strict";
import { makeRepo, rmRepo, run, buildRequest } from "./helpers.mjs";

test("two runs on the same repo give byte-equal output, whatever the request order", () => {
  const repo = makeRepo({
    "src/a.ts": "import { b } from './b'\nexport class A { m() { b() } }\nfetch('/x')\n",
    "src/b.ts": "export function b() {}\nexport interface I { q: number }\n",
    "src/C.vue": "<script setup lang=\"ts\">\nimport { b } from '../src/b'\nfunction c() { b() }\n</script>\n<template><A/><B/></template>\n",
    "src/bad.ts": "const = ;\n",
  });
  try {
    const req = buildRequest(repo, ["src/a.ts", "src/b.ts", "src/C.vue", "src/bad.ts"]);
    const one = run(req, { cwd: repo });
    const two = run(req, { cwd: repo });
    assert.equal(one.status, 0, one.stderr);
    assert.equal(one.stdout, two.stdout);
    const shuffled = run({ ...req, files: [...req.files].reverse() }, { cwd: repo });
    assert.equal(shuffled.stdout, one.stdout, "input order does not matter");
  } finally {
    rmRepo(repo);
  }
});
