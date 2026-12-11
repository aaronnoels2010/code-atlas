import test from "node:test";
import assert from "node:assert/strict";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import { fileURLToPath } from "node:url";
import { buildRequest, run, rmRepo } from "./helpers.mjs";

const fixture = path.resolve(path.dirname(fileURLToPath(import.meta.url)), "../../../../fixtures/vue-ts");

const FILES = ["src/App.vue", "src/api/orders.ts", "src/components/OrderDetail.vue", "src/components/OrderList.vue", "src/components/OrderRow.vue", "src/main.ts", "src/types.d.ts", "src/types.ts", "src/util/format.ts"];

// Expected facts, transcribed from fixtures/vue-ts/README.md sections 2, 3 and 4.
const EXPECTED_NODES = {
  "file::src/main.ts": ["file", "main.ts"],
  "file::src/types.ts": ["file", "types.ts"],
  "file::src/util/format.ts": ["file", "format.ts"],
  "file::src/api/orders.ts": ["file", "orders.ts"],
  "file::src/App.vue": ["file", "App.vue"],
  "file::src/components/OrderList.vue": ["file", "OrderList.vue"],
  "file::src/components/OrderRow.vue": ["file", "OrderRow.vue"],
  "file::src/components/OrderDetail.vue": ["file", "OrderDetail.vue"],
  "vue::src/App.vue": ["type", "App"],
  "vue::src/components/OrderList.vue": ["type", "OrderList"],
  "vue::src/components/OrderRow.vue": ["type", "OrderRowItem"],
  "vue::src/components/OrderDetail.vue": ["type", "OrderDetail"],
  "ts::src/types.ts#Order": ["type", "Order"],
  "ts::src/types.ts#Order.id": ["field", "id"],
  "ts::src/types.ts#Order.total": ["field", "total"],
  "ts::src/types.ts#OrderId": ["type", "OrderId"],
  "ts::src/types.ts#Status": ["type", "Status"],
  "ts::src/util/format.ts#formatOrder": ["callable", "formatOrder"],
  "ts::src/util/format.ts#formatTotal": ["callable", "formatTotal"],
  "ts::src/api/orders.ts#IOrdersApi": ["type", "IOrdersApi"],
  "ts::src/api/orders.ts#IOrdersApi.list": ["callable", "list"],
  "ts::src/api/orders.ts#IOrdersApi.get": ["callable", "get"],
  "ts::src/api/orders.ts#OrdersApi": ["type", "OrdersApi"],
  "ts::src/api/orders.ts#OrdersApi.list": ["callable", "list"],
  "ts::src/api/orders.ts#OrdersApi.get": ["callable", "get"],
  "ts::src/api/orders.ts#OrdersApi.create": ["callable", "create"],
  "ts::src/api/orders.ts#OrdersApi.remove": ["callable", "remove"],
  "ts::src/api/orders.ts#OrdersApi.base": ["callable", "base"],
  "ts::src/api/orders.ts#listOrders": ["callable", "listOrders"],
  "ts::src/components/OrderList.vue#reload": ["callable", "reload"],
  "ts::src/components/OrderDetail.vue#load": ["callable", "load"],
  "ext::npm:vue": ["external", "vue"],
  "ext::npm:axios": ["external", "axios"],
};

const EXPECTED_FACETS = {
  "vue::src/App.vue": { "vue.component": "true", "vue.setup": "true", "core.language": "vue" },
  "vue::src/components/OrderRow.vue": { "vue.component": "true", "vue.setup": "false", "core.language": "vue" },
  "ts::src/types.ts#Order": { "ts.kind": "interface", "ts.exported": "true" },
  "ts::src/types.ts#Status": { "ts.kind": "enum", "ts.exported": "true" },
  "ts::src/types.ts#OrderId": { "ts.kind": "type", "ts.exported": "true" },
  "ts::src/types.ts#Order.id": { "ts.kind": "property" },
  "ts::src/util/format.ts#formatTotal": { "ts.kind": "function", "ts.exported": "true", "ts.async": "false" },
  "ts::src/api/orders.ts#IOrdersApi.get": { "ts.kind": "signature", "ts.static": "false", "ts.async": "false" },
  "ts::src/api/orders.ts#OrdersApi": { "ts.kind": "class", "ts.exported": "true" },
  "ts::src/api/orders.ts#OrdersApi.get": { "ts.kind": "method", "ts.static": "false", "ts.async": "true" },
  "ts::src/api/orders.ts#OrdersApi.base": { "ts.kind": "method", "ts.static": "true", "ts.async": "true" },
  "ts::src/api/orders.ts#listOrders": { "ts.kind": "function", "ts.exported": "true", "ts.async": "true" },
  "ts::src/components/OrderList.vue#reload": { "ts.kind": "function", "ts.exported": "false", "ts.async": "false" },
  "ts::src/components/OrderDetail.vue#load": { "ts.kind": "function", "ts.exported": "false", "ts.async": "false" },
};

const D = "declares", DEP = "depends_on", C = "calls", R = "references", IMPL = "implements";
const EXPECTED_EDGES = [
  ["file::src/types.ts", D, "ts::src/types.ts#Order"],
  ["file::src/types.ts", D, "ts::src/types.ts#OrderId"],
  ["file::src/types.ts", D, "ts::src/types.ts#Status"],
  ["file::src/util/format.ts", D, "ts::src/util/format.ts#formatOrder"],
  ["file::src/util/format.ts", D, "ts::src/util/format.ts#formatTotal"],
  ["file::src/api/orders.ts", D, "ts::src/api/orders.ts#IOrdersApi"],
  ["file::src/api/orders.ts", D, "ts::src/api/orders.ts#OrdersApi"],
  ["file::src/api/orders.ts", D, "ts::src/api/orders.ts#listOrders"],
  ["file::src/App.vue", D, "vue::src/App.vue"],
  ["file::src/components/OrderList.vue", D, "vue::src/components/OrderList.vue"],
  ["file::src/components/OrderRow.vue", D, "vue::src/components/OrderRow.vue"],
  ["file::src/components/OrderDetail.vue", D, "vue::src/components/OrderDetail.vue"],
  ["ts::src/types.ts#Order", D, "ts::src/types.ts#Order.id"],
  ["ts::src/types.ts#Order", D, "ts::src/types.ts#Order.total"],
  ["ts::src/api/orders.ts#IOrdersApi", D, "ts::src/api/orders.ts#IOrdersApi.list"],
  ["ts::src/api/orders.ts#IOrdersApi", D, "ts::src/api/orders.ts#IOrdersApi.get"],
  ["ts::src/api/orders.ts#OrdersApi", D, "ts::src/api/orders.ts#OrdersApi.list"],
  ["ts::src/api/orders.ts#OrdersApi", D, "ts::src/api/orders.ts#OrdersApi.get"],
  ["ts::src/api/orders.ts#OrdersApi", D, "ts::src/api/orders.ts#OrdersApi.create"],
  ["ts::src/api/orders.ts#OrdersApi", D, "ts::src/api/orders.ts#OrdersApi.remove"],
  ["ts::src/api/orders.ts#OrdersApi", D, "ts::src/api/orders.ts#OrdersApi.base"],
  ["vue::src/components/OrderList.vue", D, "ts::src/components/OrderList.vue#reload"],
  ["vue::src/components/OrderDetail.vue", D, "ts::src/components/OrderDetail.vue#load"],
  ["file::src/main.ts", DEP, "ext::npm:vue"],
  ["file::src/main.ts", DEP, "file::src/App.vue"],
  ["file::src/App.vue", DEP, "file::src/components/OrderList.vue"],
  ["file::src/App.vue", DEP, "file::src/components/OrderDetail.vue"],
  ["file::src/components/OrderList.vue", DEP, "file::src/api/orders.ts"],
  ["file::src/components/OrderList.vue", DEP, "file::src/components/OrderRow.vue"],
  ["file::src/components/OrderRow.vue", DEP, "ext::npm:vue"],
  ["file::src/components/OrderRow.vue", DEP, "file::src/util/format.ts"],
  ["file::src/components/OrderDetail.vue", DEP, "file::src/api/orders.ts"],
  ["file::src/api/orders.ts", DEP, "ext::npm:axios"],
  ["file::src/util/format.ts", DEP, "file::src/types.ts"],
  ["ts::src/api/orders.ts#listOrders", C, "ts::src/api/orders.ts#OrdersApi.list"],
  ["ts::src/components/OrderList.vue#reload", C, "ts::src/api/orders.ts#listOrders"],
  ["ts::src/components/OrderDetail.vue#load", C, "ts::src/api/orders.ts#OrdersApi.get"],
  ["ts::src/api/orders.ts#listOrders", R, "ts::src/api/orders.ts#OrdersApi"],
  ["vue::src/App.vue", R, "vue::src/components/OrderList.vue"],
  ["vue::src/App.vue", R, "vue::src/components/OrderDetail.vue"],
  ["vue::src/components/OrderList.vue", R, "vue::src/components/OrderRow.vue"],
  ["ts::src/api/orders.ts#OrdersApi", IMPL, "ts::src/api/orders.ts#IOrdersApi"],
].map(([f, k, t]) => `${f}|${k}|${t}|exact`);

// README section 4: [line, col, method, rawPath]
const EXPECTED_CALLS = [
  [12, 12, "GET", "/api/orders"],
  [15, 12, "GET", "/api/orders/{}"],
  [18, 12, "POST", "/api/orders"],
  [21, 12, "DELETE", null],
  [24, 11, "GET", "/api/missing"],
  [25, 11, "GET", "/api/orders/new"],
  [26, 11, "GET", null],
];

test("fixture vue-ts: nodes, edges and calls equal the README tables", () => {
  const tmp = fs.realpathSync(fs.mkdtempSync(path.join(os.tmpdir(), "ca-fx-")));
  try {
    const repo = path.join(tmp, "vue-ts");
    fs.cpSync(fixture, repo, { recursive: true });
    const r = run(buildRequest(repo, FILES), { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    const json = r.json;

    const gotNodes = Object.fromEntries(json.nodes.map((n) => [n.id, [n.kind, n.name]]));
    assert.deepEqual(gotNodes, EXPECTED_NODES);
    const byId = new Map(json.nodes.map((n) => [n.id, n]));
    for (const [id, facets] of Object.entries(EXPECTED_FACETS)) assert.deepEqual(byId.get(id).facets, facets, id);
    for (const [id, n] of byId) {
      if (id.startsWith("file::")) assert.deepEqual(n.facets, { "core.language": id.endsWith(".vue") ? "vue" : "typescript" }, id);
    }

    const gotEdges = json.edges.map((e) => `${e.from}|${e.kind}|${e.to}|${e.confidence}`).sort();
    assert.deepEqual(gotEdges, [...EXPECTED_EDGES].sort());
    assert.ok(!json.edges.some((e) => e.from === "file::src/components/OrderList.vue" && e.to.endsWith("#reload")));

    assert.deepEqual(json.calls.map((c) => [c.span.l1, c.span.c1, c.method, c.rawPath]), EXPECTED_CALLS);
    assert.ok(json.calls.every((c) => c.path === "src/api/orders.ts" && c.language === "typescript"));
    assert.deepEqual(json.diagnostics, []);
  } finally {
    rmRepo(tmp);
  }
});
