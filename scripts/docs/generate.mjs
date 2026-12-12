#!/usr/bin/env node
/**
 * Deterministic doc fragments from source. No network.
 *   node scripts/docs/generate.mjs
 *   node scripts/docs/generate.mjs --check
 */
import { mkdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { ENV_EFFECT, envGroup, visibilityOf } from "./env-visibility.mjs";
import { parseChallenges, parseLimits, parseNamedCodes, parseRecord, FAILURE_ACTION } from "./lib/parse-contract.mjs";
import { parseOptIn, parseProfiles, parseTools } from "./lib/parse-tools.mjs";
import { scanEnvReads } from "./lib/scan-env.mjs";

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const check = process.argv.includes("--check");
const generatedDir = join(repoRoot, "docs", "generated");

function cell(value) {
  return String(value ?? "").replace(/\|/g, "\\|").replace(/\r?\n/g, " ");
}

function profileSummary(profiles) {
  const names = profiles.reader.map((name) => `\`${name}\``).join(", ");
  return `Default profile: ${profiles.reader.length} tools — ${names}. Full catalog: ${profiles.full.length}. Widen with \`occam_client_capabilities(profile=…)\` or \`OCCAM_PROFILE\`.`;
}

function profileCounts(profiles, optIn) {
  const line = (id, names) => `\`${id}\`: ${names.map((name) => `\`${name}\``).join(", ")} (${names.length}).`;
  const flags = [...new Set(optIn.values())].sort();
  return [
    `Boot default is reader: ${profiles.reader.length} tools. The full catalog is ${profiles.full.length} tools.`,
    line("minimal", profiles.minimal),
    line("basic", profiles.basic),
    line("reader", profiles.reader),
    line("researcher", profiles.researcher),
    line("auditor", profiles.auditor),
    line("full", profiles.full),
    `Opt-in tools are outside those counts: ${flags.length} flags register ${optIn.size} tools (\`${flags.join("`, `")}\`).`,
    "Source: `src/FFOccamMcp.Core/Transport/OccamToolProfile.cs`, `OccamMcpServerRegistration.OccamToolNames`, `OccamOptInTools.cs`.",
  ].join("\n");
}

function toolSection(tool, profiles, optIn) {
  const membership = Object.entries(profiles)
    .filter(([, names]) => names.includes(tool.name))
    .map(([id]) => id);
  const flag = optIn.get(tool.name);
  const where = flag
    ? `Opt-in \`${flag}\`. Not part of a profile.`
    : `Profiles: ${membership.join(", ")}.`;
  const rows = tool.params.map((param) => `| \`${cell(param.name)}\` | ${cell(param.type)} | ${cell(param.default)} | ${cell(param.description)} |`);
  return [
    `### \`${tool.name}\``,
    "",
    where,
    "",
    tool.description,
    "",
    `Declared in \`${tool.file}\`.`,
    "",
    "| Param | Type | Default | Description |",
    "|---|---|---|---|",
    ...(rows.length ? rows : ["| — | — | — | No parameters. |"]),
    "",
  ].join("\n");
}

function toolsBody(tools, profiles, optIn) {
  const byName = new Map(tools.map((tool) => [tool.name, tool]));
  const chunks = [
    "The parameter tables below are generated from `[McpServerTool]` and `[Description]` attributes.",
    "The registered description of `occam_transcode` still calls it the default page reader. The default profile does not expose that tool. `occam` is the default reader.",
    "",
  ];
  const emit = (title, names) => {
    chunks.push(`## ${title}`, "");
    for (const name of names) {
      const tool = byName.get(name);
      if (!tool) throw new Error(`missing tool ${name}`);
      chunks.push(toolSection(tool, profiles, optIn));
    }
  };
  emit("reader (default)", profiles.reader);
  emit("researcher adds", profiles.researcher.filter((name) => !profiles.reader.includes(name)));
  emit("auditor adds", profiles.auditor.filter((name) => !profiles.researcher.includes(name)));
  emit("full adds", profiles.full.filter((name) => !profiles.auditor.includes(name)));
  const optNames = [...optIn.keys()].sort();
  emit("opt-in flags", optNames);
  return chunks.join("\n").trim() + "\n";
}

function failureTable(codes, actions) {
  const rows = [...codes.transcode.filter((code) => code !== "playwright_missing"), ...codes.probeOnly, "tool_not_on_surface"];
  const lines = [
    "Named codes below come from `FailureCodeStrings.FormatTranscodeMessage`, plus probe-only codes and `tool_not_on_surface`.",
    "HTTP statuses are not a fixed list: `FromHttpStatus` emits `http_401`, `http_403`, `http_404`, `http_410`, `http_{status}` for other 4xx/5xx, and `http_error` otherwise.",
    "`Normalize` folds DNS, TLS, socket, and raw JS error names into the codes above before they reach the agent. Those aliases are not separate codes.",
    "",
    "| Code | What to do |",
    "|---|---|",
  ];
  for (const code of rows) {
    lines.push(`| \`${code}\` | ${cell(actions[code] ?? "Read the message. Do not invent page text.")} |`);
  }
  lines.push("");
  return lines.join("\n");
}

function challengeTable(rows) {
  const lines = [
    "Challenge kinds from `ChallengeKindClassifier`. `healEligible` is false for every one of these. Turnstile's action in code is `skip_url`.",
    "",
    "| Kind | recommendedAction |",
    "|---|---|",
  ];
  for (const row of rows) lines.push(`| \`${row.kind}\` | \`${row.action}\` |`);
  lines.push("");
  return lines.join("\n");
}

function limitsText(limits) {
  const secs = (ms) => `${ms / 1000} s`;
  return [
    `HTTP extract timeout: ${secs(limits.httpMs)} (\`HttpExtractBackend.DefaultHttpTimeoutMs\`).`,
    `Browser extract timeout: ${secs(limits.browserMs)} by default (\`OCCAM_BROWSER_TIMEOUT_MS\`, clamp ${secs(limits.browserMinMs)}–${secs(limits.browserMaxMs)}). A cold browser download may wait up to ${secs(limits.provisionGraceMs)}.`,
    `Cascade step ceilings: HTTP ${secs(limits.cascadeHttpMs)}, browser ${secs(limits.cascadeBrowserMs)}, total ${secs(limits.cascadeTotalMs)}. The browser ceiling is not the worker default. The worker default of ${secs(limits.browserMs)} is what usually stops the browser step.`,
    `CPU-queue allowance added to the host's HTTP daemon wait: ${secs(limits.cpuQueueMs)}.`,
    `In-flight HTTP fetches: ${limits.fetchSlots}. Connections per origin: ${limits.connections}.`,
    `HTTP daemon recycle: RSS default ${limits.recycleRssDefault} MB (non-numeric or below 32 falls back to ${limits.recycleRssFallback} MB) or after ${limits.recycleAfterRuns} runs. Idle self-exit in the worker only when RSS is above ${limits.idleRssBytes} MiB (\`IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024\`). Idle TTL default ${limits.idleTtlMs} ms.`,
  ].join("\n");
}

function envTable(reads, visibility) {
  const names = [...reads.keys()].filter((name) => visibilityOf(name) === visibility).sort();
  const lines = [
    "| Name | Group | Effect | First reader |",
    "|---|---|---|---|",
  ];
  for (const name of names) {
    const reader = reads.get(name)[0];
    const effect = ENV_EFFECT[name] ?? (visibility === "public"
      ? "Operator setting. Unset uses the code default at the reader."
      : "Contributor, installer, or release plumbing. Not part of the public configuration page.");
    lines.push(`| \`${name}\` | ${envGroup(name)} | ${cell(effect)} | \`${reader.file}:${reader.line}\` |`);
  }
  lines.push("");
  return lines.join("\n");
}

function responseSection(title, file, record, fields) {
  const lines = [`### ${title}`, "", `Record \`${record}\` in \`${file}\`. Wire names follow camelCase unless \`JsonPropertyName\` overrides.`, "", "| Field | Type |", "|---|---|"];
  for (const field of fields) lines.push(`| \`${field.name}\` | ${cell(field.type)} |`);
  lines.push("");
  return lines.join("\n");
}

function specSchemas(repoRoot, tools, optIn) {
  const load = (rel) => readFileSync(join(repoRoot, rel), "utf8");
  const records = [
    ["occam", "src/FFOccamMcp.Core/Cascade/CascadeResponseMapper.cs", "CascadeResponseDto"],
    ["occam_transcode success", "src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs", "OccamTranscodeSuccessResponse"],
    ["occam_transcode failure", "src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs", "OccamTranscodeFailureResponse"],
    ["occam_digest success", "src/FFOccamMcp.Core/Tools/OccamDigestModels.cs", "OccamDigestSuccessResponse"],
    ["occam_probe success", "src/FFOccamMcp.Core/Tools/OccamProbeModels.cs", "OccamProbeSuccessResponse"],
    ["occam_crawl", "src/FFOccamMcp.Core/Crawl/CrawlModels.cs", "CrawlOutcome"],
  ];
  const response = records.map(([title, file, record]) => {
    const fields = parseRecord(load(file), record);
    if (!fields) throw new Error(`missing record ${record}`);
    return responseSection(title, file, record, fields);
  }).join("\n");
  const params = tools.map((tool) => toolSection(tool, {
    reader: [],
    basic: [],
    minimal: [],
    researcher: [],
    auditor: [],
    full: [],
  }, optIn).replace("Profiles: .", "Input schema.")).join("\n");
  return { response, params };
}

function splice(rel, id, body) {
  const path = join(repoRoot, rel);
  const begin = `<!-- gen:${id} -->`;
  const end = `<!-- /gen:${id} -->`;
  const text = readFileSync(path, "utf8").replace(/\r\n/g, "\n");
  const start = text.indexOf(begin);
  const stop = text.indexOf(end);
  if (start < 0 || stop < start) {
    throw new Error(`${rel} is missing markers for ${id}`);
  }
  const next = `${text.slice(0, start + begin.length)}\n${body.trim()}\n${text.slice(stop)}`;
  if (next !== text) {
    if (check) {
      console.error(`stale generated section ${id} in ${rel}`);
      process.exitCode = 1;
    } else {
      writeFileSync(path, next.endsWith("\n") ? next : `${next}\n`);
    }
  }
}

function writeFragment(name, body) {
  const path = join(generatedDir, name);
  const next = body.endsWith("\n") ? body : `${body}\n`;
  if (check) {
    const current = readFileSync(path, "utf8").replace(/\r\n/g, "\n");
    if (current !== next) {
      console.error(`stale docs/generated/${name}`);
      process.exitCode = 1;
    }
  } else {
    writeFileSync(path, next);
  }
}

function main() {
  const profiles = parseProfiles(repoRoot);
  const optIn = parseOptIn(repoRoot);
  const tools = parseTools(repoRoot);
  const reads = scanEnvReads(repoRoot);
  const unclassified = [...reads.keys()].filter((name) => !visibilityOf(name)).sort();
  if (unclassified.length) {
    console.error(`unclassified env vars: ${unclassified.join(", ")}`);
    process.exit(1);
  }
  if (tools.length !== profiles.full.length + optIn.size) {
    console.error(`tool count ${tools.length} != full ${profiles.full.length} + opt-in ${optIn.size}`);
    process.exit(1);
  }
  const limits = parseLimits(repoRoot);
  for (const [key, value] of Object.entries(limits)) {
    if (!value) {
      console.error(`failed to parse limit ${key}`);
      process.exit(1);
    }
  }
  const codes = parseNamedCodes(repoRoot);
  const challenges = parseChallenges(repoRoot);
  const schemas = specSchemas(repoRoot, tools, optIn);
  const fragments = {
    "profile-summary.md": profileSummary(profiles),
    "profile-counts.md": profileCounts(profiles, optIn),
    "tools-reference.md": toolsBody(tools, profiles, optIn),
    "failure-codes.md": failureTable(codes, FAILURE_ACTION),
    "challenges.md": challengeTable(challenges),
    "limits.md": limitsText(limits),
    "env-public.md": envTable(reads, "public"),
    "env-internal.md": envTable(reads, "internal"),
    "spec-responses.md": schemas.response,
    "spec-tools.md": schemas.params,
  };
  if (!check) mkdirSync(generatedDir, { recursive: true });
  for (const [name, body] of Object.entries(fragments)) writeFragment(name, body.trim() + "\n");

  const use = (name) => fragments[name].trim();
  splice("README.md", "profile-summary", use("profile-summary.md"));
  splice("docs/index.md", "profile-summary", use("profile-summary.md"));
  splice("docs/quick-start.md", "profile-summary", use("profile-summary.md"));
  splice("docs/why-occam.md", "profile-summary", use("profile-summary.md"));
  splice("docs/install.md", "profile-summary", use("profile-summary.md"));
  splice("llms.txt", "profile-summary", use("profile-summary.md"));
  splice("skills/occam/SKILL.md", "profile-summary", use("profile-summary.md"));
  splice("docs/tools-reference.md", "profile-counts", use("profile-counts.md"));
  splice("docs/tools-reference.md", "tools", use("tools-reference.md"));
  splice("docs/failure-codes.md", "failures", `${use("failure-codes.md")}\n\n${use("challenges.md")}`);
  splice("docs/configuration.md", "env-public", `${use("limits.md")}\n\n${use("env-public.md")}`);
  splice("docs/concepts.md", "limits", use("limits.md"));
  splice("AGENTS.md", "env-internal", use("env-internal.md"));
  splice("MCP_API_SPEC.md", "spec-tools", use("spec-tools.md"));
  splice("MCP_API_SPEC.md", "spec-responses", use("spec-responses.md"));
  splice("MCP_API_SPEC.md", "limits", use("limits.md"));

  if (process.exitCode) return;
  console.log(check ? "generate: OK" : `generate: wrote ${Object.keys(fragments).length} fragments`);
}

main();
