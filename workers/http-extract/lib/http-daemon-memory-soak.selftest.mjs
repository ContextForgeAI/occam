// Regression: memory soak uses the local fixture server only, and extracts succeed.
import assert from "node:assert/strict";
import { spawn } from "node:child_process";
import http from "node:http";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { MEMORY_SOAK_PATHS, startMemorySoakFixtureServer } from "./memory-soak-fixture-server.mjs";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const daemonScript = join(scriptDir, "..", "http-daemon.mjs");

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

async function waitForDaemon(port) {
  const deadline = Date.now() + 10_000;
  while (Date.now() < deadline) {
    try {
      const res = await fetch(`http://127.0.0.1:${port}/health`);
      if (res.ok) return;
    } catch {
      // retry
    }
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
  throw new Error(`http-daemon did not become healthy on port ${port}`);
}

const fixture = await startMemorySoakFixtureServer();
const daemonPort = await findFreePort();
const daemonProc = spawn(process.execPath, [daemonScript, `--port=${daemonPort}`], {
  env: {
    ...process.env,
    OCCAM_ALLOW_PRIVATE_URLS: "1",
    OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS: "500",
    OCCAM_HTTP_DAEMON_RSS_MB: "4096",
    OCCAM_HTTP_DAEMON_IDLE_TTL_MS: "0",
  },
  stdio: ["ignore", "ignore", "pipe"],
});

try {
  await waitForDaemon(daemonPort);
  let ok = 0;
  for (let i = 0; i < 12; i++) {
    const path = MEMORY_SOAK_PATHS[i % MEMORY_SOAK_PATHS.length];
    const url = fixture.urlFor(path);
    assert.equal(url.startsWith("http://127.0.0.1:"), true);
    assert.equal(url.includes("wikipedia.org") || url.includes("example.com") || url.includes("rfc-editor"), false);
    const res = await fetch(`http://127.0.0.1:${daemonPort}/extract`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ url }),
    });
    const body = await res.json();
    assert.equal(body.ok, true, `fixture extract failed path=${path} failure=${body.failure ?? ""}`);
    ok += 1;
  }
  assert.equal(ok, 12);
  console.log("http-daemon-memory-soak.selftest: OK");
} finally {
  if (daemonProc.exitCode === null) daemonProc.kill();
  fixture.server.close();
}
