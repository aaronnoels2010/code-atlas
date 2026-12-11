// React JSX usage edges and Angular component/template facts (run 20261211-react-angular-support).
import test from "node:test";
import assert from "node:assert/strict";
import { buildRequest, diag, edge, makeRepo, node as nodeOf, rmRepo, run } from "./helpers.mjs";

function languageOf(p) {
  if (p.endsWith(".html")) return "angular-template";
  if (p.endsWith(".vue")) return "vue";
  return "typescript";
}

function go(files) {
  const repo = makeRepo(files);
  try {
    const req = buildRequest(repo, Object.keys(files));
    for (const f of req.files) f.language = languageOf(f.path);
    const r = run(req, { cwd: repo });
    assert.equal(r.status, 0, r.stderr);
    return r.json;
  } finally {
    rmRepo(repo);
  }
}

const REACT_FILES = {
  "src/main.tsx": `import { createRoot } from "react-dom/client";\nimport App from "./App";\ncreateRoot(document.getElementById("root")!).render(<App />);\n`,
  "src/App.tsx": `import { Greeting } from "./components/Greeting";\nimport { UserBadge } from "./components/UserBadge";\nexport default function App() {\n  return (<main><Greeting name="Ada" /><UserBadge userId={7} /></main>);\n}\n`,
  "src/components/Greeting.tsx": `import { useState } from "react";\nexport function Greeting(props: { name: string }) { const [n] = useState(0); return <p>Hello {props.name} ({n})</p>; }\n`,
  "src/components/UserBadge.jsx": `export function UserBadge(props) { return <strong>#{props.userId}</strong>; }\n`,
};

test("React: JSX usages in .tsx and .jsx give calls edges with facet react.jsx=true", () => {
  const json = go(REACT_FILES);
  const app = "ts::src/App.tsx#App";
  const greeting = edge(json, app, "calls", "ts::src/components/Greeting.tsx#Greeting");
  assert.ok(greeting, JSON.stringify(json.edges));
  assert.equal(greeting.facets["react.jsx"], "true");
  assert.equal(greeting.confidence, "exact");
  const badge = edge(json, app, "calls", "ts::src/components/UserBadge.jsx#UserBadge");
  assert.ok(badge, JSON.stringify(json.edges));
  assert.equal(badge.facets["react.jsx"], "true");
  // Lowercase DOM tags (<main>, <p>, <strong>) give no JSX edge.
  const jsxEdges = json.edges.filter((e) => e.facets["react.jsx"] === "true");
  assert.equal(jsxEdges.length, 2, JSON.stringify(jsxEdges));
  assert.ok(edge(json, "file::src/components/Greeting.tsx", "depends_on", "ext::npm:react"));
  assert.ok(nodeOf(json, "ts::src/components/UserBadge.jsx#UserBadge"), "the .jsx callable is emitted");
});

const ROUTER_FILES = {
  "src/main.tsx": `import App from "./App";\nimport { createRoot } from "react-dom/client";\ncreateRoot(document.getElementById("root")!).render(<App />);\n`,
  "src/App.tsx": `import { Route, Routes } from "react-router";\nimport { Home } from "./pages/Home";\nimport { UserPage } from "./pages/UserPage";\nexport default function App() {\n  return (<Routes><Route path="/" element={<Home />} /><Route path="/users/:id" element={<UserPage />} /><Route path="/gone" element={<Missing />} /><Route element={<Home />} /></Routes>);\n}\n`,
  "src/pages/Home.tsx": `export function Home() { return <p>Home</p>; }\n`,
  "src/pages/UserPage.tsx": `export function UserPage() { return <p>User</p>; }\n`,
};

test("React Router: Route elements become endpoint nodes with a references edge to the page component", () => {
  const json = go(ROUTER_FILES);
  const home = nodeOf(json, "route::/@src/App.tsx");
  assert.ok(home, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.equal(home.kind, "endpoint");
  assert.equal(home.facets["ui.route"], "/");
  assert.equal(home.facets["ui.framework"], "react-router");
  assert.ok(edge(json, "route::/@src/App.tsx", "references", "ts::src/pages/Home.tsx#Home"), JSON.stringify(json.edges));
  const users = nodeOf(json, "route::/users/:id@src/App.tsx");
  assert.ok(users, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.ok(edge(json, "route::/users/:id@src/App.tsx", "references", "ts::src/pages/UserPage.tsx#UserPage"));
  // An unresolved element keeps the route node, without an edge.
  const gone = nodeOf(json, "route::/gone@src/App.tsx");
  assert.ok(gone, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.ok(!json.edges.some((e) => e.from === "route::/gone@src/App.tsx"));
  // A Route without a path attribute gives no node.
  assert.ok(!json.nodes.some((n) => n.id.includes("undefined")));
});

test("React Router: a local Route component without a react-router import gives no route node", () => {
  const json = go({
    "src/App.tsx": `function Route() { return null; }\nexport function App() { return <Route path="/local" element={<div />} />; }\n`,
  });
  assert.ok(!json.nodes.some((n) => n.kind === "endpoint"), JSON.stringify(json.nodes.map((n) => n.id)));
});

test("React Router: a conditional element form keeps the route node without an edge", () => {
  const json = go({
    "src/App.tsx": `import { Route, Routes } from "react-router";\nimport { Home } from "./Home";\nexport function App(props: { ok: boolean }) {\n  return (<Routes><Route path="/cond" element={props.ok ? <Home /> : <Home />} /></Routes>);\n}\n`,
    "src/Home.tsx": `export function Home() { return <p>Home</p>; }\n`,
  });
  assert.ok(nodeOf(json, "route::/cond@src/App.tsx"), JSON.stringify(json.nodes.map((n) => n.id)));
  assert.ok(!json.edges.some((e) => e.from === "route::/cond@src/App.tsx"));
});

const ANGULAR_FILES = {
  "src/app/child/child.component.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-child", standalone: true, template: \`<button (click)="select()">Pick</button>\` })\nexport class ChildComponent { selected = false; select(): void { this.selected = true; } }\n`,
  "src/app/app.component.ts": `import { Component } from "@angular/core";\nimport { ChildComponent } from "./child/child.component";\n@Component({ selector: "app-root", standalone: true, imports: [ChildComponent], templateUrl: "./app.component.html" })\nexport class AppComponent { title = "Demo"; onChildPicked(): void {} }\n`,
  "src/app/app.component.html": `<h1>{{ title }}</h1>\n<app-child (click)="onChildPicked()"></app-child>\n`,
};

const APP = "ts::src/app/app.component.ts#AppComponent";
const CHILD = "ts::src/app/child/child.component.ts#ChildComponent";

test("Angular: component facets, template depends_on, references and event calls edges", () => {
  const json = go(ANGULAR_FILES);
  const appNode = nodeOf(json, APP);
  assert.ok(appNode, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.equal(appNode.facets["angular.component"], "true");
  assert.equal(appNode.facets["angular.selector"], "app-root");
  assert.equal(appNode.facets["angular.standalone"], "true");
  const childNode = nodeOf(json, CHILD);
  assert.ok(childNode);
  assert.equal(childNode.facets["angular.component"], "true");
  assert.equal(childNode.facets["angular.selector"], "app-child");
  assert.equal(childNode.facets["angular.standalone"], "true");

  assert.ok(edge(json, APP, "depends_on", "file::src/app/app.component.html"), JSON.stringify(json.edges));
  const ref = edge(json, APP, "references", CHILD);
  assert.ok(ref, JSON.stringify(json.edges));
  assert.ok(ref.facets["angular.imports"] === "true" || ref.facets["angular.template"] === "true", JSON.stringify(ref));

  const picked = edge(json, APP, "calls", "ts::src/app/app.component.ts#AppComponent.onChildPicked");
  assert.ok(picked, JSON.stringify(json.edges));
  assert.equal(picked.facets["angular.event"], "click");

  const select = edge(json, CHILD, "calls", "ts::src/app/child/child.component.ts#ChildComponent.select");
  assert.ok(select, JSON.stringify(json.edges));
  assert.equal(select.facets["angular.event"], "click");
});

test("Angular: hostile template (repeated unterminated <div) finishes fast and yields no tags", () => {
  const hostile = "<div ".repeat(88000); // ~440KB, no ">" anywhere (was quadratic in the regex tag scan)
  const t0 = Date.now();
  const json = go({
    "src/app/app.component.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-root", standalone: true, templateUrl: "./app.component.html" })\nexport class AppComponent {}\n`,
    "src/app/app.component.html": hostile,
  });
  const elapsed = Date.now() - t0;
  assert.ok(elapsed < 5000, `elapsed ${elapsed}ms`);
  assert.ok(nodeOf(json, APP), "the component node survives the hostile template");
  assert.ok(edge(json, APP, "depends_on", "file::src/app/app.component.html"));
  assert.ok(!json.edges.some((e) => e.facets["angular.template"] === "true"), "no completed tag, no template edge");
});

const SHARED_TWO = `import { Component } from "@angular/core";\n@Component({ selector: "app-one", standalone: true, template: "" })\nexport class OneComponent {}\n@Component({ selector: "app-two", standalone: true, template: "" })\nexport class TwoComponent {}\n`;
const ONE = "ts::src/app/shared.ts#OneComponent";
const TWO = "ts::src/app/shared.ts#TwoComponent";

test("Angular: imports edges go only to the imported component class", () => {
  const json = go({
    "src/app/shared.ts": SHARED_TWO,
    "src/app/app.component.ts": `import { Component } from "@angular/core";\nimport { OneComponent } from "./shared";\n@Component({ selector: "app-root", standalone: true, imports: [OneComponent], template: "" })\nexport class AppComponent {}\n`,
  });
  const refs = json.edges.filter((e) => e.from === APP && e.kind === "references" && e.facets["angular.imports"] === "true");
  assert.deepEqual(refs.map((e) => e.to), [ONE], JSON.stringify(json.edges));
  assert.ok(!edge(json, APP, "references", TWO));
});

test("Angular: aliased imports edge goes to the imported original class", () => {
  const json = go({
    "src/app/shared.ts": SHARED_TWO,
    "src/app/app.component.ts": `import { Component } from "@angular/core";\nimport { OneComponent as OC } from "./shared";\n@Component({ selector: "app-root", standalone: true, imports: [OC], template: "" })\nexport class AppComponent {}\n`,
  });
  const refs = json.edges.filter((e) => e.from === APP && e.kind === "references" && e.facets["angular.imports"] === "true");
  assert.deepEqual(refs.map((e) => e.to), [ONE], JSON.stringify(json.edges));
  assert.ok(!edge(json, APP, "references", TWO));
});

test("Angular: aliased Component decorator counts and selector lists split for matching", () => {
  const json = go({
    "src/app/child/child.component.ts": `import { Component as NgComponent } from "@angular/core";\n@NgComponent({ selector: "app-child-a, app-child-b", standalone: true, template: "" })\nexport class ChildComponent {}\n`,
    "src/app/app.component.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-root", standalone: true, template: "<app-child-b></app-child-b>" })\nexport class AppComponent {}\n`,
  });
  const childNode = nodeOf(json, CHILD);
  assert.ok(childNode, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.equal(childNode.facets["angular.component"], "true");
  assert.equal(childNode.facets["angular.selector"], "app-child-a, app-child-b", "facet keeps the original string");
  const ref = edge(json, APP, "references", CHILD);
  assert.ok(ref, JSON.stringify(json.edges));
  assert.equal(ref.facets["angular.template"], "true");
});

test("Angular: default import edges to the default-exported component", () => {
  const json = go({
    "src/app/child/child.component.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-child", standalone: true, template: "" })\nexport default class ChildComponent {}\n`,
    "src/app/app.component.ts": `import { Component } from "@angular/core";\nimport ChildComponent from "./child/child.component";\n@Component({ selector: "app-root", standalone: true, imports: [ChildComponent], template: "" })\nexport class AppComponent {}\n`,
  });
  const refs = json.edges.filter((e) => e.from === APP && e.kind === "references" && e.facets["angular.imports"] === "true");
  assert.deepEqual(refs.map((e) => e.to), [CHILD], JSON.stringify(json.edges));
});

test("Angular: a templateUrl that does not resolve gives frontend.angular-template-missing", () => {
  const json = go({
    "src/app/app.component.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-root", standalone: true, templateUrl: "./missing.html" })\nexport class AppComponent {}\n`,
  });
  const d = diag(json, "frontend.angular-template-missing");
  assert.equal(d.length, 1, JSON.stringify(json.diagnostics));
  assert.ok(!json.edges.some((e) => e.from === APP && e.kind === "depends_on" && e.to.includes("missing")));
});
