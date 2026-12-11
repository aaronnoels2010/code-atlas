import test from "node:test";
import assert from "node:assert/strict";
import { analyze, node, ids, edge, diag } from "./helpers.mjs";

test("component node: name from defineComponent, export default, or base name; setup flag", () => {
  const { json } = analyze({
    "src/A.vue": "<script setup lang=\"ts\">\nfunction f() {}\n</script>\n",
    "src/B.vue": "<script lang=\"ts\">\nimport { defineComponent } from 'vue'\nexport default defineComponent({ name: 'Bee' })\n</script>\n",
    "src/C.vue": "<script>\nexport default { name: \"Cee\" }\n</script>\n",
    "src/D.vue": "<script>\nexport default { data() { return {} } }\n</script>\n",
    "src/E.vue": "<script>\nexport default { name: dynamicName }\n</script>\n<script setup>\nconst x = 1\n</script>\n",
  });
  const c = (p) => node(json, `vue::src/${p}.vue`);
  assert.deepEqual(c("A"), { id: "vue::src/A.vue", kind: "type", name: "A", span: null, facets: { "vue.component": "true", "vue.setup": "true", "core.language": "vue" } });
  assert.equal(c("B").name, "Bee");
  assert.equal(c("B").facets["vue.setup"], "false");
  assert.equal(c("C").name, "Cee");
  assert.equal(c("D").name, "D");
  assert.equal(c("E").name, "E");
  assert.equal(c("E").facets["vue.setup"], "true", "both blocks: setup is true");
  assert.deepEqual(node(json, "file::src/A.vue").facets, { "core.language": "vue" });
  assert.equal(node(json, "file::src/A.vue").name, "A.vue");
});

test("declares: file declares the component only, the component declares script callables and types", () => {
  const { json } = analyze({ "src/A.vue": "<script setup lang=\"ts\">\ninterface P { a: number }\nfunction reload() {}\nconst arrow = () => 1\n</script>\n<template><div/></template>\n" });
  assert.equal(edge(json, "file::src/A.vue", "declares", "vue::src/A.vue")?.confidence, "exact");
  for (const n of ["P", "reload", "arrow"]) {
    assert.equal(edge(json, "vue::src/A.vue", "declares", `ts::src/A.vue#${n}`)?.confidence, "exact", n);
    assert.equal(edge(json, "file::src/A.vue", "declares", `ts::src/A.vue#${n}`), undefined, `file does not declare ${n}`);
  }
  assert.equal(edge(json, "ts::src/A.vue#P", "declares", "ts::src/A.vue#P.a")?.confidence, "exact");
  assert.deepEqual(node(json, "ts::src/A.vue#reload").facets, { "ts.kind": "function", "ts.exported": "false", "ts.async": "false" });
});

test("script spans map 1:1 to the original .vue file", () => {
  const src = "<template>\n  <div/>\n</template>\n\n<script setup lang=\"ts\">\nimport x from 'y'\n\n  function here() {\n  }\n</script>\n";
  const { json } = analyze({ "src/A.vue": src });
  assert.deepEqual(node(json, "ts::src/A.vue#here").span, { path: "src/A.vue", l1: 8, c1: 3, l2: 9, c2: 4 });
});

test("CRLF .vue keeps line mapping", () => {
  const src = "<template>\r\n  <div/>\r\n</template>\r\n<script setup lang=\"ts\">\r\nfunction here() {\r\n}\r\n</script>\r\n";
  const { json } = analyze({ "src/A.vue": src });
  assert.deepEqual(node(json, "ts::src/A.vue#here").span, { path: "src/A.vue", l1: 5, c1: 1, l2: 6, c2: 2 });
});

test("component tree: Exact through imports (case and dashes ignored)", () => {
  const { json } = analyze({
    "src/App.vue": "<script setup lang=\"ts\">\nimport OrderList from '@/List.vue'\nimport { Row } from './Row.vue'\nimport Detail from './Detail.vue'\n</script>\n<template>\n  <div>\n    <OrderList />\n    <order-list />\n    <row/>\n    <detail></detail>\n    <RouterView /><el-button>x</el-button><section/>\n  </div>\n</template>\n",
    "src/List.vue": "<script setup>\nconst x = 1\n</script>\n<template><div/></template>\n",
    "src/Row.vue": "<script setup>\nconst x = 1\n</script>\n<template><div/></template>\n",
    "src/Detail.vue": "<script setup>\nconst x = 1\n</script>\n<template><div/></template>\n",
  });
  const refs = json.edges.filter((e) => e.kind === "references");
  assert.deepEqual(refs.map((e) => `${e.from}>${e.to}:${e.confidence}`), [
    "vue::src/App.vue>vue::src/Detail.vue:exact",
    "vue::src/App.vue>vue::src/List.vue:exact",
    "vue::src/App.vue>vue::src/Row.vue:exact",
  ]);
  assert.deepEqual(json.diagnostics, []);
  assert.ok(edge(json, "file::src/App.vue", "depends_on", "file::src/List.vue"), "import of a .vue file resolves to the file");
});

test("component tree: Heuristic by base name, one match gives vue.resolved=name, several give vue.candidates", () => {
  const { json } = analyze({
    "src/App.vue": "<template><Foo/><my-bar/><Baz/><Self/><NoMatch/></template>\n",
    "src/Foo.vue": "<template><div/></template>\n",
    "src/a/Bar.vue": "<template><div/></template>\n",
    "src/b/Baz.vue": "<template><div/></template>\n",
    "src/c/Baz.vue": "<template><div/></template>\n",
    "src/MyBar.vue": "<template><div/></template>\n",
  });
  const refs = json.edges.filter((e) => e.kind === "references" && e.from === "vue::src/App.vue");
  const key = (e) => `${e.to}:${e.confidence}:${JSON.stringify(e.facets)}`;
  assert.deepEqual(refs.map(key), [
    'vue::src/Foo.vue:heuristic:{"vue.resolved":"name"}',
    'vue::src/MyBar.vue:heuristic:{"vue.resolved":"name"}',
    'vue::src/b/Baz.vue:heuristic:{"vue.candidates":"2"}',
    'vue::src/c/Baz.vue:heuristic:{"vue.candidates":"2"}',
  ]);
});

test("a component tag never references its own file heuristically", () => {
  const { json } = analyze({ "src/Tree.vue": "<template><Tree/></template>\n" });
  assert.deepEqual(json.edges.filter((e) => e.kind === "references"), []);
});

test(".vue without a script: component node, no declarations, frontend.vue-no-script", () => {
  const { json } = analyze({ "src/A.vue": "<template><div>x</div></template>\n" });
  assert.deepEqual(ids(json), ["file::src/A.vue", "vue::src/A.vue"]);
  const d = diag(json, "frontend.vue-no-script");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/A.vue");
  assert.equal(node(json, "vue::src/A.vue").facets["vue.setup"], "false");
});

test("invalid template gives frontend.vue-parse-error and keeps script facts", () => {
  const { json } = analyze({ "src/A.vue": "<script setup lang=\"ts\">\nfunction ok() {}\n</script>\n<template>\n  <div><span></div>\n</template>\n" });
  const d = diag(json, "frontend.vue-parse-error");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/A.vue");
  assert.ok(node(json, "ts::src/A.vue#ok"));
});

test("script syntax error in a .vue gives frontend.syntax-error with the original line", () => {
  const { json } = analyze({ "src/A.vue": "<template><div/></template>\n<script setup lang=\"ts\">\nfunction ok() {}\nconst = = 1\n</script>\n" });
  const d = diag(json, "frontend.syntax-error");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/A.vue");
  assert.equal(d[0].line, 4);
  assert.ok(node(json, "ts::src/A.vue#ok"));
});

test("http call sites inside a .vue script carry language vue", () => {
  const { json } = analyze({ "src/A.vue": "<script setup lang=\"ts\">\nconst r = await fetch('/api/x')\n</script>\n" });
  assert.deepEqual(json.calls, [{ path: "src/A.vue", span: { l1: 2, c1: 17, l2: 2, c2: 32 }, method: "GET", rawPath: "/api/x", language: "vue" }]);
});
