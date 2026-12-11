// Process exit codes of analyze.mjs. 0 is success, every other code is a crash for the host.
export const EXIT = Object.freeze({
  crash: 1,
  badRequest: 2,
  toolchainMissing: 3,
  parentGone: 5,
  outOfMemory: 7,
});

export function exitCodeForWorkerError(err) {
  return err && err.code === "ERR_WORKER_OUT_OF_MEMORY" ? EXIT.outOfMemory : EXIT.crash;
}
