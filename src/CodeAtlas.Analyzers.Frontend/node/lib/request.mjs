// Request validation (protocol 1). Throws RequestError; analyze.mjs maps it to exit code 2.
export class RequestError extends Error {}

export const DEFAULT_LIMITS = Object.freeze({ maxFileBytes: 1048576, maxFiles: 20000, maxCalls: 20000, maxDiagnosticsPerCode: 200, deadlineMs: 240000, maxTotalBytes: 8388608, maxAnswerBytes: 50331648, maxImportsPerFile: 5000, maxTotalImports: 200000 });
const LANGUAGES = new Set(["typescript", "vue", "angular-template"]);
const isAbsolutePath = (p) => typeof p === "string" && (p.startsWith("/") || /^[A-Za-z]:[\\/]/.test(p) || p.startsWith("\\\\"));

export function parseRequest(text) {
  let req;
  try {
    req = JSON.parse(text);
  } catch (e) {
    throw new RequestError(`request is not valid JSON: ${e.message}`);
  }
  if (req === null || typeof req !== "object" || Array.isArray(req)) throw new RequestError("request must be a JSON object");
  if (req.protocol !== 1) throw new RequestError(`unsupported protocol ${JSON.stringify(req.protocol)}, expected 1`);
  if (!isAbsolutePath(req.repoRoot)) throw new RequestError("repoRoot must be an absolute path");
  if (!isAbsolutePath(req.toolchainDir)) throw new RequestError("toolchainDir must be an absolute path");
  if (!Array.isArray(req.files)) throw new RequestError("files must be an array");
  const files = req.files.map((f, i) => {
    if (f === null || typeof f !== "object" || typeof f.path !== "string" || f.path === "" || f.path.includes("\0")) {
      throw new RequestError(`files[${i}].path must be a non-empty string`);
    }
    if (!LANGUAGES.has(f.language)) throw new RequestError(`files[${i}].language must be typescript, vue or angular-template`);
    return { path: f.path, language: f.language };
  });
  const limits = { ...DEFAULT_LIMITS };
  if (req.limits !== undefined) {
    if (req.limits === null || typeof req.limits !== "object") throw new RequestError("limits must be an object");
    for (const key of Object.keys(DEFAULT_LIMITS)) {
      if (req.limits[key] === undefined) continue;
      const v = req.limits[key];
      if (!Number.isInteger(v) || v < 1) throw new RequestError(`limits.${key} must be a positive integer`);
      limits[key] = v;
    }
  }
  let hostPid;
  if (req.hostPid !== undefined) {
    if (!Number.isInteger(req.hostPid) || req.hostPid < 1) throw new RequestError("hostPid must be a positive integer");
    hostPid = req.hostPid;
  }
  return { protocol: 1, hostPid, repoRoot: req.repoRoot, toolchainDir: req.toolchainDir, files, limits };
}
