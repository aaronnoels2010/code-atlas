import test from "node:test";
import assert from "node:assert/strict";
import { analyze, ids, diag, node } from "./helpers.mjs";

test("frontend.source-too-large: file over maxFileBytes is skipped without a file node", () => {
  const { json } = analyze({ "src/big.ts": "export const a = 1\n" + "// pad\n".repeat(20), "src/ok.ts": "export const b = 1\n" }, { limits: { maxFileBytes: 100 } });
  assert.deepEqual(ids(json), ["file::src/ok.ts"]);
  const d = diag(json, "frontend.source-too-large");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/big.ts");
});

test("a file of exactly maxFileBytes is analyzed", () => {
  const text = "export const a = 1\n";
  const { json } = analyze({ "src/a.ts": text }, { limits: { maxFileBytes: Buffer.byteLength(text) } });
  assert.deepEqual(diag(json, "frontend.source-too-large"), []);
  assert.ok(node(json, "file::src/a.ts"));
});

test("frontend.too-many-files: the first maxFiles in sorted order are analyzed, one diagnostic", () => {
  const files = { "src/c.ts": "export const c = 1\n", "src/a.ts": "export const a = 1\n", "src/b.ts": "export const b = 1\n" };
  const { json } = analyze(files, { limits: { maxFiles: 2 } });
  assert.deepEqual(ids(json).filter((i) => i.startsWith("file::")), ["file::src/a.ts", "file::src/b.ts"]);
  const d = diag(json, "frontend.too-many-files");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, null);
});

test("frontend.syntax-error: one per file, file still analyzed, first error line and count", () => {
  const { json } = analyze({ "src/a.ts": "export function ok() {}\nconst = = 1\nlet x = ;\nexport function after() {}\n" });
  const d = diag(json, "frontend.syntax-error");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/a.ts");
  assert.equal(d[0].line, 2);
  assert.match(d[0].message, /\d+ syntax error/);
  assert.ok(node(json, "ts::src/a.ts#ok"));
  assert.ok(node(json, "ts::src/a.ts#after"));
});

test("frontend.too-many-calls: first maxCalls in source order kept, one diagnostic", () => {
  const { json } = analyze({ "src/a.ts": "fetch('/1')\nfetch('/2')\nfetch('/3')\n", "src/b.ts": "fetch('/4')\n" }, { limits: { maxCalls: 2 } });
  assert.deepEqual(json.calls.map((c) => c.rawPath), ["/1", "/2"]);
  assert.equal(diag(json, "frontend.too-many-calls").length, 1);
});

test("frontend.file-unreadable: missing file", () => {
  const { json } = analyze({ "src/a.ts": "export const a = 1\n" }, { paths: ["src/a.ts", "src/gone.ts"] });
  assert.deepEqual(ids(json), ["file::src/a.ts"]);
  const d = diag(json, "frontend.file-unreadable");
  assert.equal(d.length, 1);
  assert.equal(d[0].path, "src/gone.ts");
});

test("frontend.file-unreadable: path that leaves the repo", () => {
  const { json } = analyze({ "src/a.ts": "export const a = 1\n" }, { paths: ["src/a.ts", "../outside.ts", "/etc/hosts"] });
  assert.equal(diag(json, "frontend.file-unreadable").length, 2);
  assert.deepEqual(ids(json), ["file::src/a.ts"]);
});

test("per-code cap: at most maxDiagnosticsPerCode then one <code>-more with the count", () => {
  const files = {};
  for (let i = 0; i < 5; i++) files[`src/f${i}.ts`] = "export const a = ;\n";
  const { json } = analyze(files, { limits: { maxDiagnosticsPerCode: 3 } });
  assert.equal(diag(json, "frontend.syntax-error").length, 3);
  const more = diag(json, "frontend.syntax-error-more");
  assert.equal(more.length, 1);
  assert.match(more[0].message, /2/);
});

test("unresolved-import cap gives frontend.unresolved-import-more", () => {
  const src = Array.from({ length: 5 }, (_, i) => `import a${i} from './missing${i}'`).join("\n") + "\n";
  const { json } = analyze({ "src/a.ts": src }, { limits: { maxDiagnosticsPerCode: 2 } });
  assert.equal(diag(json, "frontend.unresolved-import").length, 2);
  assert.match(diag(json, "frontend.unresolved-import-more")[0].message, /3/);
  assert.equal(json.edges.filter((e) => e.kind === "depends_on").length, 5, "edges are not capped");
});
