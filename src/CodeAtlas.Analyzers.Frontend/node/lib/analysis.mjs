import path from "node:path";
import { Diagnostics } from "./diagnostics.mjs";
import { Graph } from "./graph.mjs";
import { createCompilerHost } from "./compiler-host.mjs";
import { loadPathOptions } from "./tsconfig.mjs";
import { buildOptions, createResolver } from "./resolver.mjs";
import { readRepoText } from "./repo-files.mjs";
import { collectDeclarations, componentNameFromScript, span } from "./symbols.mjs";
import { walkFile } from "./walk.mjs";
import { normalizeTag, parseVue } from "./vue-sfc.mjs";
import { cmp } from "./sort.mjs";
import { Budget, jsonSize, wellFormed } from "./wellformed.mjs";
import fs from "node:fs";

const MAX_DEPTH = 500; // AST depth above which the checker is not trusted with a file (stack safety)
const DECLARATION_FILE = /\.d\.[cm]?ts$/;

const baseName = (p) => p.slice(p.lastIndexOf("/") + 1);
const stripExt = (n) => n.replace(/\.[^.]+$/, "");
const posOf = (ts, sf, node) => {
  const { line, character } = ts.getLineAndCharacterOfPosition(sf, node.getStart(sf));
  return { line: line + 1, column: character + 1 };
};

/** Runs the whole analysis and returns the answer object (arrays sorted, ready to serialize). */
export function analyze(request, { ts, sfc, hooks = {} }) {
  const { limits } = request;
  const diagnostics = new Diagnostics();
  // Every phase runs in its own try/catch: repo text must never cost the whole answer. `hooks.enter(name, detail)` is
  // the test seam (module-internal, not a request field): a test makes one phase throw through it.
  const failure = (err) => (err && err.message ? err.message : String(err));
  const phase = (name, fn) => {
    try {
      hooks.enter?.(name);
      fn();
    } catch (err) {
      diagnostics.add("frontend.phase-failed", `The ${name} phase failed (${failure(err)}). The later phases run with the facts that exist.`);
    }
  };
  // One file inside a phase: its failure costs that file only.
  const forFile = (name, filePath, fn) => {
    try {
      hooks.enter?.(`${name}-file`, filePath);
      fn();
    } catch (err) {
      diagnostics.add("frontend.phase-failed", `The ${name} phase failed on this file (${failure(err)}). Its facts are partial.`, filePath);
    }
  };
  // The answer budget: the graph may use 85 percent, the HTTP call sites the rest.
  let tooLargeReported = false;
  const onFull = () => {
    if (tooLargeReported) return;
    tooLargeReported = true;
    diagnostics.add("frontend.answer-too-large", `The answer would pass ${limits.maxAnswerBytes} bytes. The answer is partial: nodes, edges or call sites were left out.`);
  };
  const graphBudget = new Budget(Math.floor(limits.maxAnswerBytes * 0.85), onFull);
  const graph = new Graph(graphBudget);
  const realRoot = fs.realpathSync(request.repoRoot);
  const deadlineAt = Date.now() + limits.deadlineMs;
  let deadlineHit = false;
  const expired = () => {
    if (!deadlineHit && Date.now() > deadlineAt) {
      deadlineHit = true;
      diagnostics.add("frontend.deadline-exceeded", `The analysis deadline of ${limits.deadlineMs} ms was exceeded. The answer holds the facts found so far.`);
    }
    return deadlineHit;
  };
  const skippedByAbs = new Map(); // abs of a repo file that is not analyzed (too large, unreadable, over a cap)
  // A skipped .vue file would have been served to the resolver as <abs>.ts (or .tsx), so those names are marked too.
  const markSkipped = (abs, rel) => {
    skippedByAbs.set(abs, rel);
    if (rel.endsWith(".vue")) {
      skippedByAbs.set(abs + ".ts", rel);
      skippedByAbs.set(abs + ".tsx", rel);
    }
  };

  const entries = [];
  const sources = new Map(); // abs (virtual) -> text served by the hermetic host
  const fileByAbs = new Map(); // abs (virtual) -> repo-relative path
  const sourceFiles = new Map();
  const host = createCompilerHost({ ts, repoRoot: realRoot, files: sources, sourceFiles, existenceOnly: skippedByAbs });

  // Phase config: baseUrl and paths of tsconfig.json or jsconfig.json, compiler options, resolver.
  let options;
  let resolve;
  const buildConfig = (pathOptions) => {
    // A referenced config can be invalid while the root result stays usable: keep its keys,
    // drop only the invalid marker. A fully invalid root config carries no keys either way.
    const { invalid, ...usable } = pathOptions;
    options = buildOptions(ts, realRoot, usable);
    resolve = createResolver({ ts, host, options, pathOptions: usable, fileByAbs, skippedByAbs });
  };
  phase("config", () => {
    const pathOptions = loadPathOptions(ts, host, realRoot);
    if (pathOptions.invalid) {
      diagnostics.add("frontend.tsconfig-invalid", `${pathOptions.invalid.file} is invalid (${pathOptions.invalid.message}). The defaults are used.`, pathOptions.invalid.file);
    }
    buildConfig(pathOptions);
  });
  if (!resolve) buildConfig({}); // the config phase failed: the defaults

  // Phase read: work list (unique, sorted ordinally, capped), files read, .vue files split.
  phase("read", () => {
    const unique = new Map();
    for (const f of request.files) unique.set(f.path, f);
    let work = [...unique.values()].sort((a, b) => cmp(a.path, b.path));
    if (work.length > limits.maxFiles) {
      diagnostics.add("frontend.too-many-files", `The work order has ${work.length} files, the limit is ${limits.maxFiles}. Only the first ${limits.maxFiles} are analyzed.`);
      for (const f of work.slice(limits.maxFiles)) markSkipped(path.join(realRoot, f.path), f.path);
      work = work.slice(0, limits.maxFiles);
    }
    const taken = new Set(work.map((f) => path.join(realRoot, f.path)));
    let totalBytes = 0;
    let sourceCapHit = false;
    for (const f of work) {
      if (DECLARATION_FILE.test(f.path)) continue;
      const abs = path.join(realRoot, f.path);
      if (sourceCapHit || expired()) {
        markSkipped(abs, f.path);
        continue;
      }
      const read = readRepoText(realRoot, f.path, limits.maxFileBytes);
      if (!read.ok) {
        markSkipped(abs, f.path);
        diagnostics.add(read.code, read.message, f.path);
        continue;
      }
      totalBytes += Buffer.byteLength(read.text);
      if (totalBytes > limits.maxTotalBytes) {
        sourceCapHit = true;
        markSkipped(abs, f.path);
        diagnostics.add("frontend.too-much-source", `The source files exceed ${limits.maxTotalBytes} bytes in total. This file and the rest of the files in sorted order are skipped.`, f.path);
        continue;
      }
      const entry = { path: f.path, abs, language: f.language, virtualAbs: abs, text: read.text, vue: null, sf: null, deep: false, info: null, imports: [] };
      if (f.language === "vue") {
        entry.vue = sfc ? parseVue(sfc, read.text, f.path) : { blanked: read.text.replace(/[^\r\n]/g, " "), hasScript: false, hasSetup: false, lang: "ts", errors: [], tags: [] };
        entry.virtualAbs = virtualScriptPath(abs, entry.vue.lang === "tsx" ? ".tsx" : ".ts", taken);
        taken.add(entry.virtualAbs);
        entry.text = entry.vue.blanked;
        if (sfc) {
          const first = entry.vue.errors[0];
          if (first) diagnostics.add("frontend.vue-parse-error", `${entry.vue.errors.length} error(s) in the Vue file, first: ${first.message}`, f.path, first.line, first.column);
          if (!entry.vue.hasScript) diagnostics.add("frontend.vue-no-script", "The Vue file has no script block. The component has no declarations.", f.path);
        }
      }
      sources.set(entry.virtualAbs, entry.text);
      fileByAbs.set(entry.virtualAbs, f.path);
      fileByAbs.set(abs, f.path);
      entries.push(entry);
    }
  });

  const declToId = new Map();
  const typeDeclToId = new Map();
  const ownerMap = new Map();
  const classes = [];
  const httpCalls = [];
  const callItems = [];
  const jsxItems = [];
  const routeItems = [];
  const emptyRouteCounts = new Map();
  const newItems = [];
  const pathSet = new Set(entries.map((e) => e.path));
  for (const e of entries) graph.addNode({ id: `file::${e.path}`, kind: "file", name: baseName(e.path), span: null, facets: { "core.language": e.language } });

  // Phase parse: source files, declarations, walk. One file that fails costs that file only.
  phase("parse", () => {
    for (const e of entries) forFile("parse", e.path, () => parseEntry(e));
  });
  for (const e of entries) if (e.language === "vue" && !graph.getNode(`vue::${e.path}`)) addComponent(graph, e, stripExt(baseName(e.path)));

  function parseEntry(e) {
    if (e.language === "angular-template") {
      if (expired()) return;
      e.template = parseTemplate(e.text);
      return;
    }
    if (expired()) return;
    let sf;
    try {
      const scriptKind = e.virtualAbs.endsWith(".tsx") ? ts.ScriptKind.TSX : e.virtualAbs.endsWith(".jsx") ? ts.ScriptKind.JSX : ts.ScriptKind.TS;
      sf = ts.createSourceFile(e.virtualAbs, e.text, ts.ScriptTarget.ESNext, false, scriptKind);
    } catch (err) {
      diagnostics.add("frontend.too-deep", `The file is nested too deeply to parse (${err.message}). Its declarations are skipped.`, e.path);
      // An empty source file keeps the type checker running for all other files.
      e.sf = null;
      sources.set(e.virtualAbs, "");
      return;
    }
    e.sf = sf;
    sourceFiles.set(e.virtualAbs, sf);

    const syntax = sf.parseDiagnostics ?? [];
    if (syntax.length > 0) {
      const first = syntax[0];
      const lc = ts.getLineAndCharacterOfPosition(sf, first.start ?? 0);
      diagnostics.add("frontend.syntax-error", `${syntax.length} syntax error(s), first: ${ts.flattenDiagnosticMessageText(first.messageText, " ")}`, e.path, lc.line + 1, lc.character + 1);
    }

    let ownerId = `file::${e.path}`;
    if (e.language === "vue") {
      ownerId = `vue::${e.path}`;
      const name = componentNameFromScript(ts, sf) ?? stripExt(baseName(e.path));
      addComponent(graph, e, name);
      graph.addEdge(`file::${e.path}`, "declares", ownerId);
    }
    e.ownerId = ownerId;
    const classesBefore = classes.length;
    collectDeclarations({
      ts, sf, path: e.path, ownerId, graph, declToId, typeDeclToId, ownerMap, classes,
      onDuplicate: (id, n, oldKind, newKind) => {
        const pos = posOf(ts, sf, n);
        diagnostics.add("frontend.duplicate-symbol", `The id ${id} is used by a ${oldKind} and a ${newKind}. The first declaration is kept, this one is dropped.`, e.path, pos.line, pos.column);
      },
    });
    for (let i = classesBefore; i < classes.length; i++) classes[i].entry = e;
    for (let i = classesBefore; i < classes.length; i++) {
      const cls = classes[i];
      const comp = angularComponentOf(ts, sf, cls.node);
      if (!comp) continue;
      const gnode = graph.getNode(cls.id);
      if (gnode) {
        gnode.facets["angular.component"] = "true";
        if (comp.selector != null) gnode.facets["angular.selector"] = comp.selector;
        if (comp.standalone != null) gnode.facets["angular.standalone"] = String(comp.standalone);
      }
      (e.angularComponents ??= []).push({
        classId: cls.id,
        className: cls.node.name?.text ?? null,
        isDefault: angularClassIsDefault(ts, sf, cls.node),
        selector: comp.selector,
        templateUrl: comp.templateUrl,
        inlineTags: comp.templateText != null ? parseTemplate(comp.templateText).tags : null,
        imports: comp.imports,
      });
    }
    e.imports = staticImports(ts, sf);

    const walked = walkFile(ts, sf, ownerMap);
    if (walked.maxDepth > MAX_DEPTH) {
      e.deep = true;
      // The checker still reaches this file through an import: serve it empty, like a file that fails to parse.
      sources.set(e.virtualAbs, "");
      sourceFiles.delete(e.virtualAbs);
      diagnostics.add("frontend.too-deep", `The syntax tree is ${walked.maxDepth} levels deep. The file is analyzed syntactically only: no call or heritage edges.`, e.path);
    }
    for (const h of walked.http) {
      const a = ts.getLineAndCharacterOfPosition(sf, h.node.getStart(sf));
      const b = ts.getLineAndCharacterOfPosition(sf, h.node.end);
      httpCalls.push({ path: e.path, span: { l1: a.line + 1, c1: a.character + 1, l2: b.line + 1, c2: b.character + 1 }, method: h.method, rawPath: h.rawPath, language: e.language });
    }
    if (!e.deep) {
      for (const c of walked.calls) callItems.push({ entry: e, ...c });
      for (const j of walked.jsx) jsxItems.push({ entry: e, ...j });
      for (const r of walked.routes ?? []) {
        const item = r.path !== undefined
          ? { pathText: r.path, pathNode: null, componentNode: r.elementNode, framework: "react-router", isIndex: false, node: r.node, owner: r.owner }
          : r;
        // Assign the empty-path ordinal before the item is copied into routeItems.
        if (item.pathText === "") {
          const key = `${e.path}|${item.isIndex ? "index" : "layout"}`;
          item.emptyOrdinal = (emptyRouteCounts.get(key) ?? 0) + 1;
          emptyRouteCounts.set(key, item.emptyOrdinal);
        }
        routeItems.push({ entry: e, ...item });
        // A literal-path route node needs no checker. Emit it in the parse phase so a checker
        // failure or an expired deadline in the checker phase cannot delete the route.
        // A constant path (pathNode) emits in the checker phase after resolution.
        // An empty path (index or layout route) gets a display name: node names must not be empty.
        if (item.pathText !== null) {
          const idPath = item.pathText === "" ? `${item.isIndex ? "(index)" : "(layout)"}#${item.emptyOrdinal}` : item.pathText;
          graph.addNode({
            id: `route::${idPath}@${e.path}`, kind: "endpoint",
            name: item.pathText === "" ? (item.isIndex ? "(index)" : "(layout)") : item.pathText,
            span: span(ts, sf, e.path, item.node),
            facets: { "ui.route": item.pathText, "ui.framework": item.framework, "core.language": "typescript" },
          });
        }
      }
      for (const n of walked.news) newItems.push({ entry: e, ...n });
    }
    e.dynamicImports = walked.dynamicImports;
  }

  // Phase resolve: imports -> depends_on, Vue component bindings for the tree.
  phase("resolve", () => {
    let first = null;
    try {
      resolveImports();
    } catch (err) {
      first = err;
    }
    try {
      componentTree(graph, entries.filter((e) => e.language === "vue"), pathSet);
    } catch (err) {
      first ??= err;
    }
    try {
      angularTree();
    } catch (err) {
      first ??= err;
    }
    if (first) throw first;
  });

  function resolveImports() {
    let totalImports = 0;
    let totalImportsCapHit = false;
    for (const e of entries) {
      if (!e.sf) continue;
      if (expired()) break;
      forFile("resolve", e.path, () => {
        const bindings = [];
        e.bindings = bindings;
        e.allBindings = [];
        let specs = [...e.imports, ...e.dynamicImports.map((d) => ({ ...d, bindings: [], bindingDetails: [] }))];
        if (specs.length > limits.maxImportsPerFile) {
          diagnostics.add("frontend.too-many-imports", `The file has ${specs.length} imports, the limit is ${limits.maxImportsPerFile}. The rest are skipped.`, e.path);
          specs = specs.slice(0, limits.maxImportsPerFile);
        }
        if (totalImports + specs.length > limits.maxTotalImports) {
          if (!totalImportsCapHit) diagnostics.add("frontend.too-many-imports", `The repository has more than ${limits.maxTotalImports} imports. The rest are skipped.`);
          totalImportsCapHit = true;
          specs = specs.slice(0, Math.max(0, limits.maxTotalImports - totalImports));
        }
        totalImports += specs.length;
        for (const imp of specs) {
          if (expired()) break; // one file cannot burn the whole budget
          let r;
          try {
            r = resolve(imp.spec, e.abs);
          } catch {
            r = { kind: "unresolved" };
          }
          const from = `file::${e.path}`;
          if (r.kind === "file") {
            if (r.path !== e.path) graph.addEdge(from, "depends_on", `file::${r.path}`);
            if (r.path.endsWith(".vue")) for (const b of imp.bindings) bindings.push({ local: b, target: r.path });
            for (const d of imp.bindingDetails ?? []) e.allBindings.push({ local: d.local, imported: d.imported, target: r.path });
          } else if (r.kind === "npm") {
            graph.addExternal(`ext::npm:${r.name}`, r.name);
            graph.addEdge(from, "depends_on", `ext::npm:${r.name}`);
          } else if (r.kind === "unresolved") {
            graph.addExternal(`ext::module:${imp.spec}`, imp.spec);
            graph.addEdge(from, "depends_on", `ext::module:${imp.spec}`, "unresolved");
            const pos = posOf(ts, e.sf, imp.node);
            diagnostics.add("frontend.unresolved-import", `The import "${imp.spec}" does not resolve to a file of the repository.`, e.path, pos.line, pos.column);
          } else if (r.kind === "skipped") {
            const pos = posOf(ts, e.sf, imp.node);
            diagnostics.add("frontend.unresolved-import", `The import "${imp.spec}" does not resolve to an analyzed file (the file was skipped).`, e.path, pos.line, pos.column);
          }
        }
      });
    }
  }

  /** Angular component -> component/method: template tags by selector, imports, template events. */
  function angularTree() {
    const entryByPath = new Map(entries.map((e) => [e.path, e]));
    const selectorMap = new Map();
    for (const e of entries) {
      for (const c of e.angularComponents ?? []) {
        if (!c.selector) continue;
        for (const raw of c.selector.split(",")) {
          const key = raw.trim();
          if (!key) continue;
          if (!selectorMap.has(key)) selectorMap.set(key, []);
          selectorMap.get(key).push(c.classId);
        }
      }
    }
    const methodByClass = new Map();
    for (const cls of classes) {
      for (const member of cls.node.members) {
        if (!ts.isMethodDeclaration(member) || !ts.isIdentifier(member.name)) continue;
        const id = declToId.get(member);
        if (!id) continue;
        if (!methodByClass.has(cls.id)) methodByClass.set(cls.id, new Map());
        methodByClass.get(cls.id).set(member.name.text, id);
      }
    }
    for (const e of entries) {
      for (const comp of e.angularComponents ?? []) {
        if (expired()) return;
        try {
          let tags = comp.inlineTags;
          if (comp.templateUrl) {
            const tplPath = path.posix.normalize(path.posix.join(path.posix.dirname(e.path), comp.templateUrl.replace(/\\/g, "/")));
            if (pathSet.has(tplPath)) {
              graph.addEdge(comp.classId, "depends_on", `file::${tplPath}`);
              tags = entryByPath.get(tplPath)?.template?.tags ?? [];
            } else {
              diagnostics.add("frontend.angular-template-missing", `The Angular template "${comp.templateUrl}" of ${comp.className} does not resolve to a file of the repository.`, e.path);
            }
          }
          for (const name of comp.imports ?? []) {
            const b = (e.allBindings ?? []).find((x) => x.local === name);
            if (!b) continue;
            const targetEntry = entryByPath.get(b.target);
            for (const tc of targetEntry?.angularComponents ?? []) {
              const matched = b.imported === "default" ? tc.isDefault === true : tc.className === b.imported;
              if (!matched || tc.classId === comp.classId) continue;
              graph.addEdge(comp.classId, "references", tc.classId, "exact", { "angular.imports": "true" });
            }
          }
          for (const tag of tags ?? []) {
            const cands = (selectorMap.get(tag.name) ?? []).filter((id) => id !== comp.classId);
            if (cands.length === 0) continue;
            if (cands.length === 1) {
              graph.addEdge(comp.classId, "references", cands[0], "exact", { "angular.template": "true" });
            } else {
              for (const cand of cands) graph.addEdge(comp.classId, "references", cand, "heuristic", { "angular.template": "true", "angular.candidates": String(cands.length) });
            }
          }
          for (const tag of tags ?? []) {
            for (const ev of tag.events) {
              if (!ev.method) continue;
              const mid = methodByClass.get(comp.classId)?.get(ev.method);
              if (mid) graph.addEdge(comp.classId, "calls", mid, "exact", { "angular.event": ev.name });
            }
          }
        } catch (err) {
          diagnostics.add("frontend.phase-failed", `The angular-tree phase failed on this component (${failure(err)}). Its facts are partial.`, e.path);
        }
      }
    }
  }

  // Phase program: the TypeScript program and its checker.
  const live = entries.filter((e) => e.sf && !e.deep);
  let checker = null;
  phase("program", () => {
    if (live.length === 0 || expired()) return;
    try {
      const program = ts.createProgram({ rootNames: live.map((e) => e.virtualAbs), options: { ...options, allowJs: true }, host });
      checker = program.getTypeChecker();
    } catch (err) {
      diagnostics.add("frontend.checker-failed", `The type checker could not start (${err.message}). Call and heritage edges are skipped.`);
    }
  });

  // Phase check: checker-based edges.
  phase("check", () => {
    if (!checker) return;
    // One frontend.checker-failed per file: an exception on one item must not be silent, and must not stop the others.
    const failedFiles = new Set();
    const itemFailed = (entry, what, err) => {
      if (failedFiles.has(entry.path)) return;
      failedFiles.add(entry.path);
      diagnostics.add("frontend.checker-failed", `The type checker failed on a ${what} (${err && err.message ? err.message : err}). Some ${what} edges of this file are missing.`, entry.path);
    };
    for (const { entry, node, owner } of callItems) {
      if (expired()) break;
      if (!owner) continue;
      try {
        const decl = checker.getResolvedSignature(node)?.declaration;
        const to = decl && declToId.get(decl);
        if (to) graph.addEdge(owner, "calls", to);
      } catch (err) {
        itemFailed(entry, "call", err);
      }
    }
    for (const { entry, node, owner } of jsxItems) {
      if (expired()) break;
      if (!owner) continue;
      try {
        let sym = checker.getSymbolAtLocation(node);
        if (sym && sym.flags & ts.SymbolFlags.Alias) sym = checker.getAliasedSymbol(sym);
        for (const decl of sym?.declarations ?? []) {
          const to = declToId.get(decl) ?? typeDeclToId.get(decl);
          if (to) {
            graph.addEdge(owner, "calls", to, "exact", { "react.jsx": "true" });
            break;
          }
        }
      } catch (err) {
        itemFailed(entry, "JSX usage", err);
      }
    }
    for (const { entry, node, owner } of newItems) {
      if (expired()) break;
      if (!owner) continue;
      try {
        const to = emittedType(ts, checker, node.expression, typeDeclToId);
        if (to) graph.addEdge(owner, "references", to);
      } catch (err) {
        itemFailed(entry, "new expression", err);
      }
    }
    const resolveConstantPath = (node, depth = 0) => {
      if (depth > 8 || !node) return null;
      if (ts.isStringLiteral(node) || ts.isNoSubstitutionTemplateLiteral(node)) return node.text;
      if (ts.isTemplateExpression(node)) {
        let text = node.head.text;
        for (const spanNode of node.templateSpans) {
          const part = resolveConstantPath(spanNode.expression, depth + 1);
          if (part === null) return null;
          text += part + spanNode.literal.text;
        }
        return text;
      }
      if (ts.isIdentifier(node)) {
        try {
          const value = checker.getConstantValue(node);
          if (typeof value === "string") return value;
        } catch { /* fall through to the declaration initializer */ }
        let sym = checker.getSymbolAtLocation(node);
        if (sym && sym.flags & ts.SymbolFlags.Alias) sym = checker.getAliasedSymbol(sym);
        const decl = sym?.declarations?.[0];
        // A mutable binding can change after the read: only a const initializer counts as a constant path.
        if (!decl?.initializer || !(decl.parent.flags & ts.NodeFlags.Const)) return null;
        return resolveConstantPath(decl.initializer, depth + 1);
      }
      try {
        const value = checker.getConstantValue(node);
        if (typeof value === "string") return value;
      } catch { /* fall through to the object walk */ }
      if (!ts.isPropertyAccessExpression(node)) return null;
      const segments = [];
      let root = node;
      while (ts.isPropertyAccessExpression(root)) {
        segments.unshift(root.name.text);
        root = root.expression;
      }
      if (!ts.isIdentifier(root)) return null;
      let sym = checker.getSymbolAtLocation(root);
      if (sym && sym.flags & ts.SymbolFlags.Alias) sym = checker.getAliasedSymbol(sym);
      const rootDecl = sym?.declarations?.[0];
      if (!rootDecl?.initializer || !(rootDecl.parent.flags & ts.NodeFlags.Const)) return null;
      let cur = rootDecl.initializer;
      const unwrap = (e) => {
        while (e && (ts.isAsExpression(e) || ts.isParenthesizedExpression(e))) e = e.expression;
        return e;
      };
      cur = unwrap(cur);
      for (const seg of segments) {
        if (!cur || !ts.isObjectLiteralExpression(cur)) return null;
        const prop = cur.properties.find((p) => ts.isPropertyAssignment(p) && (ts.isIdentifier(p.name) || ts.isStringLiteral(p.name)) && p.name.text === seg);
        if (!prop) return null;
        cur = unwrap(prop.initializer);
      }
      return cur ? resolveConstantPath(cur, depth + 1) : null;
    };
    const resolveRepoPath = (fromFile, spec) => {
      if (spec.startsWith("@/")) return "src/" + spec.slice(2);
      if (!spec.startsWith(".")) return null;
      const parts = fromFile.includes("/") ? fromFile.slice(0, fromFile.lastIndexOf("/")).split("/") : [];
      for (const seg of spec.split("/")) {
        if (seg === "" || seg === ".") continue;
        if (seg === "..") {
          if (parts.pop() === undefined) return null;
        } else parts.push(seg);
      }
      return parts.join("/");
    };
    for (const item of routeItems) {
      const { entry, pathText, pathNode, componentNode, framework, isIndex, node } = item;
      if (expired()) break;
      let routePath = pathText;
      if (routePath === null && pathNode) {
        try {
          routePath = resolveConstantPath(pathNode);
        } catch { /* unresolved constant: no route node */ }
      }
      if (routePath === null) continue;
      let idPath = routePath;
      if (routePath === "") {
        if (item.emptyOrdinal === undefined) {
          const key = `${entry.path}|${isIndex ? "index" : "layout"}`;
          item.emptyOrdinal = (emptyRouteCounts.get(key) ?? 0) + 1;
          emptyRouteCounts.set(key, item.emptyOrdinal);
        }
        idPath = `${isIndex ? "(index)" : "(layout)"}#${item.emptyOrdinal}`;
      }
      const routeId = `route::${idPath}@${entry.path}`;
      graph.addNode({
        id: routeId, kind: "endpoint", name: routePath === "" ? (isIndex ? "(index)" : "(layout)") : routePath,
        span: entry.sf ? span(ts, entry.sf, entry.path, node) : null,
        facets: { "ui.route": routePath, "ui.framework": framework, "core.language": "typescript" },
      });
      if (!componentNode) continue;
      let emitted = false;
      try {
        let sym = checker.getSymbolAtLocation(componentNode);
        if (sym && sym.flags & ts.SymbolFlags.Alias) sym = checker.getAliasedSymbol(sym);
        for (const decl of sym?.declarations ?? []) {
          const to = declToId.get(decl) ?? typeDeclToId.get(decl);
          if (to) {
            graph.addEdge(routeId, "references", to, "exact", { "ui.route": routePath });
            emitted = true;
            break;
          }
        }
      } catch (err) {
        itemFailed(entry, "route", err);
      }
      if (!emitted && ts.isIdentifier(componentNode)) {
        // A default-imported .vue component has no checker declaration in declToId: its graph node is vue::<path>.
        const imp = (entry.imports ?? []).find((i) => i.bindingDetails?.some((b) => b.local === componentNode.text));
        const resolved = imp ? resolveRepoPath(entry.path, imp.spec) : null;
        const vueId = resolved && [resolved, resolved + ".vue", resolved + "/index.vue"]
          .map((candidate) => `vue::${candidate}`)
          .find((candidate) => graph.hasNode(candidate));
        if (vueId) graph.addEdge(routeId, "references", vueId, "exact", { "ui.route": routePath });
      }
    }
    for (const { node, id, entry } of classes) {
      if (expired()) break;
      if (!node.heritageClauses || entry.deep) continue; // a file deeper than MAX_DEPTH gets no heritage edge
      try {
        for (const clause of node.heritageClauses) {
          const kind = clause.token === ts.SyntaxKind.ExtendsKeyword ? "inherits" : "implements";
          for (const t of clause.types) {
            const to = emittedType(ts, checker, t.expression, typeDeclToId);
            // implements only targets an interface; a class target gives no edge
            if (to && (kind === "inherits" || graph.getNode(to)?.facets["ts.kind"] === "interface")) graph.addEdge(id, kind, to);
          }
        }
      } catch (err) {
        itemFailed(entry, "heritage clause", err);
      }
    }
  });

  // Phase emit: call sites, capped, and the answer. Only a failure here may stop the run.
  hooks.enter?.("emit");
  httpCalls.sort((a, b) => cmp(a.path, b.path) || a.span.l1 - b.span.l1 || a.span.c1 - b.span.c1);
  let calls = httpCalls;
  if (calls.length > limits.maxCalls) {
    diagnostics.add("frontend.too-many-calls", `The repository has ${calls.length} HTTP call sites, the limit is ${limits.maxCalls}. Only the first ${limits.maxCalls} are kept.`);
    calls = calls.slice(0, limits.maxCalls);
  }
  const callBudget = new Budget(limits.maxAnswerBytes - graphBudget.used, onFull);
  const kept = [];
  for (const c of calls) {
    const clean = { ...c, path: wellFormed(c.path), rawPath: c.rawPath === null ? null : wellFormed(c.rawPath) };
    if (!callBudget.tryAdd(150 + jsonSize(clean.path) + jsonSize(clean.rawPath) + jsonSize(clean.method))) break;
    kept.push(clean);
  }
  calls = kept;

  const { nodes, edges } = graph.toArrays();
  return {
    protocol: 1,
    typescript: ts.version,
    vueSfc: sfc ? sfc.version ?? null : null,
    nodes,
    edges,
    calls,
    diagnostics: diagnostics.finish(limits.maxDiagnosticsPerCode),
  };
}

/**
 * Virtual path of the script of a .vue file. TypeScript resolves `./a.vue` to `a.vue.ts`, so that is the name unless a
 * file of the request already has it (a real `a.vue.ts`). Then a name no scanned file has, with a counter if needed.
 */
function virtualScriptPath(abs, ext, taken) {
  let name = abs + ext;
  for (let i = 0; taken.has(name); i++) name = `${abs}.__vue_script_${i}__${ext}`;
  return name;
}

function addComponent(graph, e, name) {
  graph.addNode({
    id: `vue::${e.path}`,
    kind: "type",
    name,
    span: null,
    facets: { "vue.component": "true", "vue.setup": e.vue.hasSetup ? "true" : "false", "core.language": "vue" },
  });
  graph.addEdge(`file::${e.path}`, "declares", `vue::${e.path}`);
}

function staticImports(ts, sf) {
  const out = [];
  for (const st of sf.statements) {
    if (ts.isImportDeclaration(st) && ts.isStringLiteral(st.moduleSpecifier)) {
      const bindings = [];
      const bindingDetails = [];
      const c = st.importClause;
      if (c) {
        if (c.name) {
          bindings.push(c.name.text);
          bindingDetails.push({ local: c.name.text, imported: "default" });
        }
        if (c.namedBindings && ts.isNamedImports(c.namedBindings)) {
          for (const el of c.namedBindings.elements) {
            bindings.push(el.name.text);
            bindingDetails.push({ local: el.name.text, imported: el.propertyName?.text ?? el.name.text });
          }
        }
        if (c.namedBindings && ts.isNamespaceImport(c.namedBindings)) {
          bindings.push(c.namedBindings.name.text);
          bindingDetails.push({ local: c.namedBindings.name.text, imported: "*" });
        }
      }
      out.push({ spec: st.moduleSpecifier.text, node: st.moduleSpecifier, bindings, bindingDetails });
    } else if (ts.isExportDeclaration(st) && st.moduleSpecifier && ts.isStringLiteral(st.moduleSpecifier)) {
      out.push({ spec: st.moduleSpecifier.text, node: st.moduleSpecifier, bindings: [], bindingDetails: [] });
    }
  }
  return out;
}

// Throws when the checker fails; the caller reports it.
function emittedType(ts, checker, expr, typeDeclToId) {
  let sym = checker.getSymbolAtLocation(ts.isPropertyAccessExpression(expr) ? expr.name : expr);
  if (sym && sym.flags & ts.SymbolFlags.Alias) sym = checker.getAliasedSymbol(sym);
  for (const d of sym?.declarations ?? []) {
    const id = typeDeclToId.get(d);
    if (id) return id;
  }
  return null;
}

/**
 * Parses an Angular template: opening/self-closing tags with (event)="method()" bindings.
 * Linear hand scanner: a regex tag scan is quadratic on a template with many `<` and no `>`.
 * HTML comments are skipped (an unclosed comment swallows the rest). Interpolation is out of scope.
 * Returns { tags: [{ name, events: [{ name, method|null }], line, column }] }.
 */
function parseTemplate(text) {
  const nl = [];
  for (let i = 0; i < text.length; i++) if (text[i] === "\n") nl.push(i);
  const posAt = (idx) => {
    let lo = 0;
    let hi = nl.length;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (nl[mid] < idx) lo = mid + 1;
      else hi = mid;
    }
    return { line: lo + 1, column: idx - (lo === 0 ? -1 : nl[lo - 1]) };
  };
  const isNameStart = (c) => (c >= "A" && c <= "Z") || (c >= "a" && c <= "z");
  const isNameChar = (c) => isNameStart(c) || (c >= "0" && c <= "9") || c === "." || c === "_" || c === "-";
  const tags = [];
  const n = text.length;
  let i = 0;
  while (i < n) {
    const lt = text.indexOf("<", i);
    if (lt < 0) break;
    i = lt;
    if (text.startsWith("<!--", i)) {
      const end = text.indexOf("-->", i + 4);
      if (end < 0) break; // the rest is comment
      i = end + 3;
      continue;
    }
    const c1 = text[i + 1];
    if (c1 === "!" || c1 === "?" || c1 === "/") {
      let j = i + 2;
      while (j < n && text[j] !== ">" && text[j] !== "<") j++;
      if (j >= n) break;
      i = text[j] === ">" ? j + 1 : j;
      continue;
    }
    if (c1 === undefined || !isNameStart(c1)) {
      i++;
      continue;
    }
    let j = i + 1;
    while (j < n && isNameChar(text[j])) j++;
    const name = text.slice(i + 1, j);
    const attrStart = j;
    let quote = null;
    let k = j;
    while (k < n) {
      const c = text[k];
      if (quote) {
        if (c === quote) quote = null;
      } else if (c === '"' || c === "'") {
        quote = c;
      } else if (c === ">" || c === "<") {
        break;
      }
      k++;
    }
    if (k >= n) break; // EOF inside the tag: abort
    if (text[k] === "<") {
      i = k; // abort this tag, restart at the inner <
      continue;
    }
    const attrs = text.slice(attrStart, k);
    const events = [];
    const eventRe = /\(([^()]*)\)\s*=\s*(?:"([^"]*)"|'([^']*)')/g;
    let em;
    while ((em = eventRe.exec(attrs)) !== null) {
      const value = (em[2] ?? em[3] ?? "").trim();
      const idm = value.match(/^([A-Za-z_$][\w$]*)\s*(\(|$)/);
      const method = idm && (idm[2] === "(" || value === idm[1]) ? idm[1] : null;
      events.push({ name: em[1].trim(), method });
    }
    const p = posAt(i);
    tags.push({ name, events, line: p.line, column: p.column });
    i = k + 1;
  }
  return { tags };
}

/** True when the class is the default export of its file: `export default class`, `export default Name`, or `export { Name as default }`. */
function angularClassIsDefault(ts, sf, node) {
  const mods = ts.canHaveModifiers?.(node) ? (ts.getModifiers(node) ?? []) : (node.modifiers ?? []);
  if (mods.some((m) => m.kind === ts.SyntaxKind.DefaultKeyword)) return true;
  const className = node.name?.text;
  if (!className) return false;
  for (const st of sf.statements) {
    if (ts.isExportAssignment(st) && !st.isExportEquals && ts.isIdentifier(st.expression) && st.expression.text === className) return true;
    if (ts.isExportDeclaration(st) && !st.moduleSpecifier && st.exportClause && ts.isNamedExports(st.exportClause)) {
      for (const el of st.exportClause.elements) {
        if (el.propertyName?.text === className && el.name.text === "default") return true;
      }
    }
  }
  return false;
}

/** The @Component({...}) properties of a class, or null when the class has no such decorator. */
function angularComponentOf(ts, sf, node) {
  // Local names that import the name "Component" (an aliased decorator counts too).
  const componentLocals = new Set(["Component"]);
  for (const st of sf.statements) {
    if (!ts.isImportDeclaration(st) || !st.importClause?.namedBindings || !ts.isNamedImports(st.importClause.namedBindings)) continue;
    for (const el of st.importClause.namedBindings.elements) {
      if ((el.propertyName?.text ?? el.name.text) === "Component") componentLocals.add(el.name.text);
    }
  }
  const mods = ts.canHaveDecorators?.(node) ? (ts.getDecorators(node) ?? []) : (node.modifiers ?? []).filter((m) => m.kind === ts.SyntaxKind.Decorator);
  for (const mod of mods) {
    const expr = mod.expression;
    if (!ts.isCallExpression(expr) || !ts.isIdentifier(expr.expression) || !componentLocals.has(expr.expression.text)) continue;
    const out = { selector: null, templateUrl: null, templateText: null, standalone: null, imports: [] };
    const arg = expr.arguments[0];
    if (!arg || !ts.isObjectLiteralExpression(arg)) return out;
    for (const p of arg.properties) {
      if (!ts.isPropertyAssignment(p)) continue;
      const key = ts.isIdentifier(p.name) || ts.isStringLiteral(p.name) ? p.name.text : null;
      const v = p.initializer;
      if (key === "selector" && (ts.isStringLiteral(v) || ts.isNoSubstitutionTemplateLiteral(v))) out.selector = v.text;
      else if (key === "templateUrl" && (ts.isStringLiteral(v) || ts.isNoSubstitutionTemplateLiteral(v))) out.templateUrl = v.text;
      else if (key === "template" && (ts.isStringLiteral(v) || ts.isNoSubstitutionTemplateLiteral(v))) out.templateText = v.text;
      else if (key === "standalone") {
        if (v.kind === ts.SyntaxKind.TrueKeyword) out.standalone = true;
        else if (v.kind === ts.SyntaxKind.FalseKeyword) out.standalone = false;
      } else if (key === "imports" && ts.isArrayLiteralExpression(v)) {
        // Simple identifiers only. A property-access entry (Ns.X) has no single local binding to match.
        for (const el of v.elements) {
          if (ts.isIdentifier(el)) out.imports.push(el.text);
        }
      }
    }
    return out;
  }
  return null;
}

/** component -> component: Exact through script imports, Heuristic by base name. */
function componentTree(graph, vueEntries, pathSet) {
  const byNormalizedBase = new Map();
  for (const e of vueEntries) {
    const key = normalizeTag(stripExt(baseName(e.path)));
    if (!byNormalizedBase.has(key)) byNormalizedBase.set(key, []);
    byNormalizedBase.get(key).push(e.path);
  }
  for (const e of vueEntries) {
    const from = `vue::${e.path}`;
    const exact = new Map();
    for (const b of e.bindings ?? []) exact.set(normalizeTag(b.local), b.target);
    for (const tag of e.vue.tags) {
      const key = normalizeTag(tag);
      const hit = exact.get(key);
      if (hit && pathSet.has(hit)) {
        graph.addEdge(from, "references", `vue::${hit}`);
        continue;
      }
      const candidates = (byNormalizedBase.get(key) ?? []).filter((p) => p !== e.path);
      if (candidates.length === 1) graph.addEdge(from, "references", `vue::${candidates[0]}`, "heuristic", { "vue.resolved": "name" });
      else for (const c of candidates) graph.addEdge(from, "references", `vue::${c}`, "heuristic", { "vue.candidates": String(candidates.length) });
    }
  }
}
