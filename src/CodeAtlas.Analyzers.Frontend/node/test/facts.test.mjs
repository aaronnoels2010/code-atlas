import test from "node:test";
import assert from "node:assert/strict";
import { analyze, node, ids, edge, edges } from "./helpers.mjs";

const SRC = `export interface Shape { size: number; area(): number }
export type Id = number
enum Hidden { A, B }
export class Box implements Shape {
  size = 1
  static count = 0
  constructor(public readonly w: number) {}
  area() { return this.w }
  async load() { return 1 }
  static make() { return new Box(1) }
  get g() { return 1 }
  ["computed"]() {}
}
class Local {}
export function f(a: number): number
export function f(a: string): string
export function f(a: any): any { return a }
export async function g() {}
function h() { function inner() {} class Nested {} return { m() {} } }
export const arrow = () => 1
let fnExpr = function () {}
var asyncArrow = async () => 2
const notFn = 5
export default function named() {}
`;

test("type, callable, field and member facts with ids, names and facets", () => {
  const { json } = analyze({ "src/a.ts": SRC });
  const t = (id) => node(json, id);
  assert.equal(t("file::src/a.ts").kind, "file");
  assert.equal(t("file::src/a.ts").name, "a.ts");
  assert.deepEqual(t("file::src/a.ts").facets, { "core.language": "typescript" });

  assert.deepEqual(t("ts::src/a.ts#Shape").facets, { "ts.kind": "interface", "ts.exported": "true" });
  assert.deepEqual(t("ts::src/a.ts#Id").facets, { "ts.kind": "type", "ts.exported": "true" });
  assert.deepEqual(t("ts::src/a.ts#Hidden").facets, { "ts.kind": "enum", "ts.exported": "false" });
  assert.deepEqual(t("ts::src/a.ts#Box").facets, { "ts.kind": "class", "ts.exported": "true" });
  assert.deepEqual(t("ts::src/a.ts#Local").facets, { "ts.kind": "class", "ts.exported": "false" });
  assert.equal(t("ts::src/a.ts#Box").kind, "type");

  assert.equal(t("ts::src/a.ts#Shape.size").kind, "field");
  assert.deepEqual(t("ts::src/a.ts#Shape.size").facets, { "ts.kind": "property" });
  assert.deepEqual(t("ts::src/a.ts#Shape.area").facets, { "ts.kind": "signature", "ts.static": "false", "ts.async": "false" });
  assert.equal(t("ts::src/a.ts#Shape.area").kind, "callable");
  assert.equal(t("ts::src/a.ts#Box.size").kind, "field");
  assert.equal(t("ts::src/a.ts#Box.count").kind, "field");
  assert.deepEqual(t("ts::src/a.ts#Box.constructor").facets, { "ts.kind": "constructor", "ts.static": "false", "ts.async": "false" });
  assert.equal(t("ts::src/a.ts#Box.constructor").name, "constructor");
  assert.deepEqual(t("ts::src/a.ts#Box.area").facets, { "ts.kind": "method", "ts.static": "false", "ts.async": "false" });
  assert.deepEqual(t("ts::src/a.ts#Box.load").facets, { "ts.kind": "method", "ts.static": "false", "ts.async": "true" });
  assert.deepEqual(t("ts::src/a.ts#Box.make").facets, { "ts.kind": "method", "ts.static": "true", "ts.async": "false" });
  assert.equal(t("ts::src/a.ts#Box.make").name, "make");

  assert.deepEqual(t("ts::src/a.ts#f").facets, { "ts.kind": "function", "ts.exported": "true", "ts.async": "false" });
  assert.deepEqual(t("ts::src/a.ts#g").facets, { "ts.kind": "function", "ts.exported": "true", "ts.async": "true" });
  assert.deepEqual(t("ts::src/a.ts#h").facets, { "ts.kind": "function", "ts.exported": "false", "ts.async": "false" });
  assert.deepEqual(t("ts::src/a.ts#arrow").facets, { "ts.kind": "function", "ts.exported": "true", "ts.async": "false" });
  assert.deepEqual(t("ts::src/a.ts#fnExpr").facets, { "ts.kind": "function", "ts.exported": "false", "ts.async": "false" });
  assert.deepEqual(t("ts::src/a.ts#asyncArrow").facets, { "ts.kind": "function", "ts.exported": "false", "ts.async": "true" });
  assert.deepEqual(t("ts::src/a.ts#named").facets, { "ts.kind": "function", "ts.exported": "true", "ts.async": "false" });
});

test("spans are 1-based, c2 is exclusive and point into the original file", () => {
  const { json } = analyze({ "src/a.ts": "\n  export function fn() {\n    return 1\n  }\n" });
  assert.deepEqual(node(json, "ts::src/a.ts#fn").span, { path: "src/a.ts", l1: 2, c1: 3, l2: 4, c2: 4 });
});

test("things that are not nodes", () => {
  const { json } = analyze({ "src/a.ts": SRC });
  const all = ids(json);
  for (const bad of ["notFn", "inner", "Nested", "m", "Box.g", "Box.computed", "Hidden.A", "g.inner"]) {
    assert.ok(!all.some((i) => i.endsWith(`#${bad}`)), `${bad} must not be a node`);
  }
  assert.ok(!all.some((i) => i.includes("#Local.")), "no members for an empty class");
});

test("overload signatures give one node (the implementation)", () => {
  const { json } = analyze({ "src/a.ts": SRC });
  assert.equal(ids(json).filter((i) => i === "ts::src/a.ts#f").length, 1);
  assert.equal(node(json, "ts::src/a.ts#f").span.l1, 17, "implementation line");
  const m = analyze({ "src/b.ts": "export class C {\n  m(a: number): void\n  m(a: string): void\n  m(a: any) {}\n}\n" });
  assert.equal(ids(m.json).filter((i) => i === "ts::src/b.ts#C.m").length, 1);
  assert.equal(node(m.json, "ts::src/b.ts#C.m").span.l1, 4);
  const sigOnly = analyze({ "src/c.ts": "export function p(a: number): void\nexport function p(a: string): void\n" });
  assert.equal(node(sigOnly.json, "ts::src/c.ts#p").span.l1, 1, "first signature when there is no implementation");
});

test("duplicate ids in one file are emitted once, first declaration wins", () => {
  const { json } = analyze({ "src/a.ts": "export class Dup {}\nexport interface Dup { extra: number }\n" });
  assert.equal(ids(json).filter((i) => i === "ts::src/a.ts#Dup").length, 1);
  assert.equal(node(json, "ts::src/a.ts#Dup").facets["ts.kind"], "class");
  assert.equal(node(json, "ts::src/a.ts#Dup").span.l1, 1);
});

test("default exports: anonymous gets the fragment default, named keeps its name", () => {
  const a = analyze({ "src/a.ts": "export default function () {}\n" });
  assert.equal(node(a.json, "ts::src/a.ts#default").kind, "callable");
  const b = analyze({ "src/b.ts": "export default class {}\n" });
  assert.equal(node(b.json, "ts::src/b.ts#default").facets["ts.kind"], "class");
  const c = analyze({ "src/c.ts": "export default class Foo {}\n" });
  assert.ok(node(c.json, "ts::src/c.ts#Foo"));
});

test("export { x } marks a top-level declaration as exported", () => {
  const { json } = analyze({ "src/a.ts": "function a() {}\nclass B {}\nexport { a, B as C }\n" });
  assert.equal(node(json, "ts::src/a.ts#a").facets["ts.exported"], "true");
  assert.equal(node(json, "ts::src/a.ts#B").facets["ts.exported"], "true");
});

test(".d.ts files are skipped without node or diagnostic", () => {
  const { json } = analyze({ "src/x.d.ts": "declare module 'm' { export function q(): void }\n", "src/y.ts": "export const z = 1\n" }, { paths: ["src/x.d.ts", "src/y.ts"] });
  assert.deepEqual(ids(json), ["file::src/y.ts"]);
  assert.deepEqual(json.diagnostics, []);
});

test("declares edges: file to top-level, type to members, all Exact", () => {
  const { json } = analyze({ "src/a.ts": SRC });
  for (const n of ["Shape", "Id", "Hidden", "Box", "Local", "f", "g", "h", "arrow", "fnExpr", "asyncArrow", "named"]) {
    assert.equal(edge(json, "file::src/a.ts", "declares", `ts::src/a.ts#${n}`)?.confidence, "exact", n);
  }
  for (const m of ["size", "area"]) assert.equal(edge(json, "ts::src/a.ts#Shape", "declares", `ts::src/a.ts#Shape.${m}`)?.confidence, "exact");
  for (const m of ["size", "count", "constructor", "area", "load", "make"]) assert.equal(edge(json, "ts::src/a.ts#Box", "declares", `ts::src/a.ts#Box.${m}`)?.confidence, "exact", m);
  assert.equal(edge(json, "file::src/a.ts", "declares", "ts::src/a.ts#Box.area"), undefined, "file does not declare members");
});

test("output arrays are sorted: nodes by id, edges by from, kind, to", () => {
  const { json } = analyze({ "src/a.ts": SRC, "src/b.ts": "export const q = () => 1\n" });
  const cmp = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
  const nodeIds = ids(json);
  assert.deepEqual(nodeIds, [...nodeIds].sort(cmp));
  const keys = json.edges.map((e) => [e.from, e.kind, e.to].join("\u0000"));
  assert.deepEqual(keys, [...keys].sort(cmp));
});
