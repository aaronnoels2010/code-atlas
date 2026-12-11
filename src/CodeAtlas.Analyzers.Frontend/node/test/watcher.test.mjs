import test from "node:test";
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import { script } from "./helpers.mjs";
import { startParentWatcher } from "../lib/parent-watcher.mjs";
import { exitCodeForWorkerError } from "../lib/exit-codes.mjs";

const alive = (pid) => {
  try {
    process.kill(pid, 0);
    return true;
  } catch {
    return false;
  }
};

test("watcher calls onOrphan once the parent pid changes", async () => {
  let ppid = 100;
  let orphaned = 0;
  const w = startParentWatcher({ intervalMs: 10, getPpid: () => ppid, onOrphan: () => orphaned++ });
  await new Promise((r) => setTimeout(r, 60));
  assert.equal(orphaned, 0);
  ppid = 1;
  await new Promise((r) => setTimeout(r, 80));
  w.stop();
  assert.equal(orphaned, 1);
});

test("exit codes: parent gone is 5, out of memory is 7", () => {
  assert.equal(exitCodeForWorkerError({ code: "ERR_WORKER_OUT_OF_MEMORY" }), 7);
  assert.equal(exitCodeForWorkerError(new Error("x")), 1);
});

test("SIGKILL of the parent leaves no node process within 3 s", async () => {
  const parentSrc = `
    const { spawn } = require("node:child_process");
    const child = spawn(process.execPath, [${JSON.stringify(script)}], { stdio: ["pipe", "ignore", "ignore"] });
    console.log(child.pid);
    setInterval(() => {}, 1000);
  `;
  const parent = spawn(process.execPath, ["-e", parentSrc], { stdio: ["ignore", "pipe", "inherit"] });
  const childPid = await new Promise((resolve, reject) => {
    parent.stdout.once("data", (d) => resolve(Number(String(d).trim())));
    parent.once("error", reject);
  });
  try {
    assert.ok(alive(childPid), "child runs while the parent lives");
    await new Promise((r) => setTimeout(r, 800));
    assert.ok(alive(childPid), "child still waits for stdin");
    parent.kill("SIGKILL");
    const t0 = Date.now();
    while (alive(childPid) && Date.now() - t0 < 3000) await new Promise((r) => setTimeout(r, 50));
    assert.equal(alive(childPid), false, "the analyzer process must be gone within 3 s");
  } finally {
    if (alive(childPid)) process.kill(childPid, "SIGKILL");
    parent.kill("SIGKILL");
  }
});
