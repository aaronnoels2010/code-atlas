import fs from "node:fs";
import vm from "node:vm";

const htmlPath = process.argv[2];
if (!htmlPath) {
  console.error("usage: node dashboard_architecture.test.mjs <dashboard.html>");
  process.exit(2);
}

const html = fs.readFileSync(htmlPath, "utf8");
const payloadMatch = html.match(/<script type="application\/json" id="snapshot-data">([\s\S]*?)<\/script>/);
const scriptMatch = html.match(/<script>\s*([\s\S]*?)<\/script>/);
if (!payloadMatch || !scriptMatch) {
  console.error("dashboard page is missing the snapshot payload or inline script");
  process.exit(1);
}

function assert(condition, message) {
  if (!condition) throw new Error(message);
}

function makeElements(source) {
  const elements = [];
  const tag = /<[a-zA-Z][\w:-]*(\s[^<>]*?)?\/?>/g;
  let match;
  while ((match = tag.exec(source)) !== null) {
    const attrs = {};
    const attr = /([a-zA-Z_:][-a-zA-Z0-9_:.]*)="([^"]*)"/g;
    let part;
    while ((part = attr.exec(match[0])) !== null) attrs[part[1]] = part[2];
    const data = {};
    for (const [key, value] of Object.entries(attrs)) {
      if (!key.startsWith("data-")) continue;
      const name = key.slice(5).replace(/-([a-z])/g, (_, c) => c.toUpperCase());
      data[name] = value;
    }
    const listeners = new Map();
    elements.push({
      attrs,
      dataset: data,
      addEventListener(type, callback) {
        if (!listeners.has(type)) listeners.set(type, []);
        listeners.get(type).push(callback);
      },
      click() {
        for (const callback of listeners.get("click") || []) {
          callback({ target: this, currentTarget: this, preventDefault() {}, stopPropagation() {} });
        }
      },
    });
  }
  return elements;
}

const app = {
  innerHTML: "",
  elements: [],
  set innerHTMLMarkup(value) {
    this.innerHTMLValue = value;
    this.elements = makeElements(value);
  },
  get innerHTMLMarkup() {
    return this.innerHTMLValue || "";
  },
  querySelectorAll(selector) {
    const match = selector.match(/^\[([a-zA-Z0-9_-]+)\]$/);
    if (!match) return [];
    return this.elements.filter((element) => element.attrs[match[1]] !== undefined);
  },
  querySelector(selector) {
    return this.querySelectorAll(selector)[0] || null;
  },
};

// The real page uses the innerHTML property; keep a plain ECMAScript object
// (not a class accessor) so vm can set it the same way.
let markup = "";
let elements = [];
const appFacade = {
  get innerHTML() { return markup; },
  set innerHTML(value) { markup = value; elements = makeElements(value); },
  querySelectorAll(selector) {
    const match = selector.match(/^\[([a-zA-Z0-9_-]+)\]$/);
    if (!match) return [];
    return elements.filter((element) => element.attrs[match[1]] !== undefined);
  },
  querySelector(selector) { return this.querySelectorAll(selector)[0] || null; },
};

const historyUrls = [];
const errors = [];
const sandbox = {
  console: {
    error(...args) { errors.push(args.map(String).join(" ")); },
    warn() {},
    log() {},
  },
  document: {
    getElementById(id) {
      if (id === "snapshot-data") return { textContent: payloadMatch[1] };
      if (id === "app") return appFacade;
      return null;
    },
  },
  location: { search: "?view=architecture" },
  history: { replaceState(_state, _title, url) { historyUrls.push(url); } },
  URLSearchParams,
  setTimeout,
  clearTimeout,
};

try {
  vm.runInNewContext(scriptMatch[1], sandbox, { filename: "dashboard.html", timeout: 5000 });

  const initial = appFacade.innerHTML;
  assert(initial.includes("<svg"), "diagram view should render its server-built SVG");
  assert(initial.includes('data-module="ui"'), "diagram rail/layout should include the ui module");
  assert(initial.includes('data-module="api"'), "diagram rail/layout should include the api module");
  assert(initial.includes('data-module="data"'), "diagram rail/layout should include the data module");
  assert(appFacade.querySelectorAll("[data-arch-view]").length === 4, "architecture view should expose four subviews");

  const tab = (name) => {
    const found = appFacade.querySelectorAll("[data-arch-view]").find((element) => element.dataset.archView === name);
    assert(found, `missing architecture subview tab: ${name}`);
    return found;
  };

  tab("matrix").click();
  assert(historyUrls.includes("?view=architecture&arch=matrix"), "matrix tab should update the URL");
  const matrix = appFacade.innerHTML;
  assert(matrix.includes('class="matrix"'), "matrix view should render the server matrix table");
  assert(matrix.includes('class="has"'), "matrix view should render non-zero dependency cells");
  assert(!matrix.includes("<svg"), "matrix view should replace the diagram stage");

  tab("treemap").click();
  assert(historyUrls.includes("?view=architecture&arch=treemap"), "treemap tab should update the URL");
  const treemap = appFacade.innerHTML;
  assert(treemap.includes('class="treemap"'), "treemap view should render the server treemap");
  assert(treemap.includes('class="treemap-item'), "treemap view should render module items");
  assert(!treemap.includes('class="matrix"'), "treemap view should replace the matrix stage");

  tab("blast").click();
  assert(historyUrls.includes("?view=architecture&arch=blast"), "blast tab should update the URL");
  const blast = appFacade.innerHTML;
  assert(blast.includes('class="blast"'), "blast view should render the blast-radius panel");
  assert(blast.includes("No base snapshot"), "blast view should explain when no base snapshot is available");
  tab("treemap").click();

  const apiButton = appFacade.querySelectorAll("[data-module]").find((element) =>
    element.dataset.module === "api" && (element.attrs.class || "").split(/\s+/).includes("arch-module-btn"));
  assert(apiButton, "module rail should include a selectable api module");
  apiButton.click();
  const details = appFacade.innerHTML;
  assert(details.includes("arch.forbidden-dependency"), "selected module details should link its finding");
  assert(details.includes("src/api/Handler.cs:25"), "selected module details should include finding evidence");
  assert(details.includes('class="treemap"'), "selecting a module should keep the active treemap tab");
  assert(!details.includes("NaN") && !details.includes("undefined"), "architecture view should not render invalid values");
  assert(errors.length === 0, `console errors: ${errors.join("; ")}`);

  console.log("ok dashboard architecture views");
} catch (error) {
  console.error(error && error.stack ? error.stack : String(error));
  process.exit(1);
}
