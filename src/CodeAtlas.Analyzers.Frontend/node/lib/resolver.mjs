import path from "node:path";
import { toNativePath } from "./repo-files.mjs";

const BASE_OPTIONS = (ts) => ({
  target: ts.ScriptTarget.ESNext,
  module: ts.ModuleKind.ESNext,
  moduleResolution: ts.ModuleResolutionKind.Bundler,
  noLib: true,
  noResolve: false,
  skipLibCheck: true,
  allowJs: false,
  checkJs: false,
  strict: false,
  noEmit: true,
  types: [],
  jsx: ts.JsxEmit.Preserve,
  allowArbitraryExtensions: true,
  isolatedModules: true,
});

/** Hermetic compiler options plus baseUrl and paths. Without paths the alias @/ maps to src/. */
export function buildOptions(ts, repoRoot, pathOptions) {
  const options = BASE_OPTIONS(ts);
  if (pathOptions.baseUrl) options.baseUrl = pathOptions.baseUrl;
  if (pathOptions.paths) {
    options.paths = pathOptions.paths;
    options.pathsBasePath = repoRoot;
  } else {
    options.paths = { "@/*": ["src/*"] };
    options.pathsBasePath = repoRoot;
  }
  return options;
}

function matchesPattern(key, spec) {
  const star = key.indexOf("*");
  if (star < 0) return key === spec;
  const prefix = key.slice(0, star);
  const suffix = key.slice(star + 1);
  return spec.length >= prefix.length + suffix.length && spec.startsWith(prefix) && spec.endsWith(suffix);
}

const ASSET_EXT = /\.(css|scss|sass|less|styl|svg|png|jpe?g|gif|webp|avif|ico|bmp|woff2?|ttf|eot|otf|mp3|mp4|webm|ogg|wav|json|txt|md|html|wasm)$/i;
const isAsset = (spec) => ASSET_EXT.test(spec);
// "./x.ts?raw" and "./x#frag" resolve as "./x.ts" and "./x". A "#" or "?" at index 0 belongs to the specifier ("#imports").
const stripSuffix = (spec) => {
  const i = spec.slice(1).search(/[?#]/);
  return i < 0 ? spec : spec.slice(0, i + 1);
};
// A bare specifier is an npm package when its name part is `name` or `@scope/name` (or a node: builtin). `~/x`, `#imports`, `http://x`, `virtual:y` are not.
const NPM_NAME = /^(node:[a-z0-9_/]+|(@[A-Za-z0-9][\w.-]*\/)?[A-Za-z0-9][\w.-]*)$/;
const isNpmSpec = (spec) => NPM_NAME.test(spec.startsWith("@") ? spec.split("/").slice(0, 2).join("/") : spec.split("/")[0]) && !(spec.startsWith("@") && !spec.includes("/"));

export function packageName(spec) {
  const parts = spec.split("/");
  return spec.startsWith("@") && parts.length > 1 ? `${parts[0]}/${parts[1]}` : parts[0];
}

/**
 * resolve(spec, containingAbs) gives one of
 *   { kind: "file", path }    the import resolves to a file of the request
 *   { kind: "ignored" }       resolves to a file we do not analyze (plain js, declaration file)
 *   { kind: "npm", name }     bare specifier that does not resolve inside the repo
 *   { kind: "skipped" }     resolves to a repo file that was skipped (too large, unreadable, over a cap)
 *   { kind: "unresolved" }    relative or alias specifier that does not resolve
 */
export function createResolver({ ts, host, options, pathOptions, fileByAbs, skippedByAbs = new Map() }) {
  const resolutionOptions = { ...options, allowJs: true };
  const cache = ts.createModuleResolutionCache(host.getCurrentDirectory(), (f) => f, resolutionOptions);
  const patterns = pathOptions.paths ? Object.keys(pathOptions.paths) : ["@/*"];

  return function resolve(rawSpec, containingAbs) {
    const spec = stripSuffix(rawSpec);
    const local = spec.startsWith(".") || spec.startsWith("/") || path.isAbsolute(spec);
    // Assets are ignored when relative, when they match an alias pattern, or when they are no package name (`~/x.svg`).
    // `pkg/styles.css` of an npm package keeps its npm edge.
    if (isAsset(spec) && (local || patterns.some((p) => matchesPattern(p, spec)) || !isNpmSpec(spec))) return { kind: "ignored" };
    const r = ts.resolveModuleName(spec, containingAbs, resolutionOptions, host, cache).resolvedModule;
    if (r) {
      const resolvedAbs = toNativePath(r.resolvedFileName);
      const hit = fileByAbs.get(resolvedAbs);
      if (hit) return { kind: "file", path: hit };
      return skippedByAbs.has(resolvedAbs) ? { kind: "skipped" } : { kind: "ignored" };
    }
    if (local) return { kind: "unresolved" };
    if (patterns.some((p) => matchesPattern(p, spec))) return { kind: "unresolved" };
    if (!isNpmSpec(spec)) return { kind: "unresolved" };
    return { kind: "npm", name: packageName(spec) };
  };
}
