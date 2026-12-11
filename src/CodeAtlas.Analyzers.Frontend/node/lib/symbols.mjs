// Top-level declarations and their members, with ids, facets and `declares` edges.

const str = (b) => (b ? "true" : "false");

export function span(ts, sf, path, node) {
  const a = ts.getLineAndCharacterOfPosition(sf, node.getStart(sf));
  const b = ts.getLineAndCharacterOfPosition(sf, node.end);
  return { path, l1: a.line + 1, c1: a.character + 1, l2: b.line + 1, c2: b.character + 1 };
}

const hasMod = (ts, node, kind) => (ts.canHaveModifiers(node) ? ts.getModifiers(node) ?? [] : []).some((m) => m.kind === kind);

function memberName(ts, nameNode) {
  if (!nameNode) return null;
  if (ts.isIdentifier(nameNode) || ts.isStringLiteral(nameNode) || ts.isNumericLiteral(nameNode) || ts.isPrivateIdentifier(nameNode)) return nameNode.text;
  return null;
}

function unwrapFunction(ts, expr) {
  while (expr && ts.isParenthesizedExpression(expr)) expr = expr.expression;
  return expr && (ts.isArrowFunction(expr) || ts.isFunctionExpression(expr)) ? expr : null;
}

/** Names exported through `export { a, b as c }` without a module specifier, and `export default <identifier>`. */
function localExportNames(ts, sf) {
  const names = new Set();
  for (const st of sf.statements) {
    if (ts.isExportDeclaration(st) && !st.moduleSpecifier && st.exportClause && ts.isNamedExports(st.exportClause)) {
      for (const el of st.exportClause.elements) names.add((el.propertyName ?? el.name).text);
    } else if (ts.isExportAssignment(st) && !st.isExportEquals && ts.isIdentifier(st.expression)) {
      names.add(st.expression.text);
    }
  }
  return names;
}

/**
 * ctx: { ts, sf, path, ownerId, graph, declToId (callable decl node -> id), typeDeclToId (type decl node -> id),
 *        ownerMap (function node -> id, used to find the emitted caller), classes: [{ node, id }] }
 */
export function collectDeclarations(ctx) {
  const { ts, sf, path, ownerId, graph } = ctx;
  const fileFacets = ctx.fileFacets ?? {};
  const exportedNames = localExportNames(ts, sf);
  const sp = (n) => span(ts, sf, path, n);
  const idOf = (frag) => `ts::${path}#${frag}`;
  const reported = new Set();
  // An id is shared by a type and a value of the same name: the first declaration wins, the other is dropped.
  const claim = (id, kind, node) => {
    const old = graph.getNode(id);
    if (!old || old.kind === kind) return true;
    if (!reported.has(id)) {
      reported.add(id);
      ctx.onDuplicate?.(id, node, old.kind, kind);
    }
    return false;
  };

  const addType = (node, name, kind) => {
    const id = idOf(name);
    if (!claim(id, "type", node)) return null;
    const exported = hasMod(ts, node, ts.SyntaxKind.ExportKeyword) || exportedNames.has(name);
    graph.addNode({ id, kind: "type", name, span: sp(node), facets: { ...fileFacets, "ts.kind": kind, "ts.exported": str(exported) } });
    graph.addEdge(ownerId, "declares", id);
    ctx.typeDeclToId.set(node, id);
    return id;
  };

  const addCallable = (id, name, node, facets, fnNode, parentId) => {
    if (!claim(id, "callable", node)) return;
    const hasBody = Boolean(fnNode.body);
    graph.addNode({ id, kind: "callable", name, span: sp(node), facets: { ...fileFacets, ...facets }, hasBody });
    graph.addEdge(parentId, "declares", id);
    ctx.declToId.set(node, id);
    if (fnNode !== node) ctx.declToId.set(fnNode, id);
    if (hasBody || !ctx.ownerMap.has(fnNode)) ctx.ownerMap.set(fnNode, id);
  };

  const addMembers = (typeId, typeName, members) => {
    for (const m of members) {
      if (ts.isConstructorDeclaration(m)) {
        const id = idOf(`${typeName}.constructor`);
        addCallable(id, "constructor", m, { "ts.kind": "constructor", "ts.static": "false", "ts.async": "false" }, m, typeId);
        continue;
      }
      const name = memberName(ts, m.name);
      if (name === null) continue;
      const id = idOf(`${typeName}.${name}`);
      if (ts.isMethodDeclaration(m) || ts.isMethodSignature(m)) {
        const sig = ts.isMethodSignature(m);
        addCallable(id, name, m, {
          "ts.kind": sig ? "signature" : "method",
          "ts.static": str(hasMod(ts, m, ts.SyntaxKind.StaticKeyword)),
          "ts.async": str(hasMod(ts, m, ts.SyntaxKind.AsyncKeyword)),
        }, m, typeId);
      } else if (ts.isPropertyDeclaration(m) || ts.isPropertySignature(m)) {
        if (!claim(id, "field", m)) continue;
        graph.addNode({ id, kind: "field", name, span: sp(m), facets: { ...fileFacets, "ts.kind": "property" } });
        graph.addEdge(typeId, "declares", id);
      }
    }
  };

  for (const st of sf.statements) {
    const isDefault = hasMod(ts, st, ts.SyntaxKind.DefaultKeyword);
    if (ts.isClassDeclaration(st) || ts.isInterfaceDeclaration(st)) {
      const name = st.name ? st.name.text : isDefault ? "default" : null;
      if (name === null) continue;
      const isClass = ts.isClassDeclaration(st);
      const id = addType(st, name, isClass ? "class" : "interface");
      if (id === null) continue;
      if (isClass) ctx.classes.push({ node: st, id });
      addMembers(id, name, st.members);
    } else if (ts.isTypeAliasDeclaration(st)) {
      addType(st, st.name.text, "type");
    } else if (ts.isEnumDeclaration(st)) {
      addType(st, st.name.text, "enum");
    } else if (ts.isFunctionDeclaration(st)) {
      const name = st.name ? st.name.text : isDefault ? "default" : null;
      if (name === null) continue;
      const exported = hasMod(ts, st, ts.SyntaxKind.ExportKeyword) || exportedNames.has(name);
      addCallable(idOf(name), name, st, {
        "ts.kind": "function",
        "ts.exported": str(exported),
        "ts.async": str(hasMod(ts, st, ts.SyntaxKind.AsyncKeyword)),
      }, st, ownerId);
    } else if (ts.isVariableStatement(st)) {
      for (const decl of st.declarationList.declarations) {
        if (!ts.isIdentifier(decl.name)) continue;
        const fn = unwrapFunction(ts, decl.initializer);
        if (!fn) continue;
        const name = decl.name.text;
        const exported = hasMod(ts, st, ts.SyntaxKind.ExportKeyword) || exportedNames.has(name);
        addCallable(idOf(name), name, decl, {
          "ts.kind": "function",
          "ts.exported": str(exported),
          "ts.async": str(hasMod(ts, fn, ts.SyntaxKind.AsyncKeyword)),
        }, fn, ownerId);
      }
    }
  }
}

/** Component name from `export default defineComponent({ name })` or `export default { name }`. */
export function componentNameFromScript(ts, sf) {
  for (const st of sf.statements) {
    if (!ts.isExportAssignment(st) || st.isExportEquals) continue;
    let expr = st.expression;
    if (ts.isCallExpression(expr) && ts.isIdentifier(expr.expression) && expr.expression.text === "defineComponent") expr = expr.arguments[0];
    if (!expr || !ts.isObjectLiteralExpression(expr)) continue;
    for (const p of expr.properties) {
      if (!ts.isPropertyAssignment(p)) continue;
      const key = memberName(ts, p.name);
      if (key === "name" && (ts.isStringLiteral(p.initializer) || ts.isNoSubstitutionTemplateLiteral(p.initializer))) return p.initializer.text;
    }
  }
  return null;
}
