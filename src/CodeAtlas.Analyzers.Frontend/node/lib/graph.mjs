import { cmp } from "./sort.mjs";
import { jsonSize, wellFormed } from "./wellformed.mjs";

const NODE_OVERHEAD = 120;
const EDGE_OVERHEAD = 100;
const factsSize = (f) => Object.entries(f).reduce((n, [k, v]) => n + jsonSize(k) + jsonSize(v) + 2, 0);
const cleanFacets = (f) => Object.fromEntries(Object.entries(f).map(([k, v]) => [wellFormed(k), wellFormed(v)]));

export class Graph {
  #nodes = new Map();
  #edges = new Map();
  #budget;

  /** budget (optional): a Budget; when it refuses, the node or edge is not added (the answer is partial). */
  constructor(budget = null) {
    this.#budget = budget;
  }

  hasNode(id) {
    return this.#nodes.has(wellFormed(id));
  }

  getNode(id) {
    return this.#nodes.get(wellFormed(id));
  }

  /** First declaration wins. A callable with a body replaces a callable without one (overload group). */
  addNode(raw) {
    const id = wellFormed(raw.id);
    const old = this.#nodes.get(id);
    if (!old) {
      const node = { ...raw, id, name: wellFormed(raw.name), span: raw.span ? { ...raw.span, path: wellFormed(raw.span.path) } : raw.span, facets: cleanFacets(raw.facets) };
      if (this.#budget && !this.#budget.tryAdd(NODE_OVERHEAD + jsonSize(id) + jsonSize(node.name) + (node.span ? jsonSize(node.span.path) : 0) + factsSize(node.facets))) return;
      this.#nodes.set(id, node);
      return;
    }
    if (old.kind === "callable" && raw.kind === "callable" && old.hasBody === false && raw.hasBody === true) this.#nodes.set(id, { ...raw, id, name: wellFormed(raw.name), span: raw.span ? { ...raw.span, path: wellFormed(raw.span.path) } : raw.span, facets: cleanFacets(raw.facets) });
  }

  addExternal(id, name) {
    this.addNode({ id, kind: "external", name, span: null, facets: {} });
  }

  /** Repeated edges are emitted once. An Exact edge replaces a Heuristic one with the same key. */
  addEdge(rawFrom, kind, rawTo, confidence = "exact", facets = {}) {
    const from = wellFormed(rawFrom);
    const to = wellFormed(rawTo);
    const key = `${from}\u0000${kind}\u0000${to}`;
    const old = this.#edges.get(key);
    if (old && !(old.confidence !== "exact" && confidence === "exact")) return;
    const clean = cleanFacets(facets);
    if (!old && this.#budget && !this.#budget.tryAdd(EDGE_OVERHEAD + jsonSize(from) + jsonSize(to) + factsSize(clean))) return;
    this.#edges.set(key, { from, to, kind, confidence, facets: clean });
  }

  /** Sorted arrays. An edge whose end is not a node (cut by the budget or dropped as a duplicate) is removed. */
  toArrays() {
    const nodes = [...this.#nodes.values()]
      .map(({ id, kind, name, span, facets }) => ({ id, kind, name, span, facets }))
      .sort((a, b) => cmp(a.id, b.id));
    const edges = [...this.#edges.values()].filter((e) => this.#nodes.has(e.from) && this.#nodes.has(e.to)).sort((a, b) => cmp(a.from, b.from) || cmp(a.kind, b.kind) || cmp(a.to, b.to));
    return { nodes, edges };
  }
}
