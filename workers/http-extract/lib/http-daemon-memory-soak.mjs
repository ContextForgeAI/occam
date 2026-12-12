// Daemon memory soak against the local fixture server. No live hosts.
// Usage: node workers/http-extract/lib/http-daemon-memory-soak.mjs [count] [--expose-gc]
import { spawn } from "node:child_process";
import { mkdirSync, writeFileSync } from "node:fs";
import { dirname, join, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { MEMORY_SOAK_PATHS, startMemorySoakFixtureServer } from "./memory-soak-fixture-server.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const root = resolve(here, "..", "..", "..");
const count = Number(process.argv[2] ?? 300);
const exposeGc = process.argv.includes("--expose-gc");
const extracts = Number.isFinite(count) && count > 0 ? Math.floor(count) : 300;

function findFreePort() {
  return import("node:http").then(({ default: http }) => new Promise((resolvePort, reject) => {
    const server = http.createServer();
    server.listen(0, "127.0.0.1", () => {
      const port = server.address().port;
      server.close(() => resolvePort(port));
    });
    server.on("error", reject);
  }));
}

async function waitHealth(port) {
  const deadline = Date.now() + 15_000;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/health`);
      if (res.ok) return;
    } catch {
      // retry
    }
    await new Promise((r) => setTimeout(r, 50));
  }
  throw new Error("daemon health timeout");
}

const fixture = await startMemorySoakFixtureServer();
const daemonPort = await findFreePort();
let daemon = null;
let restarts = 0;

function startDaemon() {
  const args = [];
  if (exposeGc) args.push("--expose-gc");
  args.push("--max-old-space-size=512", join(root, "workers", "http-extract", "http-daemon.mjs"), `--port=${daemonPort}`);
  daemon = spawn(process.execPath, args, {
    cwd: root,
    env: {
      ...process.env,
      OCCAM_ALLOW_PRIVATE_URLS: "1",
      OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS: process.env.OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS ?? "50",
      OCCAM_HTTP_DAEMON_RSS_MB: process.env.OCCAM_HTTP_DAEMON_RSS_MB ?? "768",
    },
    stdio: ["ignore", "ignore", "pipe"],
    windowsHide: true,
  });
}

async function ensureDaemon() {
  try {
    const res = await fetch(`http://127.0.0.1:${daemonPort}/health`);
    if (res.ok) return;
  } catch {
    // respawn below
  }
  if (daemon && daemon.exitCode === null) {
    daemon.kill();
    await new Promise((r) => setTimeout(r, 50));
  }
  restarts += 1;
  startDaemon();
  await waitHealth(daemonPort);
}

async function sample(n) {
  const q = exposeGc ? "?gc=1" : "";
  const res = await fetch(`http://127.0.0.1:${daemonPort}/health${q}`);
  const body = await res.json();
  return { n, rss: body.rss ?? null, heapUsed: body.heapUsed ?? null, restarts };
}

async function extract(i) {
  await ensureDaemon();
  const path = MEMORY_SOAK_PATHS[i % MEMORY_SOAK_PATHS.length];
  const url = fixture.urlFor(path);
  if (!url.startsWith("http://127.0.0.1:")) {
    throw new Error(`soak URL must stay on the local fixture server: ${url}`);
  }
  const res = await fetch(`http://127.0.0.1:${daemonPort}/extract`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ url }),
  });
  const body = await res.json();
  return { ok: body.ok === true, failure: body.failure ?? null };
}

const curve = [];
let okCount = 0;
let failCount = 0;
let errors = 0;
const failures = [];
try {
  startDaemon();
  restarts = 1;
  await waitHealth(daemonPort);
  curve.push(await sample(0));
  for (let i = 1; i <= extracts; i++) {
    try {
      const result = await extract(i);
      if (result.ok) okCount += 1;
      else {
        failCount += 1;
        failures.push({ i, failure: result.failure });
      }
    } catch (error) {
      errors += 1;
      failures.push({ i, error: String(error) });
    }
    if (i % 25 === 0 || i === extracts) {
      await ensureDaemon();
      const row = await sample(i);
      curve.push(row);
      console.log(`soak gc=${exposeGc ? 1 : 0} n=${i} rss=${row.rss} heapUsed=${row.heapUsed} ok=${okCount} fail=${failCount} err=${errors}`);
    }
  }
} finally {
  if (daemon && daemon.exitCode === null) daemon.kill();
  fixture.server.close();
}

const outDir = join(root, "artifacts", "perf", "b5-memory");
mkdirSync(outDir, { recursive: true });
const file = join(outDir, `fixture-${exposeGc ? "gc" : "nogc"}.json`);
writeFileSync(file, JSON.stringify({
  live: false,
  fixture: true,
  paths: MEMORY_SOAK_PATHS,
  extracts,
  okCount,
  failCount,
  errors,
  restarts,
  failures,
  curve,
}, null, 2));
console.log(`wrote ${file}`);
if (errors > 0) process.exit(1);
