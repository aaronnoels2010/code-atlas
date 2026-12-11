// Vue single-file component handling. Everything outside the script blocks is blanked with spaces (newlines kept)
// so that every position of the script maps 1:1 to the original file.

const ELEMENT = 1;
const COMPONENT = 1;

export function blankOutsideRanges(text, ranges) {
  const blank = text.replace(/[^\r\n]/g, " ");
  let out = "";
  let at = 0;
  for (const [start, end] of [...ranges].sort((a, b) => a[0] - b[0])) {
    if (start < at) continue;
    out += blank.slice(at, start) + text.slice(start, end);
    at = end;
  }
  return out + blank.slice(at);
}

/**
 * Returns { blanked, hasScript, hasSetup, lang, errors: [{message, line, column}], tags: [string] }.
 * Never throws: a compiler failure becomes an error entry.
 */
export function parseVue(sfc, text, filename) {
  const result = { blanked: text.replace(/[^\r\n]/g, " "), hasScript: false, hasSetup: false, lang: "ts", errors: [], tags: [] };
  let parsed;
  try {
    parsed = sfc.parse(text, { filename, sourceMap: false });
  } catch (e) {
    result.errors.push({ message: `The Vue compiler failed: ${e && e.message ? e.message : e}`, line: 1, column: 1 });
    return result;
  }
  for (const err of parsed.errors ?? []) {
    const start = err.loc && err.loc.start;
    result.errors.push({ message: String(err.message ?? err), line: start ? start.line : 1, column: start ? start.column : 1 });
  }
  const d = parsed.descriptor;
  const blocks = [d.script, d.scriptSetup].filter(Boolean);
  result.hasScript = blocks.length > 0;
  result.hasSetup = Boolean(d.scriptSetup);
  const lang = blocks.map((b) => b.lang).find(Boolean);
  if (lang === "tsx" || lang === "jsx") result.lang = "tsx";
  // A block with an external src has no own content.
  result.blanked = blankOutsideRanges(text, blocks.filter((b) => !b.src).map((b) => [b.loc.start.offset, b.loc.end.offset]));
  result.tags = templateComponentTags(d.template && d.template.ast);
  return result;
}

/** Tags of non-native elements in the template, document order, iterative (templates can be deep). */
function templateComponentTags(root) {
  const tags = [];
  if (!root) return tags;
  const stack = [root];
  while (stack.length > 0) {
    const n = stack.pop();
    if (n && n.type === ELEMENT && n.tagType === COMPONENT) tags.push(n.tag);
    if (n && Array.isArray(n.children)) for (let i = n.children.length - 1; i >= 0; i--) stack.push(n.children[i]);
  }
  return tags;
}

export const normalizeTag = (s) => s.toLowerCase().replace(/-/g, "");
