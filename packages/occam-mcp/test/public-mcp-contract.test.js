import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { existsSync, readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { OccamMcpClient } from "../lib/client.js";
import {
  assertPublicMcpContract,
  schemaFingerprint,
} from "../../../scripts/lib/public-mcp-contract.mjs";

const root = join(dirname(fileURLToPath(import.meta.url)), "..", "..", "..");
const fingerprintPath = join(root, "corpora", "public-mcp-schema-fingerprint.txt");

async function listToolsFor(profile) {
  if (!process.env.OCCAM_HOME) {
    process.env.OCCAM_HOME = root;
  }
  // Ignore opt-in tool flags inherited from the caller's shell.
  const optInsOff = Object.fromEntries(
    Object.keys(process.env).filter((name) => /^OCCAM_.+_MCP$/i.test(name)).map((name) => [name, "0"]),
  );
  const client = new OccamMcpClient({
    env: { ...optInsOff, OCCAM_HOME: root, OCCAM_BANNER: "0", OCCAM_PROFILE: profile },
    handshakeTimeoutMs: 20_000,
    requestTimeoutMs: 30_000,
  });

  try {
    await client.start();
    const listed = await client.listTools();
    return listed.tools || [];
  } finally {
    await client.stop();
  }
}

describe("public MCP contract via TypeScript client", () => {
  it("listTools matches RC1 schema + fingerprint corpus (tunnel launch binary)", async () => {
    if (!existsSync(fingerprintPath)) {
      assert.fail(`missing ${fingerprintPath}`);
    }

    // The fingerprint corpus covers the full catalog; the product default is reader.
    const tools = await listToolsFor("full");
    const check = assertPublicMcpContract(tools);
    assert.equal(check.ok, true, check.failures.join("; "));

    const fp = schemaFingerprint(tools);
    const expected = readFileSync(fingerprintPath, "utf8").trim();
    assert.equal(fp, expected, "TypeScript client tools/list fingerprint must match corpus");
  });

  it("reader profile lists only the reader tools", async () => {
    const tools = await listToolsFor("reader");
    assert.deepEqual(tools.map((tool) => tool.name).sort(), [
      "occam",
      "occam_client_capabilities",
      "occam_crawl",
      "occam_digest",
      "occam_map",
      "occam_search",
    ]);
  });
});
