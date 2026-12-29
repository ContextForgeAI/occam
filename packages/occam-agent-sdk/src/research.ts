// @ff-occam/agent-sdk — Research workflow (Recipe B + D + E)
// High-level: probe → map → digest → extract → heal/save

import { OccamAgentClient, createAgentClient } from "./client.js";

export interface ResearchOptions {
  /** Starting URL or URLs */
  urls: string | string[];
  /** Focus query for relevance filtering */
  focusQuery?: string;
  /** Maximum URLs to process in digest (max 8) */
  maxUrls?: number;
  /** Token budget per URL */
  perUrlMaxTokens?: number;
  /** Backend policy for extraction */
  backendPolicy?: "http" | "browser" | "http_then_browser";
  /** Session profile for authenticated requests */
  sessionProfile?: string;
  /** Whether to attempt playbook heal on failures */
  autoHeal?: boolean;
  /** Custom playbook JSON for heal-save cycle */
  playbookJson?: string;
  /** Lesson note for playbook save */
  lessonNote?: string;
}

export interface ResearchResult {
  ok: boolean;
  /** Original URLs */
  urls: string[];
  /** Probe results */
  probes: Awaited<ReturnType<OccamAgentClient["probe"]>>[];
  /** Map results (if multi-URL) */
  map?: Awaited<ReturnType<OccamAgentClient["map"]>>;
  /** Digest results */
  digest?: Awaited<ReturnType<OccamAgentClient["digest"]>>;
  /** Extracted knowledge (if playbook schema available) */
  knowledge?: Awaited<ReturnType<OccamAgentClient["extractKnowledge"]>>[];
  /** Heal/save results */
  healSave?: Array<{ url: string; heal: any; save: any }>;
  /** Combined markdown from digest */
  combinedMarkdown?: string;
  /** Optional-stage warnings that did not discard earlier results */
  warnings?: string[];
  /** Error if failed */
  error?: string;
}

function warn(warnings: string[], stage: string, error: unknown): void {
  const message = error instanceof Error ? error.message : String(error);
  warnings.push(`${stage}: ${message}`);
}

/** Optional stages are skipped with one warning when their tools are unavailable. */
async function optionalTools(
  client: OccamAgentClient,
  tools: string[],
  warnings: string[],
  stage: string,
): Promise<boolean> {
  try {
    await client.ensureTools(tools, "full");
    return true;
  } catch (error) {
    warn(warnings, stage, error);
    return false;
  }
}

/**
 * Full research workflow: probe → map → digest → extract
 * 
 * Example:
 * ```typescript
 * const result = await research({
 *   urls: "https://nginx.org/en/docs/",
 *   focusQuery: "configuration syntax",
 *   maxUrls: 8
 * });
 * ```
 */
export async function research(
  options: ResearchOptions,
  existingClient?: OccamAgentClient,
): Promise<ResearchResult> {
  const urls = Array.isArray(options.urls) ? options.urls : [options.urls];
  const ownsClient = !existingClient;
  const client = existingClient ?? await createAgentClient();
  const warnings: string[] = [];
  const probes: ResearchResult["probes"] = [];
  let mapResult: ResearchResult["map"];
  let digest: ResearchResult["digest"];
  
  try {
    // Widen straight to full so an unlocked profile switches once.
    await client.ensureTools(["occam_probe", "occam_digest", "occam_map"], "full");

    // Step 1: Probe first URL for classification
    const firstUrl = urls[0];
    const probe = await client.probe({ 
      url: firstUrl, 
      include_social_meta: true,
      session_profile: options.sessionProfile
    });
    probes.push(probe);
    
    if (!probe.ok) {
      return {
        ok: false,
        urls,
        probes,
        error: `Probe failed: ${probe.failureCode} - ${probe.message}`
      };
    }
    
    // Step 2: Map for link discovery (if multiple URLs or focus query)
    let targetUrls = urls;
    
    if (urls.length === 1 && options.focusQuery) {
      try {
        mapResult = await client.map({
          url: firstUrl,
          source: "sitemap",
          focus_query: options.focusQuery,
          max_links: Math.min(options.maxUrls || 8, 64),
          same_domain: true,
          filter_nonsense: true,
          session_profile: options.sessionProfile
        });
        
        if (mapResult.ok && mapResult.links && mapResult.links.length > 0) {
          targetUrls = mapResult.links
            .slice(0, options.maxUrls || 8)
            .map(l => l.url);
        }
      } catch (error) {
        warn(warnings, "map", error);
      }
    }
    
    // Step 3: Digest
    digest = await client.digest({
      urls: targetUrls,
      backend_policy: options.backendPolicy || "http",
      max_urls: options.maxUrls || 8,
      per_url_max_tokens: options.perUrlMaxTokens || 1024,
      focus_query: options.focusQuery,
      fit_markdown: true,
      include_combined: true,
      session_profile: options.sessionProfile
    });
    
    if (!digest.ok) {
      return {
        ok: false,
        urls,
        probes,
        map: mapResult,
        digest,
        warnings: warnings.length > 0 ? warnings : undefined,
        error: `Digest failed: ${digest.failureCode} - ${digest.message}`
      };
    }
    
    // Step 4: Extract knowledge from successful items with playbook schema
    const knowledgeResults = [];
    const items = digest.items || [];
    const canEnrich = items.some((item) => item.ok && item.url)
      && await optionalTools(
        client,
        ["occam_playbook_resolve", "occam_extract_knowledge"],
        warnings,
        "playbookResolve/extractKnowledge",
      );
    for (const item of canEnrich ? items : []) {
      if (item.ok && item.url) {
        try {
          const resolve = await client.playbookResolve({ url: item.url });
          if (resolve.ok && resolve.knowledgeSchema) {
            const extract = await client.extractKnowledge({
              url: item.url,
              backend_policy: options.backendPolicy || "http_then_browser",
              session_profile: options.sessionProfile
            });
            if (extract.ok) {
              knowledgeResults.push(extract);
            } else {
              warn(warnings, "extractKnowledge", extract.message || extract.failureCode || "extract failed");
            }
          }
        } catch (error) {
          warn(warnings, "playbookResolve/extractKnowledge", error);
        }
      }
    }
    
    // Step 5: Auto-heal on failures (optional)
    const healSaveResults = [];
    if (options.autoHeal && options.playbookJson
      && await optionalTools(client, ["occam_playbook_heal", "occam_playbook_save"], warnings, "playbookHeal")) {
      for (const item of digest.items || []) {
        if (!item.ok && item.failure) {
          try {
            const heal = await client.playbookHeal({
              url: item.url,
              failure_reason: item.failure.code,
              session_profile: options.sessionProfile
            });
            
            if (heal.ok) {
              const save = await client.playbookSave({
                url: item.url,
                playbook_json: options.playbookJson,
                verify: true,
                lesson_note: options.lessonNote,
                failure_reason: item.failure.code
              });
              healSaveResults.push({ url: item.url, heal, save });
              if (!save.ok) {
                warn(warnings, "playbookSave", save.message || save.failureCode || "save failed");
              }
            } else {
              warn(warnings, "playbookHeal", heal.message || heal.failureCode || "heal failed");
            }
          } catch (error) {
            warn(warnings, "playbookHeal/playbookSave", error);
          }
        }
      }
    }
    
    return {
      ok: true,
      urls,
      probes,
      map: mapResult,
      digest,
      knowledge: knowledgeResults.length > 0 ? knowledgeResults : undefined,
      healSave: healSaveResults.length > 0 ? healSaveResults : undefined,
      combinedMarkdown: digest.combined,
      warnings: warnings.length > 0 ? warnings : undefined,
    };
  } catch (error) {
    return {
      ok: false,
      urls,
      probes,
      map: mapResult,
      digest,
      combinedMarkdown: digest && digest.ok ? digest.combined : undefined,
      warnings: warnings.length > 0 ? warnings : undefined,
      error: error instanceof Error ? error.message : String(error)
    };
  } finally {
    if (ownsClient) await client.stop();
  }
}

/**
 * Quick research - just probe + transcode (Recipe A)
 */
export async function quickResearch(url: string, options: {
  backendPolicy?: "http" | "browser" | "http_then_browser";
  maxTokens?: number;
  fitMarkdown?: boolean;
  focusQuery?: string;
  sessionProfile?: string;
} = {}) {
  const client = await createAgentClient();
  
  try {
    const result = await client.probeAndTranscode(url, {
      backend_policy: options.backendPolicy,
      max_tokens: options.maxTokens,
      fit_markdown: options.fitMarkdown,
      focus_query: options.focusQuery,
      session_profile: options.sessionProfile,
    });
    return result;
  } finally {
    await client.stop();
  }
}
