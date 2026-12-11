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
  <head><title>Overlay Isolation Fixture</title></head>
  <body>
    <aside id="sec-a"><h2>Alpha Section</h2><p>Alpha unique token ALPHA-9911 with enough prose to pass the main content length threshold cleanly. This paragraph intentionally exceeds two hundred characters so strict overlay selection validates isolation across consecutive requests to the long-lived HTTP daemon.</p></aside>
    <aside id="sec-b"><h2>Beta Section</h2><p>Beta unique token BETA-7722 with enough prose to pass the main content length threshold cleanly. This paragraph intentionally exceeds two hundred characters so strict overlay selection proves the second request never inherits the first request's overlay.</p></aside>
    <article id="sec-default"><h1>Default Article</h1><p>Default unique token DEFAULT-3344 is the main readable body of the page when no overlay selector is active. Adding several detailed paragraphs so Readability unambiguously selects this main article rather than either sidebar aside element.</p><p>Second paragraph of the default article body explaining that per-request AsyncLocalStorage isolation ensures neither the first overlay nor the second overlay leaks into subsequent un-overlaid requests handled by the same long-lived worker process.</p></article>
  </body>
</html>`;
    const server = http.createServer((_req, res) => {
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      res.end(html);
    });
    server.listen(0, "127.0.0.1", () => {
      const addr = server.address();
      resolve({ server, port: addr.port });
    });
  });
}

function findFreePort() {
  return new Promise((resolve, reject) => {
    const s = http.createServer();
    s.listen(0, "127.0.0.1", () => {
      const port = s.address().port;
      s.close(() => resolve(port));
    });
    s.on("error", reject);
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
    await new Promise((r) => setTimeout(r, 80));
  }
  throw new Error(`http-daemon did not become healthy on port ${port}`);
}

async function postExtract(daemonPort, body) {
  const res = await fetch(`http://127.0.0.1:${daemonPort}/extract`, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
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
  },
  stdio: ["ignore", "ignore", "pipe"],
});

try {
  await waitForDaemon(daemonPort);
  const targetUrl = `http://127.0.0.1:${fixturePort}/page`;

  const overlayA = JSON.stringify({
    id: "test-overlay-a",
    hosts: ["127.0.0.1"],
    extract: { contentSelectors: ["#sec-a"] },
  });
  const overlayB = JSON.stringify({
    id: "test-overlay-b",
    hosts: ["127.0.0.1"],
    extract: { contentSelectors: ["#sec-b"] },
  });

  // 1. First request with overlay A (strict)
  const resA = await postExtract(daemonPort, {
    url: targetUrl,
    playbook_overlay_json: overlayA,
    playbook_overlay_strict: true,
  });
  assert.equal(resA.ok, true, "overlay A ok");
  assert.equal(resA.overlay_applied, true, "overlay A applied");
  assert.match(resA.markdown, /ALPHA-9911/, "overlay A selects #sec-a");
  assert.doesNotMatch(resA.markdown, /BETA-7722/, "overlay A excludes #sec-b");

  // 2. Second request back-to-back with overlay B (strict) — must not see A
  const resB = await postExtract(daemonPort, {
    url: targetUrl,
    playbook_overlay_json: overlayB,
    playbook_overlay_strict: true,
  });
  assert.equal(resB.ok, true, "overlay B ok");
  assert.equal(resB.overlay_applied, true, "overlay B applied");
  assert.match(resB.markdown, /BETA-7722/, "overlay B selects #sec-b");
  assert.doesNotMatch(resB.markdown, /ALPHA-9911/, "overlay B excludes #sec-a");

  // 3. Third request WITHOUT overlay — must not leak overlay A or B
  const resNone = await postExtract(daemonPort, { url: targetUrl });
  assert.equal(resNone.ok, true, "no-overlay request ok");
  assert.equal(resNone.overlay_applied, false, "no-overlay must not report overlay_applied");
  assert.match(resNone.markdown, /DEFAULT-3344/, "no-overlay extracts default article");
  assert.doesNotMatch(resNone.markdown, /ALPHA-9911/, "no-overlay does not leak overlay A");
  assert.doesNotMatch(resNone.markdown, /BETA-7722/, "no-overlay does not leak overlay B");

  console.log("http-daemon-overlay.selftest: OK");
} finally {
  daemonProc.kill();
  fixtureServer.close();
}
