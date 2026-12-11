import test from "node:test";
import assert from "node:assert/strict";
import { analyze } from "./helpers.mjs";

const call = (src) => analyze({ "src/a.ts": src }).json.calls;

test("fetch and axios call sites: method, rawPath, span, language", () => {
  const src = [
    'fetch("/a")',
    "fetch(`/b/${id}/c/${d.e}`)",
    'fetch("/c", { method: "POST" })',
    'fetch("/d", { method: verb })',
    'fetch("/e", { method: `PUT` })',
    'axios.get<Order>("/f")',
    'axios.post("/g", body)',
    'axios.put("/h")',
    'axios.delete("/i/" + id)',
    'axios.patch(url)',
    "fetch(url)",
    "fetch(`/nosub`)",
    "fetch()",
    'axios.head("/ignored")',
    'window.fetch("/ignored")',
    '$http.get("/ignored")',
    'axios("/ignored")',
    'x.axios.get("/ignored")',
  ].join("\n");
  const calls = call(src);
  const row = (c) => [c.span.l1, c.span.c1, c.span.c2, c.method, c.rawPath];
  assert.deepEqual(calls.map(row), [
    [1, 1, 12, "GET", "/a"],
    [2, 1, 27, "GET", "/b/{}/c/{}"],
    [3, 1, 32, "POST", "/c"],
    [4, 1, 30, "GET", "/d"],
    [5, 1, 31, "GET", "/e"],
    [6, 1, 23, "GET", "/f"],
    [7, 1, 23, "POST", "/g"],
    [8, 1, 16, "PUT", "/h"],
    [9, 1, 25, "DELETE", null],
    [10, 1, 17, "PATCH", null],
    [11, 1, 11, "GET", null],
    [12, 1, 16, "GET", "/nosub"],
    [13, 1, 8, "GET", null],
  ]);
  assert.ok(calls.every((c) => c.path === "src/a.ts" && c.language === "typescript"));
});

test("calls inside comments and strings are ignored; nested calls are both found, sorted by position", () => {
  const calls = call("// fetch('/c')\nconst s = 'fetch(\"/s\")'\nfetch('/x').then(() => fetch('/y'))\n");
  assert.deepEqual(calls.map((c) => c.rawPath), ["/x", "/y"]);
});
