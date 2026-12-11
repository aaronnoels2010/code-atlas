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

const ROUTER_OBJECT_FILES = {
  "src/main.tsx": `import { RouterProvider } from "react-router";\nimport { router } from "./router";\nimport { createRoot } from "react-dom/client";\ncreateRoot(document.getElementById("root")!).render(<RouterProvider router={router} />);\n`,
  "src/router.ts": `import { createBrowserRouter } from "react-router";\nimport { Root } from "./Root";\nimport { Home } from "./pages/Home";\nimport { UserPage } from "./pages/UserPage";\nimport { ROUTES } from "./shared/constants/routes";\nexport const router = createBrowserRouter([{ Component: Root, children: [{ index: true, Component: Home }, { path: ROUTES.USER.PATH, Component: UserPage }, { path: "/plain", Component: Home }] }]);\n`,
  "src/shared/constants/routes.ts": `export const ROUTES = { USER: { PATH: "/users/:id" } } as const;\n`,
  "src/Root.tsx": `export function Root() { return <main />; }\n`,
  "src/pages/Home.tsx": `export function Home() { return <p>Home</p>; }\n`,
  "src/pages/UserPage.tsx": `export function UserPage() { return <p>User</p>; }\n`,
};

test("React data router: route objects with constant and literal paths become endpoint nodes", () => {
  const json = go(ROUTER_OBJECT_FILES);
  const users = nodeOf(json, "route::/users/:id@src/router.ts");
  assert.ok(users, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.equal(users.kind, "endpoint");
  assert.equal(users.facets["ui.framework"], "react-router");
  assert.ok(edge(json, "route::/users/:id@src/router.ts", "references", "ts::src/pages/UserPage.tsx#UserPage"), JSON.stringify(json.edges));
  assert.ok(nodeOf(json, "route::/plain@src/router.ts"));
  assert.ok(edge(json, "route::/plain@src/router.ts", "references", "ts::src/pages/Home.tsx#Home"));
  const index = nodeOf(json, "route::(index)#1@src/router.ts");
  assert.ok(index, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.equal(index.facets["ui.route"], "");
  assert.equal(index.name, "(index)");
  const layout = nodeOf(json, "route::(layout)#1@src/router.ts");
  assert.ok(layout, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.ok(edge(json, "route::(layout)#1@src/router.ts", "references", "ts::src/Root.tsx#Root"));
});

test("React data router: a template-constant path resolves through the const object", () => {
  const json = go({
    "src/router.ts": `import { createBrowserRouter } from "react-router";\nimport { ROUTES } from "./shared/constants/routes";\nimport { Page } from "./Page";\nexport const router = createBrowserRouter([{ path: ROUTES.BASE.OVERVIEW, Component: Page }]);\n`,
    "src/shared/constants/routes.ts": `const BASE = "/base";\nexport const ROUTES = { BASE: { OVERVIEW: \`\${BASE}/overview\` } };\n`,
    "src/Page.tsx": `export function Page() { return <p>P</p>; }\n`,
  });
  const route = nodeOf(json, "route::/base/overview@src/router.ts");
  assert.ok(route, JSON.stringify(json.nodes.map((n) => n.id)));
  assert.ok(edge(json, "route::/base/overview@src/router.ts", "references", "ts::src/Page.tsx#Page"));
});

test("Angular and Vue shaped route objects become endpoint nodes", () => {
  const angular = go({
    "src/app/app.routes.ts": `import { Routes } from "@angular/router";\nimport { AdminPage } from "./admin.page";\nexport const routes: Routes = [{ path: "admin", component: AdminPage }];\n`,
    "src/app/admin.page.ts": `import { Component } from "@angular/core";\n@Component({ selector: "app-admin", standalone: true, template: "" })\nexport class AdminPage {}\n`,
  });
  const ng = nodeOf(angular, "route::admin@src/app/app.routes.ts");
  assert.ok(ng, JSON.stringify(angular.nodes.map((n) => n.id)));
  assert.equal(ng.facets["ui.framework"], "angular-router");
  assert.ok(edge(angular, "route::admin@src/app/app.routes.ts", "references", "ts::src/app/admin.page.ts#AdminPage"), JSON.stringify(angular.edges));

  const vue = go({
    "src/router.ts": `import { createRouter, createWebHistory } from "vue-router";\nimport VPage from "./pages/VPage.vue";\nexport const router = createRouter({ history: createWebHistory(), routes: [{ path: "/v", component: VPage }] });\n`,
    "src/pages/VPage.vue": `<template><p>V</p></template>\n`,
  });
  const v = nodeOf(vue, "route::/v@src/router.ts");
  assert.ok(v, JSON.stringify(vue.nodes.map((n) => n.id)));
  assert.equal(v.facets["ui.framework"], "vue-router");
  assert.ok(edge(vue, "route::/v@src/router.ts", "references", "vue::src/pages/VPage.vue"), JSON.stringify(vue.edges));
});

test("Object routes: a path-only navigation item in a router-imported file gives no endpoint node", () => {
  const json = go({
    "src/Layout.tsx": `import { Link } from "react-router";\nconst items = [{ path: "/nav", icon: Link, label: "Nav" }];\nexport function Layout() { return <nav>{items.length}</nav>; }\n`,
  });
  assert.ok(!json.nodes.some((n) => n.kind === "endpoint"), JSON.stringify(json.nodes.map((n) => n.id)));
});

test("Object routes without a router import give no endpoint node", () => {
  const json = go({
    "src/a.ts": `class Page {}\nexport const cfg = [{ path: "/x", component: Page }];\n`,
  });
  assert.ok(!json.nodes.some((n) => n.kind === "endpoint"), JSON.stringify(json.nodes.map((n) => n.id)));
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

test("core.test and core.generated facets mark test and generated files and their declarations", () => {
  const json = go({
    "src/App.tsx": `export function App() { return <p>App</p>; }\n`,
    "src/__tests__/App.test.tsx": `export function AppTestDouble() { return <p>T</p>; }\n`,
    "src/gen/api.ts": `// @generated by orval v7\nimport { useState } from "react";\nexport function useGetThings() { const [x] = useState(0); return x; }\n`,
  });
  const testFile = nodeOf(json, "file::src/__tests__/App.test.tsx");
  assert.equal(testFile.facets["core.test"], "true", JSON.stringify(testFile));
  assert.equal(nodeOf(json, "ts::src/__tests__/App.test.tsx#AppTestDouble").facets["core.test"], "true");
  const genFile = nodeOf(json, "file::src/gen/api.ts");
  assert.equal(genFile.facets["core.generated"], "true", JSON.stringify(genFile));
  assert.equal(nodeOf(json, "ts::src/gen/api.ts#useGetThings").facets["core.generated"], "true");
  assert.equal(nodeOf(json, "ts::src/App.tsx#App").facets["core.test"], undefined);
  assert.equal(nodeOf(json, "ts::src/App.tsx#App").facets["core.generated"], undefined);

  const routed = go({
    "src/__tests__/routes.tsx": `import { Route } from "react-router";\nimport { Home } from "../App";\nexport function R() { return <Route path="/t" element={<Home />} />; }\n`,
    "src/App.tsx": `export function Home() { return <p>H</p>; }\n`,
  });
  assert.equal(nodeOf(routed, "route::/t@src/__tests__/routes.tsx").facets["core.test"], "true");

  const vueGen = go({
    "src/Gen.vue": `<!-- @generated by tooling -->\n<template><p>G</p></template>\n<script setup>const x = 1;</script>\n`,
  });
  assert.equal(nodeOf(vueGen, "file::src/Gen.vue").facets["core.generated"], "true", JSON.stringify(nodeOf(vueGen, "file::src/Gen.vue")));
  assert.equal(nodeOf(vueGen, "vue::src/Gen.vue").facets["core.generated"], "true");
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
