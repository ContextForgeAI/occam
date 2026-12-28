import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { createServer } from "node:http";
import { existsSync, mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { createAgentClient } from "../dist/client.js";

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), "..", "..", "..");
const hostCandidates = [
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "gate", "Release", "net10.0", "OccamMcp.Core.exe"),
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "Debug", "net10.0", "OccamMcp.Core.exe"),
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "Release", "net10.0", "OccamMcp.Core.exe"),
];
const host = hostCandidates.find((path) => existsSync(path));
const marker = "SessionProfileLabMarkerKeep";

function listen(server) {
  return new Promise((resolve, reject) => {
    server.listen(0, "127.0.0.1", () => resolve(server.address()));
    server.on("error", reject);
  });
}

describe("live session_profile on probe and transcode", { skip: !host }, () => {
  it("uses the same session profile for probe and transcode on a cookie wall", async () => {
    const sessionsRoot = mkdtempSync(join(tmpdir(), "occam-sdk-session-"));
    writeFileSync(join(sessionsRoot, "lab.json"), JSON.stringify({ Cookie: "lab=ok" }));

    const server = createServer((req, res) => {
      const cookie = req.headers.cookie ?? "";
      if (!cookie.includes("lab=ok")) {
        res.writeHead(401, { "content-type": "text/html; charset=utf-8" });
        res.end("<html><body><h1>Sign in</h1><p>Please log in to continue.</p></body></html>");
        return;
      }
      res.writeHead(200, { "content-type": "text/html; charset=utf-8" });
      res.end(`<!doctype html><html><body><article>
        <h1>Authorized notes</h1>
        <p>${marker} is visible only after the session cookie is sent.</p>
        <p>This paragraph is long enough to count as a real article body for extraction.</p>
        <p>Probe and transcode both need the same session profile on this cookie wall.</p>
      </article></body></html>`);
    });

    const address = await listen(server);
    const url = `http://127.0.0.1:${address.port}/notes`;
    const client = await createAgentClient({
      binaryPath: host,
      env: {
        ...process.env,
        OCCAM_HOME: repoRoot,
        OCCAM_BANNER: "0",
        OCCAM_PROFILE: "full",
        OCCAM_ALLOW_PRIVATE_URLS: "1",
        OCCAM_SESSIONS_ROOT: sessionsRoot,
      },
      handshakeTimeoutMs: 15_000,
      requestTimeoutMs: 30_000,
      shutdownTimeoutMs: 5_000,
    });

    try {
      let blocked;
      try {
        blocked = await client.probeAndTranscode(url, { backend_policy: "http" });
      } catch (error) {
        blocked = { ok: false, error: error instanceof Error ? error.message : String(error) };
      }
      assert.equal(blocked.ok, false);

      const allowed = await client.probeAndTranscode(url, {
        backend_policy: "http",
        session_profile: "lab",
      });
      assert.equal(allowed.ok, true, allowed.error || JSON.stringify(allowed.probe));
      assert.match(allowed.transcode?.markdown ?? "", new RegExp(marker));
    } finally {
      await client.stop();
      server.close();
      rmSync(sessionsRoot, { recursive: true, force: true });
    }
  });
});
