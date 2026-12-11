// One iterative pass over a source file (the tree can be very deep). Collects call expressions with their emitted
// owner, new expressions, HTTP call sites, dynamic imports and the maximal depth.

const AXIOS_VERBS = new Set(["get", "post", "put", "delete", "patch"]);

export function walkFile(ts, sf, ownerMap) {
  const out = { maxDepth: 0, calls: [], news: [], http: [], dynamicImports: [], jsx: [] };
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
    }
    ts.forEachChild(node, (child) => {
      nodes.push(child);
      depths.push(depth + 1);
      owners.push(owner);
    });
  }
  return out;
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
