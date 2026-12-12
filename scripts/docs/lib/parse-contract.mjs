import { readFileSync } from "node:fs";
import { join } from "node:path";

function stripComments(text) {
  let out = "";
  let i = 0;
  let quote = false;
  while (i < text.length) {
    const ch = text[i];
    const next = text[i + 1];
    if (quote) {
      out += ch;
      if (ch === "\\") {
        out += next ?? "";
        i += 2;
        continue;
      }
      if (ch === '"') quote = false;
      i += 1;
      continue;
    }
    if (ch === '"') {
      quote = true;
      out += ch;
      i += 1;
      continue;
    }
    if (ch === "/" && next === "/") {
      while (i < text.length && text[i] !== "\n") i += 1;
      continue;
    }
    if (ch === "/" && next === "*") {
      i += 2;
      while (i < text.length && !(text[i] === "*" && text[i + 1] === "/")) i += 1;
      i += 2;
      out += " ";
      continue;
    }
    out += ch;
    i += 1;
  }
  return out;
}

function splitParams(list) {
  const parts = [];
  let depth = 0;
  let angle = 0;
  let quote = false;
  let start = 0;
  for (let i = 0; i < list.length; i += 1) {
    const ch = list[i];
    if (quote) {
      if (ch === "\\") i += 1;
      else if (ch === '"') quote = false;
      continue;
    }
    if (ch === '"') quote = true;
    else if (ch === "<") angle += 1;
    else if (ch === ">") angle = Math.max(0, angle - 1);
    else if (ch === "(" || ch === "[") depth += 1;
    else if (ch === ")" || ch === "]") depth -= 1;
    else if (ch === "," && depth === 0 && angle === 0) {
      parts.push(list.slice(start, i));
      start = i + 1;
    }
  }
  parts.push(list.slice(start));
  return parts.map((part) => part.trim()).filter(Boolean);
}

function camel(name) {
  return name.length ? name[0].toLowerCase() + name.slice(1) : name;
}

function stripAttributes(chunk) {
  let rest = chunk;
  let jsonName = null;
  while (rest.startsWith("[")) {
    let depth = 0;
    let end = -1;
    for (let i = 0; i < rest.length; i += 1) {
      if (rest[i] === "[") depth += 1;
      else if (rest[i] === "]") {
        depth -= 1;
        if (depth === 0) {
          end = i;
          break;
        }
      }
    }
    if (end < 0) break;
    const attr = rest.slice(0, end + 1);
    const named = attr.match(/JsonPropertyName\(\s*"([^"]+)"\s*\)/);
    if (named) jsonName = named[1];
    rest = rest.slice(end + 1).trim();
  }
  return { rest, jsonName };
}

export function parseRecord(text, recordName) {
  const clean = stripComments(text);
  const token = `record ${recordName}(`;
  const at = clean.indexOf(token);
  if (at < 0) return null;
  const open = at + token.length - 1;
  let depth = 0;
  let close = -1;
  for (let i = open; i < clean.length; i += 1) {
    if (clean[i] === "(") depth += 1;
    else if (clean[i] === ")") {
      depth -= 1;
      if (depth === 0) {
        close = i;
        break;
      }
    }
  }
  const fields = [];
  for (const raw of splitParams(clean.slice(open + 1, close))) {
    const { rest, jsonName } = stripAttributes(raw.replace(/=\s*[^,]+$/, (m) => m));
    const withoutDefault = rest.replace(/\s*=\s*.+$/, "").trim();
    const name = withoutDefault.match(/([A-Za-z_][A-Za-z0-9_]*)\s*$/)?.[1];
    if (!name) continue;
    const type = withoutDefault.slice(0, withoutDefault.length - name.length).trim();
    fields.push({ name: jsonName ?? camel(name), type });
  }
  return fields;
}

export function parseNamedCodes(repoRoot) {
  const text = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Routing/FailureCodeStrings.cs"), "utf8");
  const transcode = text.slice(text.indexOf("FormatTranscodeMessage"));
  const codes = new Set();
  for (const match of transcode.matchAll(/"([a-z][a-z0-9_]+)"\s*=>/g)) codes.add(match[1]);
  const probe = text.slice(text.indexOf("FormatProbeMessage"), text.indexOf("FormatExtractKnowledgeMessage"));
  const probeOnly = [];
  for (const match of probe.matchAll(/"([a-z][a-z0-9_]+)"\s*=>/g)) {
    if (!codes.has(match[1]) && !match[1].startsWith("http_")) probeOnly.push(match[1]);
  }
  return {
    transcode: [...codes].filter((code) => code !== "http_" && code !== "no_json").sort(),
    probeOnly: [...new Set(probeOnly)].sort(),
  };
}

export function parseChallenges(repoRoot) {
  const text = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Routing/ChallengeKindClassifier.cs"), "utf8");
  const rows = [];
  for (const match of text.matchAll(/Hint\(\s*"([a-z_]+)"\s*,\s*"([a-z_]+)"\s*\)/g)) {
    rows.push({ kind: match[1], action: match[2] });
  }
  const seen = new Set();
  return rows.filter((row) => {
    const key = `${row.kind}:${row.action}`;
    if (seen.has(key)) return false;
    seen.add(key);
    return true;
  });
}

function intConst(text, name) {
  const match = text.match(new RegExp(`${name}\\s*=\\s*([0-9_]+)`));
  return match ? Number(match[1].replaceAll("_", "")) : null;
}

export function parseLimits(repoRoot) {
  const http = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Backends/HttpExtractBackend.cs"), "utf8");
  const browser = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Workers/BrowserExtractTimeouts.cs"), "utf8");
  const cascade = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Cascade/CascadeModels.cs"), "utf8");
  const daemonHost = readFileSync(join(repoRoot, "src/FFOccamMcp.Core/Workers/HttpDaemonHost.cs"), "utf8");
  const daemon = readFileSync(join(repoRoot, "workers/http-extract/http-daemon.mjs"), "utf8");
  const fetch = readFileSync(join(repoRoot, "workers/http-extract/lib/http-extract-run.mjs"), "utf8");
  const pool = readFileSync(join(repoRoot, "workers/shared/lib/private-ip.mjs"), "utf8");
  return {
    httpMs: intConst(http, "DefaultHttpTimeoutMs"),
    browserMs: intConst(browser, "DefaultPerExtractMs"),
    browserMinMs: intConst(browser, "MinPerExtractMs"),
    browserMaxMs: intConst(browser, "MaxPerExtractMs"),
    provisionGraceMs: intConst(browser, "ProvisionGraceMs"),
    cascadeHttpMs: intConst(cascade, "HttpMs"),
    cascadeBrowserMs: intConst(cascade, "BrowserMs"),
    cascadeTotalMs: intConst(cascade, "TotalMs"),
    cpuQueueMs: intConst(daemonHost, "CpuQueueAllowanceMs"),
    fetchSlots: intConst(fetch, "HTTP_FETCH_CONCURRENCY"),
    connections: Number(pool.match(/connections:\s*([0-9]+)/)?.[1] ?? 0),
    recycleRssDefault: Number(daemon.match(/OCCAM_HTTP_DAEMON_RSS_MB\s*\?\?\s*([0-9]+)/)?.[1] ?? 0),
    recycleRssFallback: Number(daemon.match(/raw >= 32 \? raw : ([0-9]+)/)?.[1] ?? 0),
    recycleAfterRuns: Number(daemon.match(/OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS\s*\?\?\s*([0-9]+)/)?.[1] ?? 0),
    idleRssBytes: Number(daemon.match(/IDLE_RECYCLE_RSS_BYTES\s*=\s*([0-9]+)/)?.[1] ?? 0),
    idleTtlMs: Number(daemon.match(/return\s+([0-9_]+);\s*\n\s*\}/)?.[1]?.replaceAll("_", "") ?? 0),
  };
}

export const FAILURE_ACTION = {
  timeout: "Retry once. If it repeats, the host or the site is too slow for this call.",
  workers_unavailable: "Run occam doctor. Do not invent the page.",
  thin_extract: "The extract is chrome or almost empty. This is not a short good page. Do not quote it as the article.",
  render_error: "The body is an error shell. Content is unknown.",
  action_failed: "A browser action failed. Read the trace. Do not invent the page.",
  content_selectors_miss: "The recipe's selectors matched nothing.",
  playbook_assertion_failed: "Extracted values failed the recipe's own check. Do not use them.",
  captcha_or_challenge: "The page is a challenge. Occam does not solve it. occam returns only failure.code and failure.message. recommendedAction (stop, skip_url, try_browser, retry_later) is on the probe challenge object.",
  requires_login: "A session profile may help. Occam does not log in for you.",
  session_profile_not_found: "The named session file is missing.",
  invalid_session_profile: "The session id is not valid.",
  private_url_blocked: "Private and local URLs are blocked unless OCCAM_ALLOW_PRIVATE_URLS=1.",
  robots_disallowed: "robots.txt disallowed the fetch because OCCAM_RESPECT_ROBOTS=1.",
  invalid_arguments: "Fix the arguments. The page was not read.",
  invalid_policy: "backend_policy must be http, browser, or http_then_browser.",
  network_error: "Retry. The host was not reached.",
  dns_error: "Check the host name. Retry if DNS is flaky.",
  tls_error: "The certificate failed. Occam does not impersonate a browser TLS stack to get past this.",
  response_too_large: "The HTTP body exceeded OCCAM_MAX_RESPONSE_BYTES.",
  response_truncated: "The body was cut. Do not cite it as the full page.",
  extraction_failed: "The worker returned nothing usable. Content is unknown.",
  playbook_not_found: "No saved recipe for this host. Read with occam anyway.",
  knowledge_schema_missing: "This tool needs a recipe with knowledge_schema. It is not on the default profile.",
  page_class_unmatched: "No page class matched and there is no default schema.",
  knowledge_schema_empty: "The matched class declares no fields.",
  stale_handle: "The search handle expired. Pass the raw URL.",
  unknown_handle: "Pass result.handle from this process, or the raw URL.",
  unsupported_content_type: "Probe only accepts HTML or PDF.",
  invalid_url: "The URL is not valid.",
  tool_not_on_surface: "That tool is not on the current profile. Call occam_client_capabilities(profile=…) and tools/list, or stay with occam.",
};
