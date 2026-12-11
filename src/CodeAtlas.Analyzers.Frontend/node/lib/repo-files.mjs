import fs from "node:fs";
import path from "node:path";

export const isInside = (root, p) => p === root || p.startsWith(root + path.sep);

/** TypeScript gives the compiler host and the resolver paths with "/" on every platform. The request keys use the native separator. */
export const toNativePath = path.sep === "/" ? (p) => p : (p) => (typeof p === "string" ? p.replaceAll("/", path.sep) : p);

export function hasNodeModulesSegment(root, abs) {
  return path.relative(root, abs).split(path.sep).includes("node_modules");
}

/** realpath of p when it exists and stays inside realRoot, else null. Read-only. */
export function realInside(realRoot, p) {
  try {
    const real = fs.realpathSync(p);
    return isInside(realRoot, real) ? real : null;
  } catch {
    return null;
  }
}

/**
 * Reads one repo file as UTF-8. Refuses anything that resolves outside realRoot (symlinks, "..", absolute paths).
 * Returns { ok: true, text } or { ok: false, code, message }.
 */
export function readRepoText(realRoot, rel, maxBytes) {
  const fail = (code, message) => ({ ok: false, code, message });
  if (path.isAbsolute(rel) || rel.split(/[\\/]/).includes("..")) return fail("frontend.file-unreadable", "The path is outside the repository.");
  const abs = path.resolve(realRoot, rel);
  if (!isInside(realRoot, abs)) return fail("frontend.file-unreadable", "The path is outside the repository.");
  let real;
  try {
    real = fs.realpathSync(abs);
  } catch (e) {
    return fail("frontend.file-unreadable", `The file cannot be read: ${e.code ?? e.message}.`);
  }
  if (!isInside(realRoot, real)) return fail("frontend.file-unreadable", "The file resolves to a path outside the repository.");
  try {
    const st = fs.statSync(real);
    if (!st.isFile()) return fail("frontend.file-unreadable", "The path is not a regular file.");
    if (st.size > maxBytes) return fail("frontend.source-too-large", `The file has ${st.size} bytes, the limit is ${maxBytes}. It is skipped.`);
    const buf = fs.readFileSync(real);
    if (buf.length > maxBytes) return fail("frontend.source-too-large", `The file has ${buf.length} bytes, the limit is ${maxBytes}. It is skipped.`);
    // A leading BOM is no source text: removing it here keeps every offset (TypeScript, Vue) equal to the file without it.
    const text = buf.toString("utf8");
    return { ok: true, text: text.charCodeAt(0) === 0xfeff ? text.slice(1) : text, real };
  } catch (e) {
    return fail("frontend.file-unreadable", `The file cannot be read: ${e.code ?? e.message}.`);
  }
}
