import { createRequire } from "node:module";
import fs from "node:fs";
import path from "node:path";
import { parentPort, workerData } from "node:worker_threads";
import { analyze } from "./analysis.mjs";
import { writeAnswer } from "./answer.mjs";
import { EXIT } from "./exit-codes.mjs";
import { isInside } from "./repo-files.mjs";

const request = workerData.request;

function loadFromToolchain(name, required) {
  const req = createRequire(request.toolchainDir + "/");
  try {
    const resolved = req.resolve(name);
    // Never run code that sits inside the scanned repository.
    const root = fs.realpathSync(request.repoRoot);
    if (isInside(root, resolved) || isInside(root, path.resolve(resolved))) throw new Error(`${name} resolves inside the scanned repository`);
    return req(name);
  } catch (e) {
    if (required) throw Object.assign(new Error(`The toolchain at ${request.toolchainDir} has no usable ${name}: ${e.message}`), { exitCode: EXIT.toolchainMissing });
    return null;
  }
}

try {
  const ts = loadFromToolchain("typescript", true);
  const sfc = loadFromToolchain("@vue/compiler-sfc", false);
  const answer = analyze(request, { ts, sfc });
  parentPort.postMessage({ ok: true, json: writeAnswer(answer) });
} catch (e) {
  parentPort.postMessage({ ok: false, exitCode: e.exitCode ?? EXIT.crash, message: e && e.stack ? e.stack : String(e) });
}
