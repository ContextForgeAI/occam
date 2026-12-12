// Idle recycle: after idle with RSS above 256 MiB the daemon exits, the next
// process starts near the idle baseline, and the next fixture extract succeeds.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import http from "node:http";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { startMemorySoakFixtureServer } from "./memory-soak-fixture-server.mjs";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const daemonScript = join(scriptDir, "..", "http-daemon.mjs");
const IDLE_RSS_BYTES = 256 * 1024 * 1024;

function findFreePort() {
  return new Promise((resolve, reject) => {
    const server = http.createServer();
    server.listen(0, "127.0.0.1", () => {
      const port = server.address().port;
      server.close(() => resolve(port));
    });
    server.on("error", reject);
  });
}

async function waitForDaemon(port, timeoutMs = 10_000) {
  const deadline = Date.now() + timeoutMs;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/health`);
      if (res.ok) return res.json();
    } catch {
      // retry
    }
    await new Promise((resolve) => setTimeout(resolve, 40));
  }
  throw new Error(`http-daemon did not become healthy on port ${port}`);
}

function spawnDaemon(port) {
  return spawn(process.execPath, [daemonScript, `--port=${port}`], {
    env: {
      ...process.env,
      OCCAM_ALLOW_PRIVATE_URLS: "1",
      OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS: "500",
      OCCAM_HTTP_DAEMON_RSS_MB: "4096",
      // Short idle window so the gate does not wait the production 120 s.
      OCCAM_HTTP_DAEMON_IDLE_TTL_MS: "800",
    },
    stdio: ["ignore", "ignore", "pipe"],
  });
}

async function extract(port, url) {
  const res = await fetch(`http://127.0.0.1:${port}/extract`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ url }),
  });
  return res.json();
}

const fixture = await startMemorySoakFixtureServer();
const daemonPort = await findFreePort();
let daemonProc = spawnDaemon(daemonPort);
const exited = () => new Promise((resolve) => {
  if (daemonProc.exitCode !== null) {
    resolve(daemonProc.exitCode);
    return;
  }
  daemonProc.on("exit", (code) => resolve(code));
});

try {
  const idle = await waitForDaemon(daemonPort);
  const baseline = idle.rss;
  assert.equal(typeof baseline, "number");

  const heavy = fixture.urlFor("/rfc");
  let rss = baseline;
  for (let i = 0; i < 40 && rss <= IDLE_RSS_BYTES; i++) {
    const body = await extract(daemonPort, heavy);
    assert.equal(body.ok, true, `warmup extract failed: ${body.failure ?? ""}`);
    const health = await fetch(`http://127.0.0.1:${daemonPort}/health`).then((r) => r.json());
    rss = health.rss;
  }
  assert.ok(rss > IDLE_RSS_BYTES, `RSS did not exceed 256 MiB before idle recycle: ${rss}`);

  const code = await Promise.race([
    exited(),
    new Promise((_, reject) => setTimeout(() => reject(new Error(`daemon stayed alive after idle recycle; rss=${rss}`)), 8000)),
  ]);
  assert.equal(code, 0, `idle recycle exit code ${code}`);

  daemonProc = spawnDaemon(daemonPort);
  const restarted = await waitForDaemon(daemonPort);
  assert.ok(
    restarted.rss < IDLE_RSS_BYTES,
    `respawn RSS ${restarted.rss} did not return below 256 MiB`,
  );
  assert.ok(
    restarted.rss <= baseline + 80 * 1024 * 1024,
    `respawn RSS ${restarted.rss} is not near idle baseline ${baseline}`,
  );

  const next = await extract(daemonPort, fixture.urlFor("/mdn"));
  assert.equal(next.ok, true, `next call after idle recycle failed: ${next.failure ?? ""}`);
  console.log("http-daemon-idle-recycle.selftest: OK");
} finally {
  if (daemonProc.exitCode === null) daemonProc.kill();
  fixture.server.close();
}
