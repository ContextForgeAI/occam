import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { stripTypeScriptTypes } from "node:module";

async function load(name, stub) {
  const ts = readFileSync(new URL(`../src/${name}.ts`, import.meta.url), "utf8");
  const js = stripTypeScriptTypes(ts).replace(/import\s*\{[^}]+\}\s*from\s*"[^"]+";/, stub);
  return import(`data:text/javascript;base64,${Buffer.from(js).toString("base64")}`);
}

describe("agent sdk option contract", () => {
  it("keeps explicit transcodeForContext options", async () => {
    const t = await load(
      "transcode",
      "const createAgentClient=async()=>({transcode:async x=>x,stop:async()=>{}})",
    );
    const context = await t.transcodeForContext("https://example.com", 2000, {
      contentSelectors: "article",
      fitMarkdown: false,
      playbookPolicy: "off",
    });
    assert.equal(context.fit_markdown, false);
    assert.equal(context.playbook_policy, "off");
    assert.equal(context.content_selectors, "article");
  });

  it("keeps explicit http policy over a browser recommendation", async () => {
    const c = await load(
      "client",
      "class BaseClient{}; const MCP_PROTOCOL_VERSION=0,MCP_PROTOCOL_VERSIONS=[],baseCreateClient=null;",
    );
    const obj = Object.create(c.OccamAgentClient.prototype);
    obj.probe = async () => ({ ok: true, recommendation: { backend: "browser" } });
    obj.transcode = async (x) => x;
    const result = await obj.probeAndTranscode("https://example.com", { backend_policy: "http" });
    assert.equal(result.transcode.backend_policy, "http");
  });

  it("declares focus_window and omitted on TranscodeResult", () => {
    const source = readFileSync(new URL("../src/transcode.ts", import.meta.url), "utf8");
    assert.match(source, /focus_window/);
    assert.match(source, /omitted\?:/);
  });
});
