import fs from "node:fs";
import path from "node:path";
import { hasNodeModulesSegment, isInside, realInside } from "./repo-files.mjs";

const EXISTENCE_ONLY = /\.(d\.[cm]?ts|[cm]?js|jsx)$/;
const CONFIG_NAMES = ["tsconfig.json", "jsconfig.json"];
const MAX_CONFIG_BYTES = 1048576;

/**
 * Hermetic compiler host. Content is served only for: the sources in `files` (abs path -> text; includes the virtual
 * .vue script sources) and the root tsconfig.json / jsconfig.json. Existence (never content) is also visible for plain
 * js and declaration files inside the repo so that an import of them is not reported as unresolved.
 * Everything else, node_modules and lib files included, is "not found". No writes.
 */
export function createCompilerHost({ ts, repoRoot, files, sourceFiles = new Map(), existenceOnly = new Set() }) {
  const configPaths = new Set(CONFIG_NAMES.map((n) => path.join(repoRoot, n)));
  const insideRepo = (p) => typeof p === "string" && isInside(repoRoot, p) && !hasNodeModulesSegment(repoRoot, p);

  const readConfig = (p) => {
    const real = realInside(repoRoot, p);
    if (!real) return undefined;
    try {
      const st = fs.statSync(real);
      if (!st.isFile() || st.size > MAX_CONFIG_BYTES) return undefined;
      return fs.readFileSync(real, "utf8");
    } catch {
      return undefined;
    }
  };

  return {
    fileExists(p) {
      if (files.has(p) || existenceOnly.has(p)) return true;
      if (!insideRepo(p)) return false;
      if (configPaths.has(p)) return readConfig(p) !== undefined;
      if (!EXISTENCE_ONLY.test(p)) return false;
      const real = realInside(repoRoot, p);
      try {
        return real !== null && fs.statSync(real).isFile();
      } catch {
        return false;
      }
    },
    readFile(p) {
      if (files.has(p)) return files.get(p);
      if (configPaths.has(p)) return readConfig(p);
      return undefined;
    },
    directoryExists(p) {
      if (!insideRepo(p)) return false;
      const real = realInside(repoRoot, p);
      try {
        return real !== null && fs.statSync(real).isDirectory();
      } catch {
        return false;
      }
    },
    getDirectories: () => [],
    getSourceFile(fileName, languageVersionOrOptions) {
      const cached = sourceFiles.get(fileName);
      if (cached) return cached;
      const text = files.get(fileName);
      if (text === undefined) return undefined;
      const sf = ts.createSourceFile(fileName, text, languageVersionOrOptions, false);
      sourceFiles.set(fileName, sf);
      return sf;
    },
    getDefaultLibFileName: () => path.join(repoRoot, "__no-lib__.d.ts"),
    writeFile() {},
    getCurrentDirectory: () => repoRoot,
    getCanonicalFileName: (f) => f,
    useCaseSensitiveFileNames: () => true,
    getNewLine: () => "\n",
  };
}
