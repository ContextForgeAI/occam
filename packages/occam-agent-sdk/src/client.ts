// @ff-occam/agent-sdk — MCP client wrapper
// Thin wrapper around @ff-occam/mcp client with TypeScript types

import {
  OccamMcpClient as BaseClient,
  MCP_PROTOCOL_VERSION,
  MCP_PROTOCOL_VERSIONS,
  createClient as baseCreateClient,
  type McpClientOptions,
  type McpProtocolVersion,
  type McpToolDescriptor,
  type McpToolList,
  type ToolCallResult,
} from "@ff-occam/mcp";

export {
  BaseClient as OccamMcpClient,
  MCP_PROTOCOL_VERSION,
  MCP_PROTOCOL_VERSIONS,
  baseCreateClient as createClient,
};
export type {
  McpClientOptions,
  McpProtocolVersion,
  McpToolDescriptor,
  McpToolList,
  ToolCallResult,
};

type BackendPolicy = "http" | "browser" | "http_then_browser";
type ProfileId = "reader" | "researcher" | "full";

function supportedBackend(value: string | undefined, fallback: BackendPolicy): BackendPolicy {
  return value === "http" || value === "browser" || value === "http_then_browser"
    ? value
    : fallback;
}

function stageError(result: { ok?: boolean; failure?: { code?: string; message?: string }; failureCode?: string; message?: string } | null | undefined): string | undefined {
  if (!result || result.ok) return undefined;
  return result.failure?.message || result.failure?.code || result.message || result.failureCode;
}

// Extended client with helper methods
export class OccamAgentClient extends BaseClient {
  async ensureTools(required: string[], profile: ProfileId): Promise<void> {
    const listed = await this.listTools();
    const names = new Set((listed.tools ?? []).map((tool) => tool.name));
    const missing = required.filter((name) => !names.has(name));
    if (missing.length === 0) return;

    if (!names.has("occam_client_capabilities")) {
      throw new Error(`MCP tool unavailable: ${missing.join(", ")}`);
    }

    const caps = await this.callTool<{
      ok?: boolean;
      profileLocked?: boolean;
      activeProfile?: string;
      note?: string;
    }>("occam_client_capabilities", { profile });

    const relisted = await this.listTools();
    const after = new Set((relisted.tools ?? []).map((tool) => tool.name));
    const stillMissing = required.filter((name) => !after.has(name));
    if (stillMissing.length === 0) return;

    const lock = caps?.profileLocked
      ? ` OCCAM_PROFILE_LOCK is set; active profile stays '${caps.activeProfile ?? "unknown"}'.`
      : "";
    throw new Error(`MCP tool unavailable: ${stillMissing.join(", ")}.${lock}`);
  }

  // Recipe A: Probe → Transcode
  async probeAndTranscode(url: string, options: {
    backend_policy?: "http" | "browser" | "http_then_browser";
    max_tokens?: number;
    fit_markdown?: boolean;
    focus_query?: string;
    content_selectors?: string;
    session_profile?: string;
    playbook_policy?: "off" | "auto";
  } = {}) {
    await this.ensureTools(["occam_probe", "occam_transcode"], "researcher");
    const probe = await this.probe({
      url,
      timeout_ms: 10000,
      session_profile: options.session_profile,
    });
    
    if (!probe.ok) {
      return { ok: false as const, probe, transcode: null, error: stageError(probe) };
    }
    
    const requested = options.backend_policy;
    const backend =
      requested === "http" || requested === "browser"
        ? requested
        : probe.recommendation.backend === "none"
          ? requested || "http_then_browser"
          : probe.recommendation.backend;
    const transcode = await this.transcode({
      url,
      backend_policy: backend,
      max_tokens: options.max_tokens,
      fit_markdown: options.fit_markdown,
      focus_query: options.focus_query,
      content_selectors: options.content_selectors,
      session_profile: options.session_profile,
      playbook_policy: options.playbook_policy || "auto"
    });
    
    return {
      ok: Boolean(transcode.ok),
      probe,
      transcode,
      error: stageError(transcode),
    };
  }

  // Recipe B: Map → Digest
  async mapAndDigest(url: string, options: {
    source?: "homepage" | "sitemap" | "robots";
    focus_query?: string;
    max_links?: number;
    max_urls?: number;
    per_url_max_tokens?: number;
    backend_policy?: "http" | "browser" | "http_then_browser";
    session_profile?: string;
  } = {}) {
    await this.ensureTools(["occam_map", "occam_digest"], "reader");
    const mapResult = await this.map({
      url,
      source: options.source || "sitemap",
      focus_query: options.focus_query,
      max_links: options.max_links || 32,
      same_domain: true,
      filter_nonsense: true,
      session_profile: options.session_profile
    });
    
    if (!mapResult.ok || !mapResult.links?.length) {
      return { ok: false as const, map: mapResult, digest: null, error: stageError(mapResult) };
    }
    
    // Pick top N links
    const urls = mapResult.links
      .slice(0, options.max_urls || 8)
      .map(l => l.url);
    
    const digest = await this.digest({
      urls,
      backend_policy: options.backend_policy || "http",
      max_urls: options.max_urls || 8,
      per_url_max_tokens: options.per_url_max_tokens || 1024,
      focus_query: options.focus_query,
      fit_markdown: true,
      include_combined: true,
      session_profile: options.session_profile
    });
    
    return {
      ok: Boolean(digest.ok),
      map: mapResult,
      digest,
      error: stageError(digest),
    };
  }

  // Recipe D: Resolve → Extract Knowledge
  async resolveAndExtract(url: string, options: {
    backend_policy?: "http" | "browser" | "http_then_browser";
    session_profile?: string;
  } = {}) {
    await this.ensureTools(["occam_playbook_resolve", "occam_extract_knowledge"], "full");
    const resolve = await this.playbookResolve({
      url,
      schema_version: "1.0",
      include_lessons: false,
      fetch_site_genome: false
    });
    
    if (!resolve.ok || !resolve.knowledgeSchema) {
      return { ok: false as const, resolve, extract: null, error: stageError(resolve) };
    }
    
    const extract = await this.extractKnowledge({
      url,
      backend_policy:
        options.backend_policy || supportedBackend(resolve.preferredBackend, "http_then_browser"),
      session_profile: options.session_profile
    });
    
    return {
      ok: Boolean(extract.ok),
      resolve,
      extract,
      error: stageError(extract),
    };
  }

  // Recipe E: Heal → Save (interactive)
  async healAndSave(url: string, failureReason: string, options: {
    session_profile?: string;
    playbookJson?: string;
    verify?: boolean;
    lessonNote?: string;
  } = {}) {
    await this.ensureTools(["occam_playbook_heal", "occam_playbook_save"], "full");
    const heal = await this.playbookHeal({
      url,
      failure_reason: failureReason,
      session_profile: options.session_profile,
      max_skeleton_nodes: 400
    });
    
    if (!heal.ok || !options.playbookJson) {
      return { ok: false as const, heal, save: null, error: stageError(heal) };
    }
    
    const save = await this.playbookSave({
      url,
      playbook_json: options.playbookJson,
      verify: options.verify ?? true,
      lesson_note: options.lessonNote,
      failure_reason: failureReason
    });
    
    return {
      ok: Boolean(save.ok),
      heal,
      save,
      error: stageError(save),
    };
  }
}

export async function createAgentClient(options?: McpClientOptions): Promise<OccamAgentClient> {
  const baseClient = await baseCreateClient(options);
  // Cast to our extended class
  return Object.setPrototypeOf(baseClient, OccamAgentClient.prototype);
}
