import { cmp } from "./sort.mjs";
import { clip, wellFormed } from "./wellformed.mjs";

const MAX_MESSAGE = 2048;

// Collects diagnostics, applies the per-code cap at the end so the result does not depend on discovery order.
export class Diagnostics {
  #items = [];

  add(code, message, path = null, line = 1, column = 1) {
    this.#items.push({ code, message: wellFormed(clip(message, MAX_MESSAGE)), path: path === null ? null : wellFormed(path), line, column });
  }

  finish(maxPerCode) {
    const sorted = [...this.#items].sort(compareDiagnostic);
    const kept = [];
    const dropped = new Map();
    const seen = new Map();
    for (const d of sorted) {
      const n = (seen.get(d.code) ?? 0) + 1;
      seen.set(d.code, n);
      if (n <= maxPerCode) kept.push(d);
      else dropped.set(d.code, (dropped.get(d.code) ?? 0) + 1);
    }
    for (const [code, count] of dropped) {
      kept.push({ code: `${code}-more`, message: `${count} more ${code} diagnostics were not reported (limit ${maxPerCode}).`, path: null, line: 1, column: 1 });
    }
    return kept.sort(compareDiagnostic);
  }
}

function compareDiagnostic(a, b) {
  return cmp(a.path ?? "", b.path ?? "") || a.line - b.line || a.column - b.column || cmp(a.code, b.code) || cmp(a.message, b.message);
}
