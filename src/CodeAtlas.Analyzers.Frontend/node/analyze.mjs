// Entry point of the CodeAtlas frontend analyzer (protocol 1). One JSON request on stdin, one JSON answer on stdout.
import { Worker } from "node:worker_threads";
import { EXIT, exitCodeForWorkerError } from "./lib/exit-codes.mjs";
import { startParentWatcher, verifyHost } from "./lib/parent-watcher.mjs";
import { parseRequest, RequestError } from "./lib/request.mjs";

const die = (code, message) => {
  process.stderr.write(`${message}\n`, () => process.exit(code));
};

// A SIGKILL of the host must not leave this process behind: the main thread stays free while the worker computes.
startParentWatcher({ intervalMs: 500, onOrphan: () => die(EXIT.parentGone, "The parent process is gone. Exiting.") });

async function readStdin() {
  const chunks = [];
  for await (const c of process.stdin) chunks.push(c);
  return Buffer.concat(chunks).toString("utf8");
}

let request;
try {
  request = parseRequest(await readStdin());
} catch (e) {
  die(e instanceof RequestError ? EXIT.badRequest : EXIT.crash, `Invalid request: ${e.message}`);
}

if (request && !verifyHost({ hostPid: request.hostPid })) {
  die(EXIT.parentGone, "The host process is not the parent process. Exiting.");
  request = null;
}

if (request) {
  let result = null;
  const worker = new Worker(new URL("./lib/worker.mjs", import.meta.url), {
    workerData: { request },
    resourceLimits: { maxOldGenerationSizeMb: 3072, stackSizeMb: 256 },
  });
  worker.on("message", (m) => {
    result = m;
  });
  worker.on("error", (err) => die(exitCodeForWorkerError(err), `The analysis worker failed: ${err && err.stack ? err.stack : err}`));
  worker.on("exit", (code) => {
    if (result && result.ok) {
      process.stdout.on("error", () => process.exit(EXIT.crash));
      process.stdout.write(result.json + "\n", () => process.exit(0));
    } else if (result) {
      die(result.exitCode, result.message);
    } else {
      die(EXIT.crash, `The analysis worker ended without an answer (code ${code}).`);
    }
  });
}
