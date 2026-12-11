// One iterative pass over a source file (the tree can be very deep). Collects call expressions with their emitted
// owner, new expressions, HTTP call sites, dynamic imports and the maximal depth.

const AXIOS_VERBS = new Set(["get", "post", "put", "delete", "patch"]);

export function walkFile(ts, sf, ownerMap) {
  const out = { maxDepth: 0, calls: [], news: [], http: [], dynamicImports: [], jsx: [], routes: [] };
  const routeImported = hasReactRouterRouteImport(ts, sf);
  const nodes = [sf];
  const depths = [1];
  const owners = [null];
  while (nodes.length > 0) {
    const node = nodes.pop();
    const depth = depths.pop();
    const inherited = owners.pop();
    // A decorator runs outside its member: nothing below it is owned by the member (class, method, property, parameter).
    const owner = ts.isDecorator(node) ? null : ownerMap.get(node) ?? inherited;
    if (depth > out.maxDepth) out.maxDepth = depth;
    if (ts.isCallExpression(node)) {
      if (node.expression.kind === ts.SyntaxKind.ImportKeyword) {
        const arg = node.arguments[0];
        if (arg && (ts.isStringLiteral(arg) || ts.isNoSubstitutionTemplateLiteral(arg))) out.dynamicImports.push({ spec: arg.text, node: arg });
      } else {
        out.calls.push({ node, owner });
        const http = httpCall(ts, node);
        if (http) out.http.push(http);
      }
    } else if (ts.isNewExpression(node)) {
      out.news.push({ node, owner });
    } else if (ts.isJsxSelfClosingElement(node) || ts.isJsxOpeningElement(node)) {
      const tagName = node.tagName;
      let root = tagName;
      while (ts.isPropertyAccessExpression(root)) root = root.expression;
      if (ts.isIdentifier(root) && root.text.length > 0 && root.text[0] >= "A" && root.text[0] <= "Z") {
        out.jsx.push({ node: tagName, owner });
      }
      if (routeImported && ts.isIdentifier(tagName) && tagName.text === "Route") {
        const route = routeItem(ts, node, owner);
        if (route) out.routes.push(route);
      }
    }
    ts.forEachChild(node, (child) => {
      nodes.push(child);
      depths.push(depth + 1);
      owners.push(owner);
    });
  }
  return out;
}

/** True when the file imports `Route` from react-router or react-router-dom (named import). */
function hasReactRouterRouteImport(ts, sf) {
  for (const st of sf.statements) {
    if (!ts.isImportDeclaration(st) || !st.importClause?.namedBindings || !ts.isStringLiteral(st.moduleSpecifier)) continue;
    const spec = st.moduleSpecifier.text;
    if (spec !== "react-router" && spec !== "react-router-dom" && !spec.startsWith("react-router/")) continue;
    const bindings = st.importClause.namedBindings;
    if (ts.isNamedImports(bindings) && bindings.elements.some((el) => (el.propertyName ?? el.name).text === "Route" && el.name.text === "Route")) return true;
  }
  return false;
}

/** A React Router `<Route path="..." element={<Page />} />`: literal path plus the element component node.
 * A complex element form (conditional, call) keeps the path with a null elementNode: the route node
 * is still emitted, only the component edge is missing. */
function routeItem(ts, node, owner) {
  let routePath = null;
  let elementNode = null;
  for (const attr of node.attributes?.properties ?? []) {
    if (!ts.isJsxAttribute(attr)) continue;
    const init = attr.initializer;
    if (attr.name.text === "path") {
      if (init && ts.isStringLiteral(init)) routePath = init.text;
      else if (init && ts.isJsxExpression(init) && init.expression && ts.isStringLiteral(init.expression)) routePath = init.expression.text;
    } else if (attr.name.text === "element" && init && ts.isJsxExpression(init) && init.expression) {
      const expr = init.expression;
      if (ts.isJsxSelfClosingElement(expr) || ts.isJsxOpeningElement(expr)) elementNode = expr.tagName;
      else if (ts.isIdentifier(expr)) elementNode = expr;
    }
  }
  return routePath !== null ? { path: routePath, elementNode, owner, node } : null;
}

function httpCall(ts, call) {
  const callee = call.expression;
  let method;
  if (ts.isIdentifier(callee) && callee.text === "fetch") {
    method = fetchMethod(ts, call.arguments[1]);
  } else if (ts.isPropertyAccessExpression(callee) && ts.isIdentifier(callee.expression) && callee.expression.text === "axios" && ts.isIdentifier(callee.name) && AXIOS_VERBS.has(callee.name.text)) {
    method = callee.name.text.toUpperCase();
  } else {
    return null;
  }
  return { node: call, method, rawPath: rawPath(ts, call.arguments[0]) };
}

function fetchMethod(ts, options) {
  if (!options || !ts.isObjectLiteralExpression(options)) return "GET";
  for (const p of options.properties) {
    if (!ts.isPropertyAssignment(p)) continue;
    const key = ts.isIdentifier(p.name) || ts.isStringLiteral(p.name) ? p.name.text : null;
    if (key === "method") return ts.isStringLiteral(p.initializer) ? p.initializer.text : "GET";
  }
  return "GET";
}

function rawPath(ts, arg) {
  if (!arg) return null;
  if (ts.isStringLiteral(arg) || ts.isNoSubstitutionTemplateLiteral(arg)) return arg.text;
  if (ts.isTemplateExpression(arg)) return arg.head.text + arg.templateSpans.map((s) => "{}" + s.literal.text).join("");
  return null;
}
