#!/usr/bin/env node
// Checks the presence of the gate rows and slice evidence in a run record.
// Usage: node scripts/check-run.mjs runs/<id> | --check
// v2 (2026-12-10): Tier/Budget validated, job types read from job-types.json
// with a composed fallback, blocked reports accepted, evidence gate needs a
// stored exit result, secret scan over brief/record/report/trace. Tier,
// Budget and evidence-format rules apply to runs started on/after 2026-12-10;
// older runs pass with a note instead of a rewrite of history.
import { readFileSync, existsSync, readdirSync, mkdtempSync, mkdirSync, writeFileSync, rmSync } from "node:fs";
import { join, resolve, dirname, basename } from "node:path";
import { fileURLToPath } from "node:url";
import { spawnSync } from "node:child_process";
import { tmpdir } from "node:os";

const scriptDir = dirname(fileURLToPath(import.meta.url));
let JOB_TYPES = null;
try {
  JOB_TYPES = JSON.parse(readFileSync(join(scriptDir, "job-types.json"), "utf8"));
} catch {
  JOB_TYPES = null;
}
const TYPES = JOB_TYPES
  ? new Set(Object.keys(JOB_TYPES).filter((k) => k !== "note"))
  : new Set(["feature", "bug", "docs", "changelog", "audit", "refactor", "composed"]);
const V2_FROM = "2026-12-10";
const SECRET_PATTERNS = [
  ["openai-style key", /sk-[A-Za-z0-9_-]{20,}/],
  ["github token", /\bgh[pousr]_[A-Za-z0-9]{20,}/],
  ["aws access key", /\bAKIA[0-9A-Z]{16}\b/],
  ["private key block", /-----BEGIN [A-Z ]*PRIVATE KEY-----/],
  ["slack token", /\bxox[baprs]-[A-Za-z0-9-]{10,}/],
  ["authorization header", /Authorization:\s*(Bearer|Basic)\s+\S+/i],
];
const LEVELS = new Set(["L0", "L1", "L2"]);
const DELEGATION = new Set(["none", "readers", "readers+writers"]);
const STATUS = new Set(["pending", "running", "done", "failed", "blocked", "skipped"]);
const GATES = ["plan", "protection", "evidence", "second-opinion", "report"];

const problems = [];
const warnings = [];
const fail = (msg) => problems.push(msg);

const arg = process.argv[2];
if (!arg) {
  console.error("usage: node scripts/check-run.mjs runs/<id> | --check");
  process.exit(2);
}
if (arg === "--check") {
  runFixtures();
  process.exit(problems.length ? 1 : 0);
}
if (JOB_TYPES === null) fail("scripts/job-types.json is missing or unreadable");

const runDir = resolve(arg);
const runId = basename(runDir);
const root = basename(dirname(runDir)) === "runs" ? dirname(dirname(runDir)) : dirname(runDir);

const briefPath = join(runDir, "BRIEF.md");
const recordPath = join(runDir, "RUN.md");
const reportPath = join(runDir, "REPORT.md");

if (!existsSync(briefPath)) fail(`${runId}: BRIEF.md is missing`);
if (!existsSync(recordPath) && !existsSync(join(runDir, "ANSWER.md"))) fail(`${runId}: RUN.md is missing`);
if (problems.length) {
  console.error(`check-run: ${problems.length} problem(s)`);
  for (const p of problems) console.error("  " + p);
  process.exit(1);
}

const brief = readFileSync(briefPath, "utf8");
const record = existsSync(recordPath) ? readFileSync(recordPath, "utf8") : "";

function field(text, label) {
  const line = text
    .split(/\r?\n/)
    .find((l) => l.trim().toLowerCase().startsWith(label.toLowerCase() + ":"));
  return line ? line.slice(line.indexOf(":") + 1).trim() : undefined;
}

function filled(v) {
  return v !== undefined && v !== "" && !/^<.*>$/.test(v);
}

// Answer path: ANSWER.md instead of RUN.md slices (Kind: answer runs).
if (!existsSync(recordPath) && existsSync(join(runDir, "ANSWER.md"))) {
  const answer = readFileSync(join(runDir, "ANSWER.md"), "utf8");
  if (!filled(field(brief, "Goal"))) fail(`BRIEF.md: "Goal" is missing or empty`);
  if (!/answer/i.test(field(brief, "Kind") || "")) fail(`BRIEF.md: "Kind" must name answer for an ANSWER.md run`);
  if (!/[\w./-]+\.[a-z]{1,5}:\d+|https?:\/\/\S+/.test(answer)) fail("ANSWER.md: no evidence citation (path:line or URL) found");
  if (answer.trim().length < 40) fail("ANSWER.md: answer text is missing or too short");
  for (const [label, re] of SECRET_PATTERNS) {
    if (re.test(brief) || re.test(answer)) fail(`secret scan: ${label} pattern in answer run`);
  }
  if (problems.length) {
    console.error(`check-run: ${problems.length} problem(s) in ${runId}`);
    for (const p of problems) console.error("  " + p);
    process.exit(1);
  }
  console.log(`check-run: ok - answer run, ${answer.length} chars, citations present`);
  process.exit(0);
}

for (const label of ["Goal", "Type", "Deliverable", "Exit test", "Level", "Delegation"]) {
  if (!filled(field(brief, label))) fail(`BRIEF.md: "${label}" is missing or empty`);
}

const type = field(brief, "Type");
if (filled(type) && !TYPES.has(type.toLowerCase())) {
  warnings.push(`BRIEF.md: Type "${type}" is not in job-types.json; treated as composed`);
}
const started = (field(record, "Started") || "").match(/\d{4}-\d{2}-\d{2}/)?.[0] || "";
const v2 = !started || started >= V2_FROM;
const tier = field(brief, "Tier");
const budget = field(brief, "Budget");
if (v2) {
  if (!filled(tier) || !/^T[123]\b/.test(tier)) fail(`BRIEF.md: "Tier" must be T1, T2 or T3 (got "${tier || "missing"}")`);
  if (!filled(budget)) fail(`BRIEF.md: "Budget" is missing or empty`);
} else {
  if (!filled(tier) || !filled(budget)) warnings.push("legacy run (started before 2026-12-10): Tier/Budget not required");
}

// Secret scan: brief, record, report and trace lines. Names the pattern and
// file only, never the matched text.
{
  const files = [
    ["BRIEF.md", brief],
    ["RUN.md", record],
  ];
  if (existsSync(reportPath)) files.push(["REPORT.md", readFileSync(reportPath, "utf8")]);
  const traceDir = join(runDir, "trace");
  if (existsSync(traceDir)) {
    for (const f of readdirSync(traceDir).filter((x) => x.endsWith(".jsonl"))) {
      files.push([`trace/${f}`, readFileSync(join(traceDir, f), "utf8")]);
    }
  }
  for (const [name, text] of files) {
    for (const [label, re] of SECRET_PATTERNS) {
      if (re.test(text)) fail(`secret scan: ${label} pattern in ${name}`);
    }
  }
}
const level = field(brief, "Level");
if (filled(level) && !LEVELS.has(level)) fail(`BRIEF.md: Level "${level}" must be L0, L1 or L2`);
const delegation = field(brief, "Delegation");
if (filled(delegation) && !DELEGATION.has(delegation)) {
  fail(`BRIEF.md: Delegation "${delegation}" must be none, readers or readers+writers`);
}

const rows = record
  .split(/\r?\n/)
  .filter((l) => l.trim().startsWith("|"))
  .map((l) =>
    l
      .trim()
      .replace(/^\|/, "")
      .replace(/\|$/, "")
      .split("|")
      .map((c) => c.trim())
  );

const slices = rows.filter((r) => r.length === 8 && /^\d+$/.test(r[0]));
if (!slices.length) fail("RUN.md: no slice rows");

const gateRows = new Map();
for (const r of rows) {
  if (r.length === 3 && GATES.includes(r[0].toLowerCase())) {
    gateRows.set(r[0].toLowerCase(), { result: r[1].toLowerCase(), evidence: r[2] });
  }
}
for (const gate of GATES) if (!gateRows.has(gate)) fail(`RUN.md: gate row "${gate}" is missing`);

const hasEvidence = (v) => v !== undefined && v !== "" && v !== "-" && !/^<.*>$/.test(v);
const splitPaths = (v) =>
  (v || "")
    .replace(/`/g, "")
    .split(",")
    .map((s) => s.trim())
    .filter(Boolean);
const norm = (p) => p.replace(/^\.\//, "").replace(/\/+$/, "").trim();
const overlap = (a, b) => a === b || a.startsWith(b + "/") || b.startsWith(a + "/");

let writerCount = 0;
for (const r of slices) {
  const [, group, role, slice, files, , status, evidence] = r;
  const where = `slice ${r[0]}${slice && slice !== "-" ? ` (${slice})` : ""}`;
  const st = status.toLowerCase();
  if (!STATUS.has(st)) fail(`RUN.md: ${where} has status "${status}"`);
  if (st === "done" && !hasEvidence(evidence)) fail(`RUN.md: ${where} is done without evidence`);
  if ((st === "failed" || st === "blocked") && !hasEvidence(evidence)) {
    fail(`RUN.md: ${where} is ${st} without a reason`);
  }
  if (role.toLowerCase() === "writer") {
    writerCount++;
    if (!hasEvidence(files)) fail(`RUN.md: ${where} is a writer with no files`);
  }
  void group;
}

const byGroup = new Map();
for (const r of slices) {
  if (r[2].toLowerCase() !== "writer") continue;
  const group = r[1] || "(none)";
  if (!byGroup.has(group)) byGroup.set(group, []);
  for (const f of splitPaths(r[4])) byGroup.get(group).push({ path: norm(f), slice: r[0] });
}
for (const [group, list] of byGroup) {
  for (let i = 0; i < list.length; i++) {
    for (let j = i + 1; j < list.length; j++) {
      if (list[i].slice === list[j].slice) continue;
      if (overlap(list[i].path, list[j].path)) {
        fail(
          `RUN.md: group ${group} has two writers on ${list[i].path} and ${list[j].path}; merge them or serialize`
        );
      }
    }
  }
}

const adoptionPath = join(root, "knowledge", "adoption.md");
if (existsSync(adoptionPath)) {
  const protectedLine = field(readFileSync(adoptionPath, "utf8"), "Protected");
  const protectedPaths =
    protectedLine && protectedLine.toLowerCase() !== "none" ? splitPaths(protectedLine) : [];
  for (const r of slices) {
    if (r[2].toLowerCase() !== "writer") continue;
    for (const f of splitPaths(r[4])) {
      const p = norm(f);
      const hit = protectedPaths.find((x) => overlap(p, norm(x)));
      if (hit) fail(`RUN.md: slice ${r[0]} writes protected path ${p} (${hit})`);
    }
  }
}

const reportText = existsSync(reportPath) ? readFileSync(reportPath, "utf8") : null;
// Outcome from the report Slices line: "<done>/<total> -> done|failed|blocked".
const reportOutcome = reportText?.match(/Slices:.*->\s*(done|failed|blocked|candidate)\b/i)?.[1]?.toLowerCase() || null;
const reportBlocked = reportOutcome === "blocked" || reportOutcome === "failed" || reportOutcome === "candidate";

if (reportText !== null) {
  for (const gate of GATES) {
    const row = gateRows.get(gate);
    if (!row) continue;
    // A blocked/failed report is a valid end state: gates may be fail or
    // pending. A done (or unparseable) report still needs every gate pass.
    if (!reportBlocked && row.result !== "pass") fail(`RUN.md: gate "${gate}" is ${row.result || "unset"} but REPORT.md exists`);
    if (row.result === "pass" && !hasEvidence(row.evidence)) {
      fail(`RUN.md: gate "${gate}" passes with no evidence`);
    }
  }
  // Evidence gate (v2 runs): a pass needs a stored exit result, in the form
  // "cmd -> exit:N evidence/<file>" or a trace reference.
  if (v2) {
    const ev = gateRows.get("evidence");
    if (ev?.result === "pass") {
      const okFormat = /exit[:=\s]*-?\d+/i.test(ev.evidence) || /evidence\/[\w./-]+/.test(ev.evidence) || /[\w./-]+\.jsonl/.test(ev.evidence);
      if (!okFormat) fail(`RUN.md: evidence gate pass needs a stored exit result ("cmd -> exit:N evidence/<file>")`);
    }
  }
  const opinion = gateRows.get("second-opinion");
  if (opinion && opinion.result === "pass") {
    const ev = opinion.evidence;
    const author = ev.match(/author:\s*([^,;|]+)/i)?.[1]?.trim();
    const reviewer = ev.match(/reviewer:\s*([^,;|]+)/i)?.[1]?.trim();
    const verdict = ev.match(/verdict:\s*(ship with notes|ship|block)/i)?.[1]?.toLowerCase();
    if (!author || !reviewer) fail("RUN.md: second-opinion evidence needs author and reviewer");
    else if (author.toLowerCase() === reviewer.toLowerCase()) fail("RUN.md: reviewer is the author");
    if (!verdict) fail("RUN.md: second-opinion evidence needs verdict: ship, ship with notes or block");
    if (verdict === "block" && !reportBlocked) fail("RUN.md: second-opinion verdict is block");
  }
}

if (problems.length) {
  console.error(`check-run: ${problems.length} problem(s) in ${runId}`);
  for (const p of problems) console.error("  " + p);
  process.exit(1);
}

const passed = [...gateRows.values()].filter((r) => r.result === "pass").length;
console.log(
  `check-run: ok - ${slices.length} slice(s), ${writerCount} writer(s), ${passed}/${GATES.length} gate(s) pass` +
    (warnings.length ? `; note: ${warnings.join("; ")}` : "")
);

// --- --check fixtures -------------------------------------------------------
// Temp runs only. Each case spawns this script as a child on a fixture run
// folder and asserts the exit code and one output fragment.
function runFixtures() {
  const self = fileURLToPath(import.meta.url);
  const root = mkdtempSync(join(tmpdir(), "check-run-fixture-"));
  const check = (label, cond) => {
    if (!cond) {
      console.error(`check-run --check: FAIL ${label}`);
      problems.push(label);
    }
  };
  const writeRun = (name, { brief, record, report = null }) => {
    const dir = join(root, "runs", name);
    mkdirSync(dir, { recursive: true });
    writeFileSync(join(dir, "BRIEF.md"), brief);
    writeFileSync(join(dir, "RUN.md"), record);
    if (report !== null) writeFileSync(join(dir, "REPORT.md"), report);
    return dir;
  };
  const run = (dir) => {
    const r = spawnSync(process.execPath, [self, dir], { encoding: "utf8" });
    return { code: r.status, out: (r.stdout || "") + (r.stderr || "") };
  };
  const brief = (o = {}) =>
    ["# Brief: fix", "", "Goal: fixture run", `Type: ${o.type || "feature"}`,
     "Deliverable: scripts/x.mjs", "Exit test: node scripts/x.mjs --check",
     "Level: L1", "Delegation: none",
     ...(o.tier === null ? [] : [`Tier: ${o.tier || "T2 standard"}`]),
     ...(o.budget === null ? [] : [`Budget: ${o.budget || "40 tool calls"}`]), ""].join("\n");
  const gates = (o = {}) => {
    const row = (g, r, e) => `| ${g} | ${r} | ${e} |`;
    return [
      "## Gates", "", "| Gate | Result | Evidence |", "| --- | --- | --- |",
      row("plan", o.plan || "pass", "brief has exit test"),
      row("protection", "pass", "no protected path"),
      row("evidence", o.evidenceResult || "pass", o.evidence || "node scripts/x.mjs --check -> exit:0 evidence/verify.txt"),
      row("second-opinion", o.opinionResult || "pass", o.opinion || "author: a, reviewer: b, verdict: ship"),
      row("report", o.reportResult || "pass", "REPORT.md written"),
      "",
    ].join("\n");
  };
  const record = (o = {}) =>
    [`# Run fix`, "", `Started: ${o.started || "2026-12-11 09:00"}`, "Level: L1", "",
     "## Slices", "", "| # | Group | Role | Slice | Files | Check | Status | Evidence |",
     "| --- | --- | --- | --- | --- | --- | --- | --- |",
     `| 1 | G1 | writer | build | scripts/x.mjs | node scripts/x.mjs --check | ${o.sliceStatus || "done"} | ${o.sliceEvidence || "exit:0 evidence/build.txt"} |`,
     "", gates(o), ""].join("\n");
  const report = (outcome) => `# Report: fix\n\nSlices: 1/1 -> ${outcome}\n`;

  try {
    // a. valid v2 done run passes
    let r = run(writeRun("a-done", { brief: brief(), record: record(), report: report("done") }));
    check("a: valid done run passes", r.code === 0 && r.out.includes("ok -"));

    // b. blocked report with a fail gate and block verdict is a valid end state
    r = run(writeRun("b-blocked", {
      brief: brief(), report: report("blocked"),
      record: record({ evidenceResult: "fail", evidence: "exit:1 evidence/verify.txt", opinionResult: "fail", opinion: "author: a, reviewer: b, verdict: block", sliceStatus: "blocked", sliceEvidence: "gate failed 3 times" }),
    }));
    check("b: blocked report accepted", r.code === 0 && r.out.includes("ok -"));

    // b2. same shape but outcome done must fail
    r = run(writeRun("b2-done-fail", {
      brief: brief(), report: report("done"),
      record: record({ evidenceResult: "fail", evidence: "exit:1 evidence/verify.txt" }),
    }));
    check("b2: done report with fail gate rejected", r.code === 1 && r.out.includes("evidence"));

    // c. v2 run without Tier fails
    r = run(writeRun("c-no-tier", { brief: brief({ tier: null }), record: record(), report: report("done") }));
    check("c: missing Tier rejected", r.code === 1 && r.out.includes('"Tier"'));

    // d. unknown type falls back to composed, with a note
    r = run(writeRun("d-unknown-type", { brief: brief({ type: "data-pipeline" }), record: record(), report: report("done") }));
    check("d: unknown type treated as composed", r.code === 0 && r.out.includes("composed"));

    // e. evidence pass without a stored exit result fails (v2)
    r = run(writeRun("e-evidence-format", { brief: brief(), record: record({ evidence: "tests looked fine" }), report: report("done") }));
    check("e: evidence pass needs exit result", r.code === 1 && r.out.includes("stored exit result"));

    // f. secret pattern in RUN.md fails, and the secret never prints
    const fake = "sk-" + "A".repeat(24);
    r = run(writeRun("f-secret", { brief: brief(), record: record({ sliceEvidence: `exit:0 ${fake}` }), report: report("done") }));
    check("f: secret scan blocks and redacts", r.code === 1 && r.out.includes("secret scan") && !r.out.includes(fake));

    // g. legacy run (before 2026-12-10) without Tier/Budget passes with a note
    r = run(writeRun("g-legacy", {
      brief: brief({ tier: null, budget: null }),
      record: record({ started: "2026-12-07 09:00", evidence: "check-skills ok" }),
      report: report("done"),
    }));
    check("g: legacy run passes with note", r.code === 0 && r.out.includes("note:"));
  } finally {
    rmSync(root, { recursive: true, force: true });
  }
  if (!problems.length) console.log("check-run --check: ok - 8 fixture(s) pass");
}
