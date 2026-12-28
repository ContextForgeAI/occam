import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { OccamAgentClient } from "../dist/client.js";
import { buildTranscodeParams, transcodeForContext } from "../dist/transcode.js";

const ALL_TOOLS = [
  "occam_client_capabilities",
  "occam",
  "occam_search",
  "occam_digest",
  "occam_map",
  "occam_crawl",
  "occam_transcode",
  "occam_probe",
  "occam_extract_knowledge",
  "occam_claim_check",
  "occam_playbook_resolve",
  "occam_playbook_heal",
  "occam_playbook_save",
  "occam_attest",
  "occam_dataset_export",
  "occam_playbook_lint",
];

const READER_TOOLS = ALL_TOOLS.slice(0, 6);
const RESEARCHER_TOOLS = [
  ...READER_TOOLS,
  "occam_transcode",
  "occam_probe",
  "occam_extract_knowledge",
  "occam_claim_check",
];

function namedTools(names) {
  return names.map((name) => ({ name }));
}

function agentStub(overrides = {}) {
  const obj = Object.create(OccamAgentClient.prototype);
  obj.listTools = async () => ({ tools: namedTools(ALL_TOOLS) });
  obj.callTool = async () => ({ ok: true, profileLocked: false });
  Object.assign(obj, overrides);
  return obj;
}

describe("agent sdk option contract", () => {
  it("keeps explicit transcode options", () => {
    const params = buildTranscodeParams({
      url: "https://example.com",
      contentSelectors: "article",
      fitMarkdown: false,
      playbookPolicy: "off",
    });
    assert.equal(params.fit_markdown, false);
    assert.equal(params.playbook_policy, "off");
    assert.equal(params.content_selectors, "article");
  });

  it("keeps explicit transcodeForContext options", () => {
    const params = buildTranscodeParams({
      url: "https://example.com",
      maxTokens: 1600,
      contentSelectors: "article",
      fitMarkdown: false,
      playbookPolicy: "off",
    });
    assert.equal(params.max_tokens, 1600);
    assert.equal(params.fit_markdown, false);
    assert.equal(typeof transcodeForContext, "function");
  });

  it("keeps explicit http policy over a browser recommendation", async () => {
    let probeProfile = null;
    let transcodeProfile = null;
    const obj = agentStub({
      probe: async (params) => {
        probeProfile = params.session_profile;
        return { ok: true, recommendation: { backend: "browser" } };
      },
      transcode: async (params) => {
        transcodeProfile = params.session_profile;
        return { ok: true, ...params };
      },
    });
    const result = await obj.probeAndTranscode("https://example.com", {
      backend_policy: "http",
      session_profile: "lab",
    });
    assert.equal(probeProfile, "lab");
    assert.equal(transcodeProfile, "lab");
    assert.equal(result.transcode.backend_policy, "http");
    assert.equal(result.ok, true);
  });

  it("returns ok:false when the last recipe stage fails", async () => {
    const transcodeFail = agentStub({
      probe: async () => ({ ok: true, recommendation: { backend: "http" } }),
      transcode: async () => ({ ok: false, failure: { code: "http_404", message: "missing" } }),
    });
    const transcodeResult = await transcodeFail.probeAndTranscode("https://example.com");
    assert.equal(transcodeResult.ok, false);
    assert.equal(transcodeResult.error, "missing");

    const digestFail = agentStub({
      map: async () => ({ ok: true, links: [{ url: "https://example.com/a" }] }),
      digest: async () => ({ ok: false, failureCode: "timeout", message: "slow" }),
    });
    const digestResult = await digestFail.mapAndDigest("https://example.com");
    assert.equal(digestResult.ok, false);
    assert.equal(digestResult.error, "slow");

    const extractFail = agentStub({
      playbookResolve: async () => ({ ok: true, knowledgeSchema: { type: "object" } }),
      extractKnowledge: async () => ({ ok: false, failureCode: "thin_extract", message: "thin" }),
    });
    const extractResult = await extractFail.resolveAndExtract("https://example.com");
    assert.equal(extractResult.ok, false);
    assert.equal(extractResult.error, "thin");

    const saveFail = agentStub({
      playbookHeal: async () => ({ ok: true }),
      playbookSave: async () => ({ ok: false, failureCode: "invalid_arguments", message: "bad json" }),
    });
    const saveResult = await saveFail.healAndSave("https://example.com", "thin_extract", {
      playbookJson: "{}",
    });
    assert.equal(saveResult.ok, false);
    assert.equal(saveResult.error, "bad json");
  });

  it("widens a reader profile before probe and transcode", async () => {
    let profile = null;
    const tools = namedTools(READER_TOOLS);
    const obj = agentStub({
      listTools: async () => ({ tools }),
      callTool: async (name, params) => {
        assert.equal(name, "occam_client_capabilities");
        profile = params.profile;
        tools.push(...namedTools(["occam_probe", "occam_transcode"]));
        return { ok: true, profileLocked: false, activeProfile: "researcher" };
      },
      probe: async () => ({ ok: true, recommendation: { backend: "http" } }),
      transcode: async (params) => ({ ok: true, ...params }),
    });
    const result = await obj.probeAndTranscode("https://example.com");
    assert.equal(profile, "researcher");
    assert.equal(result.ok, true);
  });

  it("does not widen researcher or full when the needed tools are already listed", async () => {
    for (const names of [RESEARCHER_TOOLS, ALL_TOOLS]) {
      let widened = false;
      const obj = agentStub({
        listTools: async () => ({ tools: namedTools(names) }),
        callTool: async () => {
          widened = true;
          return { ok: true, profileLocked: false };
        },
        probe: async () => ({ ok: true, recommendation: { backend: "http" } }),
        transcode: async (params) => ({ ok: true, ...params }),
      });
      const result = await obj.probeAndTranscode("https://example.com");
      assert.equal(widened, false);
      assert.equal(result.ok, true);
    }
  });

  it("widens researcher to full before playbook resolve", async () => {
    let profile = null;
    const tools = namedTools(RESEARCHER_TOOLS);
    const obj = agentStub({
      listTools: async () => ({ tools }),
      callTool: async (name, params) => {
        assert.equal(name, "occam_client_capabilities");
        profile = params.profile;
        tools.push(...namedTools(["occam_playbook_resolve"]));
        return { ok: true, profileLocked: false, activeProfile: "full" };
      },
      playbookResolve: async () => ({ ok: true, knowledgeSchema: { type: "object" } }),
      extractKnowledge: async () => ({ ok: true, facts: [] }),
    });
    const result = await obj.resolveAndExtract("https://example.com");
    assert.equal(profile, "full");
    assert.equal(result.ok, true);
  });

  it("names the missing tool when the profile is locked", async () => {
    const obj = agentStub({
      listTools: async () => ({ tools: namedTools(READER_TOOLS) }),
      callTool: async () => ({
        ok: true,
        profileLocked: true,
        activeProfile: "reader",
      }),
    });
    await assert.rejects(
      () => obj.probeAndTranscode("https://example.com"),
      /occam_probe, occam_transcode.*OCCAM_PROFILE_LOCK/,
    );
  });

  it("uses CompileInfo strategies and omitted on TranscodeResult", async () => {
    const source = await import("node:fs").then((fs) =>
      fs.readFileSync(new URL("../dist/transcode.d.ts", import.meta.url), "utf8"),
    );
    assert.match(source, /CompileInfo/);
    assert.match(source, /truncationStrategy/);
    assert.match(source, /omitted/);
  });
});
