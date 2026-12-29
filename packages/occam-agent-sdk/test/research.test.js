import { describe, it } from "node:test";
import assert from "node:assert/strict";
import { research } from "../dist/research.js";
import { OccamAgentClient } from "../dist/client.js";

describe("research partial results", () => {
  it("keeps digest and warns once on a locked researcher profile", async () => {
    const tools = ["occam_client_capabilities", "occam_probe", "occam_digest", "occam_map", "occam_extract_knowledge"];
    const called = [];
    const client = Object.create(OccamAgentClient.prototype);
    Object.assign(client, {
      async listTools() {
        return { tools: tools.map((name) => ({ name })) };
      },
      async callTool(name) {
        called.push(name);
        return { ok: true, profileLocked: true, activeProfile: "researcher" };
      },
      async probe() {
        return { ok: true };
      },
      async digest() {
        return {
          ok: true,
          combined: "# locked",
          items: [
            { url: "https://example.com/a", ok: true },
            { url: "https://example.com/b", ok: true },
            { url: "https://example.com/c", ok: false, failure: { code: "thin_extract" } },
          ],
        };
      },
    });

    const result = await research(
      { urls: "https://example.com", autoHeal: true, playbookJson: "{}" },
      client,
    );

    assert.equal(result.ok, true);
    assert.equal(result.combinedMarkdown, "# locked");
    assert.equal(result.probes.length, 1);
    assert.equal(result.knowledge, undefined);
    assert.equal(result.warnings.length, 2);
    assert.match(result.warnings[0], /occam_playbook_resolve.*OCCAM_PROFILE_LOCK/);
    assert.match(result.warnings[1], /occam_playbook_heal.*OCCAM_PROFILE_LOCK/);
    assert.ok(called.every((name) => name === "occam_client_capabilities"));
  });

  it("keeps digest markdown when a later optional stage throws", async () => {
    const markdown = "# kept after digest";
    const client = {
      async ensureTools() {},
      async probe() {
        return { ok: true, recommendation: { backend: "http" } };
      },
      async map() {
        return { ok: true, links: [{ url: "https://example.com/a" }] };
      },
      async digest() {
        return {
          ok: true,
          combined: markdown,
          items: [{ url: "https://example.com/a", ok: true }],
        };
      },
      async playbookResolve() {
        throw new Error("resolve exploded");
      },
      async stop() {
        throw new Error("injected client must stay open");
      },
    };

    const result = await research(
      { urls: "https://example.com", focusQuery: "intro" },
      client,
    );

    assert.equal(result.ok, true);
    assert.equal(result.combinedMarkdown, markdown);
    assert.equal(result.probes.length, 1);
    assert.equal(result.map.ok, true);
    assert.equal(result.digest.ok, true);
    assert.ok(result.warnings?.some((warning) => warning.includes("resolve exploded")));
  });

  it("keeps digest markdown when playbook resolve throws outside the item loop", async () => {
    const markdown = "# digest survived";
    let resolveCalls = 0;
    const client = {
      async ensureTools() {},
      async probe() {
        return { ok: true };
      },
      async digest() {
        return {
          ok: true,
          combined: markdown,
          items: [{ url: "https://example.com", ok: true }],
        };
      },
      async playbookResolve() {
        resolveCalls += 1;
        throw new Error("item resolve failed");
      },
    };

    const result = await research({ urls: "https://example.com" }, client);
    assert.equal(resolveCalls, 1);
    assert.equal(result.ok, true);
    assert.equal(result.combinedMarkdown, markdown);
    assert.equal(result.probes.length, 1);
    assert.ok(result.warnings?.some((warning) => warning.includes("item resolve failed")));
  });

  it("keeps prior results when a later digest-stage exception hits the outer catch", async () => {
    const markdown = "# still here";
    const client = {
      async ensureTools() {},
      async probe() {
        return { ok: true };
      },
      async digest() {
        return {
          ok: true,
          combined: markdown,
          get items() {
            throw new Error("items exploded");
          },
        };
      },
    };

    const result = await research({ urls: "https://example.com" }, client);
    assert.equal(result.ok, false);
    assert.equal(result.combinedMarkdown, markdown);
    assert.equal(result.probes.length, 1);
    assert.equal(result.digest.combined, markdown);
    assert.match(result.error, /items exploded/);
  });
});

