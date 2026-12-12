// Recycle must drain in-flight extracts. No accepted request may fail because the daemon recycles.
import assert from "node:assert/strict";
import http from "node:http";
import { spawn } from "node:child_process";
import { fileURLToPath } from "node:url";
import { dirname, join } from "node:path";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const daemonScript = join(scriptDir, "..", "http-daemon.mjs");

function startFixtureServer() {
  return new Promise((resolve) => {
    const html = `<!doctype html>
<html>
  <head><title>Recycle Fixture</title></head>
  <body>
    <article>
      <h1>Recycle Article</h1>
      <p>Recycle unique token RECYCLE-4410 with enough prose to pass the main content length threshold cleanly. This paragraph intentionally exceeds two hundred characters so extraction succeeds while concurrent requests are still in flight during daemon recycle.</p>
    </article>
  </body>
</html>`;
    const server = http.createServer((_req, res) => {
      setTimeout(() => {
        res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
        res.end(html);
      }, 180);
    });
    server.listen(0, "127.0.0.1", () => {
      resolve({ server, port: server.address().port });
    });
  });
}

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
      if (res.ok) {
        return;
      }
    } catch {
      // retry
    }
    await new Promise((resolve) => setTimeout(resolve, 50));
  }
  throw new Error(`http-daemon did not become healthy on port ${port}`);
}

async function postExtract(daemonPort, url) {
  const res = await fetch(`http://127.0.0.1:${daemonPort}/extract`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ url }),
  });
  assert.equal(res.status, 200);
  return res.json();
}

const { server: fixtureServer, port: fixturePort } = await startFixtureServer();
const daemonPort = await findFreePort();
const daemonProc = spawn(process.execPath, [daemonScript, `--port=${daemonPort}`], {
  env: {
    ...process.env,
    OCCAM_ALLOW_PRIVATE_URLS: "1",
    OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS: "4",
    OCCAM_HTTP_DAEMON_RSS_MB: "4096",
  },
  stdio: ["ignore", "ignore", "pipe"],
});

let stderr = "";
daemonProc.stderr.on("data", (chunk) => {
  stderr += chunk.toString("utf8");
});

const exited = new Promise((resolve) => {
  daemonProc.on("exit", (code) => resolve(code));
});

try {
  await waitForDaemon(daemonPort);
  const target = `http://127.0.0.1:${fixturePort}/article`;
  const results = await Promise.all([
    postExtract(daemonPort, target),
    postExtract(daemonPort, target),
    postExtract(daemonPort, target),
    postExtract(daemonPort, target),
  ]);
  const failures = results.filter((row) => row.ok !== true || !String(row.markdown ?? "").includes("RECYCLE-4410"));
  assert.equal(failures.length, 0, `recycle concurrent failures=${failures.length} stderr=${stderr}`);
  const code = await Promise.race([
    exited,
    new Promise((_, reject) => setTimeout(() => reject(new Error(`daemon did not exit after recycle; stderr=${stderr}`)), 5000)),
  ]);
  assert.equal(code, 0, `daemon exit code ${code}`);
  console.log("http-daemon-recycle.selftest: OK");
} finally {
  if (daemonProc.exitCode === null) {
    daemonProc.kill();
  }
  fixtureServer.close();
}
