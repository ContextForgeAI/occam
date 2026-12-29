import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { existsSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { createAgentClient } from "../dist/client.js";
import { research } from "../dist/research.js";

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), "..", "..", "..");
const hostCandidates = [
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "Release", "net10.0", "win-x64", "publish", "OccamMcp.Core.exe"),
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "gate", "Release", "net10.0", "OccamMcp.Core.exe"),
  join(repoRoot, "src", "FFOccamMcp.Core", "bin", "Debug", "net10.0", "OccamMcp.Core.exe"),
];
const host = hostCandidates.find((path) => existsSync(path));

async function withClient(env, fn) {
  const client = await createAgentClient({
    binaryPath: host,
    env: {
      ...process.env,
      OCCAM_HOME: repoRoot,
      OCCAM_BANNER: "0",
      ...env,
    },
    handshakeTimeoutMs: 15_000,
    requestTimeoutMs: 15_000,
    shutdownTimeoutMs: 5_000,
  });
  try {
    return await fn(client);
  } finally {
    await client.stop();
  }
}

describe("live MCP profiles", { skip: !host }, () => {
  it("widens reader to researcher for probe and transcode", async () => {
    await withClient({ OCCAM_PROFILE: "reader" }, async (client) => {
      const before = await client.listTools();
      assert.equal(before.tools.some((tool) => tool.name === "occam_probe"), false);
      await client.ensureTools(["occam_probe", "occam_transcode"], "researcher");
      const after = await client.listTools();
      assert.equal(after.tools.some((tool) => tool.name === "occam_probe"), true);
      assert.equal(after.tools.some((tool) => tool.name === "occam_transcode"), true);
    });
  });

  it("keeps researcher tools without widening to playbook resolve", async () => {
    await withClient({ OCCAM_PROFILE: "researcher" }, async (client) => {
      await client.ensureTools(["occam_probe", "occam_transcode"], "researcher");
      const listed = await client.listTools();
      assert.equal(listed.tools.some((tool) => tool.name === "occam_probe"), true);
      assert.equal(listed.tools.some((tool) => tool.name === "occam_playbook_resolve"), false);
    });
  });

  it("exposes playbook resolve on full", async () => {
    await withClient({ OCCAM_PROFILE: "full" }, async (client) => {
      await client.ensureTools(["occam_playbook_resolve", "occam_extract_knowledge"], "full");
      const listed = await client.listTools();
      assert.equal(listed.tools.some((tool) => tool.name === "occam_playbook_resolve"), true);
    });
  });

  it("names missing tools when OCCAM_PROFILE_LOCK=1", async () => {
    await withClient({ OCCAM_PROFILE: "reader", OCCAM_PROFILE_LOCK: "1" }, async (client) => {
      await assert.rejects(
        () => client.ensureTools(["occam_probe", "occam_transcode"], "researcher"),
        /occam_probe, occam_transcode.*OCCAM_PROFILE_LOCK/,
      );
      const listed = await client.listTools();
      assert.equal(listed.tools.some((tool) => tool.name === "occam_probe"), false);
    });
  });

  it("finishes research with a warning on a locked researcher profile", async () => {
    await withClient({ OCCAM_PROFILE: "researcher", OCCAM_PROFILE_LOCK: "1" }, async (client) => {
      // Real tool list and lock; stubbed fetches keep the test offline.
      client.probe = async () => ({ ok: true });
      client.digest = async () => ({
        ok: true,
        combined: "# kept",
        items: [{ url: "https://example.com/", ok: true }],
      });
      const result = await research({ urls: "https://example.com/" }, client);
      assert.equal(result.ok, true, result.error);
      assert.equal(result.combinedMarkdown, "# kept");
      assert.equal(result.warnings.length, 1);
      assert.match(result.warnings[0], /occam_playbook_resolve.*OCCAM_PROFILE_LOCK/);
    });
  });
});
