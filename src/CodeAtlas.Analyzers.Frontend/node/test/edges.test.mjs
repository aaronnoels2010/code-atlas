import test from "node:test";
import assert from "node:assert/strict";
import { analyze, node, ids, edge, diag, edges } from "./helpers.mjs";

test("calls: callable to callable across files, from is the nearest emitted callable, repeats once", () => {
  const { json } = analyze({
    "src/lib.ts": "export function target() {}\nexport class K { m() {} static s() {} }\nexport const arrow = () => 1\nexport interface I { sig(): void }\n",
    "src/use.ts":
      "import { target, K, arrow, I } from './lib'\n" +
      "export function a() { target(); target(); K.s(); arrow() }\n" +
      "export function b(i: I) { function local() { target() } local(); i.sig(); new K().m() }\n" +
      "target()\n" +
      "export const o = { m() { target() } }\n",
  });
  const c = (f, t) => edge(json, f, "calls", t);
  assert.equal(c("ts::src/use.ts#a", "ts::src/lib.ts#target")?.confidence, "exact");
  assert.ok(c("ts::src/use.ts#a", "ts::src/lib.ts#K.s"));
  assert.ok(c("ts::src/use.ts#a", "ts::src/lib.ts#arrow"));
  assert.ok(c("ts::src/use.ts#b", "ts::src/lib.ts#target"), "call in a local function counts for the emitted owner");
  assert.ok(c("ts::src/use.ts#b", "ts::src/lib.ts#I.sig"), "interface signature");
  assert.ok(c("ts::src/use.ts#b", "ts::src/lib.ts#K.m"));
  assert.equal(json.edges.filter((e) => e.kind === "calls" && e.from === "ts::src/use.ts#a" && e.to === "ts::src/lib.ts#target").length, 1);
  const callsFrom = json.edges.filter((e) => e.kind === "calls").map((e) => e.from);
  assert.ok(!callsFrom.includes("ts::src/use.ts#o"), "object literal method is not an emitted callable");
  assert.ok(callsFrom.every((f) => f.startsWith("ts::")), "a top-level call has no from and gives no edge");
  assert.equal(json.edges.filter((e) => e.kind === "calls").length, 6);
});

test("calls: overload call resolves to the one node", () => {
  const { json } = analyze({
    "src/a.ts": "export function f(a: number): number\nexport function f(a: string): string\nexport function f(a: any): any { return a }\nexport function u() { f(1); f('x') }\n",
  });
  assert.equal(json.edges.filter((e) => e.kind === "calls" && e.to === "ts::src/a.ts#f").length, 1);
});

test("calls: unresolved calls (fetch, library) give no edge", () => {
  const { json } = analyze({ "src/a.ts": "import axios from 'axios'\nexport function u() { fetch('/x'); axios.get('/y'); unknown() }\n" });
  assert.deepEqual(json.edges.filter((e) => e.kind === "calls"), []);
});

test("references: new X() inside a callable gives callable to type, Exact", () => {
  const { json } = analyze({
    "src/a.ts": "export class A {}\nexport function make() { return new A() }\nnew A()\n",
    "src/b.ts": "import { A as Alias } from './a'\nexport function m2() { return new Alias() }\nexport function ext() { return new Date() }\n",
  });
  assert.equal(edge(json, "ts::src/a.ts#make", "references", "ts::src/a.ts#A")?.confidence, "exact");
  assert.equal(edge(json, "ts::src/b.ts#m2", "references", "ts::src/a.ts#A")?.confidence, "exact");
  assert.equal(json.edges.filter((e) => e.kind === "references").length, 2);
});

test("inherits and implements are Exact when the checker resolves the target, else no edge", () => {
  const { json } = analyze({
    "src/base.ts": "export class Base {}\nexport interface IFoo {}\n",
    "src/a.ts": "import { Base, IFoo } from './base'\nimport { Lib } from 'lib'\nexport class A extends Base implements IFoo {}\nexport class B extends Lib {}\nexport class C implements IMissing {}\nclass Local {}\nexport class D extends Local {}\n",
  });
  assert.equal(edge(json, "ts::src/a.ts#A", "inherits", "ts::src/base.ts#Base")?.confidence, "exact");
  assert.equal(edge(json, "ts::src/a.ts#A", "implements", "ts::src/base.ts#IFoo")?.confidence, "exact");
  assert.equal(edge(json, "ts::src/a.ts#D", "inherits", "ts::src/a.ts#Local")?.confidence, "exact");
  assert.equal(json.edges.filter((e) => e.kind === "inherits" || e.kind === "implements").length, 3);
});

test("depends_on: relative, alias, ext npm, scoped, subpath, type-only, re-export, dynamic import", () => {
  const { json } = analyze({
    "tsconfig.json": '{ // comment\n "compilerOptions": { "baseUrl": ".", "paths": { "@app/*": ["lib/*"] } } }',
    "lib/x.ts": "export const x = 1\n",
    "lib/index.ts": "export const i = 1\n",
    "src/a.ts":
      "import { x } from '@app/x'\nimport type { x as T } from '../lib/x'\nimport def from 'lodash/fp'\nimport s from '@scope/pkg/sub/deep'\nexport * from './dir'\nexport { y } from 'react'\nconst l = () => import('./b')\nconst nl = import(`./b`)\nconst dyn = (v: string) => import(v)\n",
    "src/b.ts": "export const y = 1\n",
    "src/dir/index.ts": "export const d = 1\n",
  });
  const dep = (to) => edge(json, "file::src/a.ts", "depends_on", to);
  assert.equal(dep("file::lib/x.ts")?.confidence, "exact");
  assert.equal(dep("ext::npm:lodash")?.confidence, "exact");
  assert.equal(dep("ext::npm:@scope/pkg")?.confidence, "exact");
  assert.equal(dep("ext::npm:react")?.confidence, "exact");
  assert.equal(dep("file::src/b.ts")?.confidence, "exact");
  assert.equal(dep("file::src/dir/index.ts")?.confidence, "exact");
  assert.deepEqual(node(json, "ext::npm:lodash"), { id: "ext::npm:lodash", kind: "external", name: "lodash", span: null, facets: {} });
  assert.equal(node(json, "ext::npm:@scope/pkg").name, "@scope/pkg");
  assert.equal(json.edges.filter((e) => e.from === "file::src/a.ts" && e.kind === "depends_on").length, 6);
  assert.deepEqual(json.diagnostics, []);
});

test("depends_on: unresolved relative and alias imports are Unresolved with one diagnostic each", () => {
  const { json } = analyze({ "src/a.ts": "import a from './nope'\nimport b from '@/nope'\nimport c from 'ok-pkg'\n" });
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::module:./nope")?.confidence, "unresolved");
  assert.equal(edge(json, "file::src/a.ts", "depends_on", "ext::module:@/nope")?.confidence, "unresolved");
  assert.deepEqual(node(json, "ext::module:./nope"), { id: "ext::module:./nope", kind: "external", name: "./nope", span: null, facets: {} });
  const d = diag(json, "frontend.unresolved-import");
  assert.equal(d.length, 2);
  assert.deepEqual([d[0].path, d[0].line, d[0].column], ["src/a.ts", 1, 15]);
  assert.ok(typeof d[0].message === "string" && d[0].message.includes("./nope"));
});

test("alias @/ maps to src/ without paths; an import of a plain .js file gives no edge and no diagnostic", () => {
  const { json } = analyze({
    "src/a.ts": "import { q } from '@/util/q'\nimport j from './legacy.js'\nimport k from './legacy2'\n",
    "src/util/q.ts": "export const q = 1\n",
    "src/legacy.js": "module.exports = 1\n",
    "src/legacy2.js": "module.exports = 1\n",
  }, { paths: ["src/a.ts", "src/util/q.ts"] });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/util/q.ts"));
  assert.equal(json.edges.filter((e) => e.from === "file::src/a.ts" && e.kind === "depends_on").length, 1);
  assert.deepEqual(json.diagnostics, []);
});

test("invalid tsconfig gives frontend.tsconfig-invalid and the defaults", () => {
  const { json } = analyze({ "tsconfig.json": "{ not json", "src/a.ts": "import { q } from '@/q'\n", "src/q.ts": "export const q = 1\n" });
  assert.equal(diag(json, "frontend.tsconfig-invalid").length, 1);
  assert.equal(diag(json, "frontend.tsconfig-invalid")[0].path, "tsconfig.json");
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/q.ts"), "default alias @/ -> src/ still works");
});

test("jsconfig.json is used when there is no tsconfig.json", () => {
  const { json } = analyze({ "jsconfig.json": '{ "compilerOptions": { "baseUrl": ".", "paths": { "~/*": ["lib/*"] } } }', "src/a.ts": "import { q } from '~/q'\n", "lib/q.ts": "export const q = 1\n" });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::lib/q.ts"));
});

test("solution tsconfig: references supply baseUrl and paths when the root has none", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "files": [], "references": [{ "path": "./tsconfig.app.json" }] }',
    "tsconfig.app.json": '{ "compilerOptions": { "baseUrl": ".", "paths": { "~/*": ["src/*"] } } }',
    "src/a.ts": "import { q } from '~/util/q'\n",
    "src/util/q.ts": "export const q = 1\n",
  });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/util/q.ts"), JSON.stringify(json.edges));
  assert.deepEqual(json.diagnostics, []);
});

test("tsconfig references: a root path key wins over the referenced key", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "references": [{ "path": "./tsconfig.app.json" }], "compilerOptions": { "baseUrl": ".", "paths": { "@x/*": ["a/*"] } } }',
    "tsconfig.app.json": '{ "compilerOptions": { "baseUrl": ".", "paths": { "@x/*": ["b/*"], "@y/*": ["b/*"] } } }',
    "src/a.ts": "import { q } from '@x/q'\nimport { r } from '@y/r'\n",
    "a/q.ts": "export const q = 1\n",
    "b/q.ts": "export const q = 2\n",
    "b/r.ts": "export const r = 3\n",
  });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::a/q.ts"));
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::b/r.ts"));
});

test("tsconfig references: an invalid referenced config gives one diagnostic for that file, root keys stay", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "files": [], "references": [{ "path": "./tsconfig.app.json" }], "compilerOptions": { "baseUrl": ".", "paths": { "@/*": ["src/*"], "@x/*": ["lib/*"] } } }',
    "tsconfig.app.json": "{ not json",
    "src/a.ts": "import { q } from '@/util/q'\nimport { r } from '@x/r'\n",
    "src/util/q.ts": "export const q = 1\n",
    "lib/r.ts": "export const r = 2\n",
  });
  const d = diag(json, "frontend.tsconfig-invalid");
  assert.equal(d.length, 1, JSON.stringify(json.diagnostics));
  assert.equal(d[0].path, "tsconfig.app.json");
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/util/q.ts"), "default alias still works");
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::lib/r.ts"), "root paths key survives the bad reference");
});

test("tsconfig references: folder form and subfolder baseUrl rewrite", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "references": [{ "path": "./app" }], "compilerOptions": { "baseUrl": ".", "paths": { "@x/*": ["a/*"] } } }',
    "app/tsconfig.json": '{ "compilerOptions": { "baseUrl": ".", "paths": { "@s/*": ["lib/*"] } } }',
    "src/a.ts": "import { q } from '@s/q'\nimport { r } from '@x/r'\n",
    "app/lib/q.ts": "export const q = 1\n",
    "a/r.ts": "export const r = 2\n",
  });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::app/lib/q.ts"), JSON.stringify(json.edges));
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::a/r.ts"));
  assert.deepEqual(diag(json, "frontend.tsconfig-invalid"), []);
});

test("tsconfig references: a reference outside the repo is skipped silently", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "files": [], "references": [{ "path": "../outside.json" }] }',
    "src/a.ts": "import { q } from '@/util/q'\n",
    "src/util/q.ts": "export const q = 1\n",
  });
  assert.deepEqual(diag(json, "frontend.tsconfig-invalid"), []);
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/util/q.ts"));
});

test("tsconfig references: a subfolder config without baseUrl merges folder-relative paths", () => {
  const { json } = analyze({
    "tsconfig.json": '{ "references": [{ "path": "./app/tsconfig.json" }], "compilerOptions": { "baseUrl": ".", "paths": { "@x/*": ["a/*"] } } }',
    "app/tsconfig.json": '{ "compilerOptions": { "paths": { "@s/*": ["lib/*"] } } }',
    "src/a.ts": "import { q } from '@s/q'\nimport { r } from '@x/r'\n",
    "app/lib/q.ts": "export const q = 1\n",
    "a/r.ts": "export const r = 2\n",
  });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::app/lib/q.ts"), JSON.stringify(json.edges));
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::a/r.ts"));
});

test("tsconfig extends and other options are ignored", () => {
  const { json } = analyze({ "tsconfig.json": '{ "extends": "./base.json", "compilerOptions": { "strict": true, "baseUrl": "." } }', "src/a.ts": "import { q } from 'src/q'\n", "src/q.ts": "export const q = 1\n" });
  assert.ok(edge(json, "file::src/a.ts", "depends_on", "file::src/q.ts"), "baseUrl is used");
  assert.deepEqual(json.diagnostics, []);
});
