// Repo text can hold lone UTF-16 surrogates (for example "\ud800" in a string literal). A strict UTF-8 JSON reader
// refuses them, so every string that enters the answer goes through wellFormed. (No String.prototype.toWellFormed: Node 18.)
const LONE = /[\ud800-\udbff](?![\udc00-\udfff])|(?<![\ud800-\udbff])[\udc00-\udfff]/g;
const HAS_SURROGATE = /[\ud800-\udfff]/;

export function wellFormed(s) {
  if (typeof s !== "string" || !HAS_SURROGATE.test(s)) return s;
  return s.replace(LONE, "\ufffd");
}

/** Cuts to at most max UTF-16 units without leaving a lone high surrogate at the end. */
export function clip(s, max) {
  if (s.length <= max) return s;
  const hi = s.charCodeAt(max - 1);
  return s.slice(0, hi >= 0xd800 && hi <= 0xdbff ? max - 1 : max);
}

const ESCAPED = /[\u0000-\u001f"\\]/g;
/** Upper estimate of the bytes a string takes in the JSON answer. */
export function jsonSize(s) {
  if (typeof s !== "string") return 4;
  let n = Buffer.byteLength(s) + 2;
  const m = s.match(ESCAPED);
  if (m) n += 5 * m.length;
  return n;
}

export class Budget {
  used = 0;
  full = false;
  constructor(max, onFull) {
    this.max = max;
    this.onFull = onFull;
  }

  /** Adds cost when it fits. After the first refusal every later request is refused (deterministic cut). */
  tryAdd(cost) {
    if (this.full || this.used + cost > this.max) {
      this.markFull();
      return false;
    }
    this.used += cost;
    return true;
  }

  markFull() {
    if (!this.full) {
      this.full = true;
      this.onFull?.();
    }
  }
}
