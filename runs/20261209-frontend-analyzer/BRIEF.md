# Brief: Vue and TypeScript analyzer (phase 5, first slice)

Goal:        `scan` reads TypeScript and Vue single-file components with the TypeScript compiler API and gives the graph resolved declarations, imports, calls, a Vue component tree and HTTP call sites. The existing HTTP route linker links those call sites to ASP.NET endpoints. A repo without TypeScript or Vue files scans as before.
Type:        feature
Level:       L1 (edits, tests, local work, `npm ci` of two pinned packages into a git-ignored folder; no commit unless asked; never push)
Delegation:  orchestrator; writers sonnet/medium (S1 haiku/high only for the fixture); fresh reviewers (spec haiku/high, quality sonnet/medium, security-flavored quality review of the hostile-input paths)
Owner choice (user, 2026-12-09): "A real Vue and TypeScript analyzer". Parser: "Node + TypeScript API" (asked and answered: Node child process that runs the TypeScript compiler API; the tool calls Node and the packages, it bundles nothing).

## Exit test (observable)
1. Fixture `fixtures/vue-ts` (Vue 3 app with `<script setup lang="ts">`, an options-API component, a TS API client, and a copy of the ASP.NET `Api/` of `fixtures/web-js`) scanned with the default pipeline gives exactly the facts listed in its README: file nodes, component nodes with `vue.component`, `references` edges of the component tree, type and callable nodes, resolved `calls` edges, `depends_on` import edges, call sites with the same names as `web/app.js` has, and the same linker result (Exact, Heuristic, Unresolved edges and diagnostics) as `fixtures/web-js`.
2. Anchors of `fixtures/csharp-mixed` and `fixtures/web-js` do not change (`ffdbc731…4ea4`, `38eb9a9e…3198`), isolated and `--in-process`. Plain `.js` and `.mjs` stay with `js-http-stub`.
3. Hostile or broken input never aborts or hangs the scan: a syntax error, a file over 1 MiB, a `.d.ts` file, 20,001 files, a Vue file without a script, an invalid `<template>`, a deep expression, a hanging Node process (killed at the isolation deadline, `isolation.worker-timeout`), a Node crash, garbage on Node stdout, an oversize answer. Each gives a diagnostic with its own code and the other facts stay. Each has a red-first test.
4. Missing toolchain gives one diagnostic and a snapshot: `frontend.node-missing`, `frontend.node-too-old`, `frontend.toolchain-missing` (typescript), `frontend.vue-compiler-missing` (TypeScript files still analyzed). Exit code 0.
5. No orphan: after a cancel, a worker timeout, and a SIGKILL of the host, no `node` process of the scan stays alive (checked by pid, within 3 s).
6. `dotnet test CodeAtlas.slnx` green, 0 warnings (1,008 before), and `npm test` in the toolchain folder green. Missing toolchain makes the Node-dependent tests FAIL with the instruction `npm ci --ignore-scripts --prefix src/CodeAtlas.Analyzers.Frontend/node` (no silent skip).
7. Docs impact: knowledge/workspace.md, knowledge/decisions.md (ADR-010 candidate: frontend analyzer approach, TypeScript 7 note), knowledge/adoption.md (Verify prerequisite).

## Scope in
New project `src/CodeAtlas.Analyzers.Frontend` (`FrontendAnalyzer`, id `frontend-ts`) with Node script folder `node/`; tests in `tests/CodeAtlas.Analyzers.Frontend.Tests`; new fixture `fixtures/vue-ts`; Scanner (`.vue`, `.mts`, `.cts` built-in languages; CFG006 built-in lists); Cli (default pipeline, project reference); knowledge.

## Scope out
Plain `.js`/`.mjs` moving from the stub to the new analyzer (needs a conscious anchor reset: follow-up); `.jsx`; Angular, React, Svelte; TypeScript 7; type-check diagnostics (no semantic errors reported); template expression analysis (event handler bodies, `v-bind` expressions); Pinia/router/store semantics; CSS; reading the repo's `tsconfig` beyond `paths` and `baseUrl`; Vite alias config; any `node_modules` of the scanned repo; bundling Node or packages; Windows and Linux verification.

## Assumptions (recorded, reversible)
- Pinned toolchain: `typescript@5.9.3` (Apache-2.0) and `@vue/compiler-sfc@3.5.47` (MIT), exact versions with a lockfile, installed with `npm ci --ignore-scripts` into `src/CodeAtlas.Analyzers.Frontend/node/node_modules` (git-ignored). Reason: TypeScript 7 (`latest`, checked 2026-12-09) ships native binaries and has no JS compiler API; 6.0.3 is the last 6.x; 5.9.3 is the most conservative line with the API. If the owner prefers 6.0.3, only the lockfile changes.
- The toolchain is found only in tool-managed places, in this order: env `CODEATLAS_NODE_MODULES`, `<app base>/node/node_modules`, the global folder next to the `node` binary. NEVER in the scanned repo: a hostile repo could carry a malicious `node_modules/typescript` and run code in the scan.
- The analysis is hermetic: our own compiler options, `noLib`, a compiler host that reads only files of the work order (plus the root `tsconfig.json` or `jsconfig.json` for `paths` and `baseUrl`, no `extends`), no `node_modules` of the repo, no network.
- The snapshot ID depends on the TypeScript and compiler-sfc versions through `ExtractorVersion` (`0.1.0+ts5.9.3+vue3.5.47`). `ScanPipeline.CanonicalOptions` text is NOT changed, so the anchors stay. The list in that text is not authoritative.
- Facts use the existing node and edge kinds. Vue components are `type` nodes with the facet `vue.component=true`. No schema change.
- Call sites keep the shape and the ID scheme of the stub (`callsite::<path>#<line>:<col>`, facets `http.*`) so the existing linker works unchanged. Path normalization stays in C# (`HttpPaths`).
- Node tests use `node --test` (no dependency). The Node-dependent .NET tests fail loudly when the toolchain is missing.
