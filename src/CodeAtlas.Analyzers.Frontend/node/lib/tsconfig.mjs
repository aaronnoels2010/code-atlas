import path from "node:path";

const MAX_PATH_KEYS = 256;
const MAX_SUBSTITUTIONS = 1024; // in all keys together, and also the length of one array
const MAX_SUBSTITUTION_LENGTH = 1024;
const MAX_NESTING = 64;
const isStringArrayMap = (v) => v !== null && typeof v === "object" && !Array.isArray(v) && Object.values(v).every((a) => Array.isArray(a) && a.every((s) => typeof s === "string"));

/**
 * Deepest bracket nesting of a JSON(C) text, strings and comments skipped. Linear, no recursion: it runs BEFORE the
 * TypeScript parser, whose recursion a few thousand "[" would overflow.
 */
export function maxNesting(text) {
  let depth = 0;
  let max = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text.charCodeAt(i);
    if (c === 0x22) {
      for (i++; i < text.length && text.charCodeAt(i) !== 0x22; i++) if (text.charCodeAt(i) === 0x5c) i++;
    } else if (c === 0x2f && text.charCodeAt(i + 1) === 0x2f) {
      while (i < text.length && text.charCodeAt(i) !== 0x0a) i++;
    } else if (c === 0x2f && text.charCodeAt(i + 1) === 0x2a) {
      const end = text.indexOf("*/", i + 2);
      i = end < 0 ? text.length : end + 1;
    } else if (c === 0x5b || c === 0x7b) {
      if (++depth > max) max = depth;
    } else if (c === 0x5d || c === 0x7d) {
      depth = Math.max(0, depth - 1);
    }
  }
  return max;
}

const MAX_REFERENCES = 64;

/**
 * Reads the root tsconfig.json (else jsconfig.json) through the hermetic host. Only baseUrl and paths are used,
 * `extends` is ignored. One level of `references` is followed: a solution-style root (`"files": []`) points at
 * app configs that carry the path mappings. Root keys win; referenced keys fill gaps in order. Returns
 * { baseUrl?, paths?, invalid?: { file, message } }. Never throws: repo text decides everything this reads.
 */
export function loadPathOptions(ts, host, repoRoot) {
  for (const name of ["tsconfig.json", "jsconfig.json"]) {
    try {
      const abs = path.join(repoRoot, name);
      if (!host.fileExists(abs)) continue;
      const text = host.readFile(abs);
      if (text === undefined) continue;
      const root = readConfig(ts, name, text, repoRoot);
      if (root.invalid) return root;
      return followReferences(ts, host, repoRoot, root);
    } catch (e) {
      return { invalid: { file: name, message: `the file cannot be read (${e && e.message ? e.message : e})` } };
    }
  }
  return {};
}

function followReferences(ts, host, repoRoot, root) {
  const result = root.result;
  let firstInvalid = null;
  for (const ref of root.refs.slice(0, MAX_REFERENCES)) {
    const refPath = typeof ref === "string" ? ref : ref && typeof ref === "object" ? ref.path : null;
    if (typeof refPath !== "string") continue;
    const abs = path.resolve(repoRoot, refPath);
    const rel = path.relative(repoRoot, abs);
    if (rel === ".." || rel.startsWith(".." + path.sep) || path.isAbsolute(rel)) continue;
    const configAbs = abs.endsWith(".json") ? abs : path.join(abs, "tsconfig.json");
    if (!host.fileExists(configAbs)) continue;
    const text = host.readFile(configAbs);
    if (text === undefined) continue;
    const relName = path.relative(repoRoot, configAbs).split(path.sep).join("/");
    const parsed = readConfig(ts, relName, text, path.dirname(configAbs));
    // A bad referenced config loses only its own keys: the root result and earlier references stay.
    if (parsed.invalid) {
      firstInvalid ??= parsed.invalid;
      continue;
    }
    if (result.baseUrl === undefined && parsed.result.baseUrl !== undefined) result.baseUrl = parsed.result.baseUrl;
    if (parsed.result.paths !== undefined) {
      result.paths ??= {};
      // Substitutions resolve against the referenced config baseUrl, or against its folder when it has none
      // (the `tsc` rule for paths without baseUrl). Rewrite against the merged base (the repo root when the
      // merged result has no baseUrl; the resolver defaults to the root there as well).
      const mergedBase = result.baseUrl ?? repoRoot;
      const refBase = parsed.result.baseUrl ?? path.dirname(configAbs);
      for (const [key, value] of Object.entries(parsed.result.paths)) {
        if (key in result.paths) continue;
        result.paths[key] = refBase !== mergedBase
          ? value.map((sub) => path.relative(mergedBase, path.resolve(refBase, sub)))
          : value;
      }
      const lists = Object.values(result.paths);
      const total = lists.reduce((n, a) => n + a.length, 0);
      if (lists.length > MAX_PATH_KEYS || total > MAX_SUBSTITUTIONS) {
        firstInvalid ??= { file: relName, message: "paths exceeds the limits after following references" };
        continue;
      }
    }
  }
  return firstInvalid ? { ...result, invalid: firstInvalid } : result;
}

function readConfig(ts, name, text, dir) {
  const invalid = (message) => ({ invalid: { file: name, message } });
  const nesting = maxNesting(text);
  if (nesting > MAX_NESTING) return invalid(`the nesting is ${nesting} levels deep, the limit is ${MAX_NESTING}`);
  const parsed = ts.parseConfigFileTextToJson(name, text);
  if (parsed.error) return invalid(ts.flattenDiagnosticMessageText(parsed.error.messageText, " "));
  const cfg = parsed.config;
  if (cfg === null || typeof cfg !== "object" || Array.isArray(cfg)) return invalid("the root value is not an object");
  const refs = Array.isArray(cfg.references) ? cfg.references : [];
  const co = cfg.compilerOptions;
  if (co === undefined) return { result: {}, refs };
  if (co === null || typeof co !== "object" || Array.isArray(co)) return invalid("compilerOptions is not an object");
  const result = {};
  if (co.baseUrl !== undefined) {
    if (typeof co.baseUrl !== "string") return invalid("baseUrl is not a string");
    result.baseUrl = path.resolve(dir, co.baseUrl);
  }
  if (co.paths !== undefined) {
    if (!isStringArrayMap(co.paths)) return invalid("paths is not a map of string arrays");
    const lists = Object.values(co.paths);
    if (lists.length > MAX_PATH_KEYS) return invalid(`paths has ${lists.length} keys, the limit is ${MAX_PATH_KEYS}`);
    const total = lists.reduce((n, a) => n + a.length, 0);
    if (total > MAX_SUBSTITUTIONS) return invalid(`paths has ${total} substitutions, the limit is ${MAX_SUBSTITUTIONS}`);
    if (lists.some((a) => a.some((s) => s.length > MAX_SUBSTITUTION_LENGTH))) return invalid(`a paths substitution is longer than ${MAX_SUBSTITUTION_LENGTH} characters`);
    result.paths = co.paths;
  }
  return { result, refs };
}
