#!/usr/bin/env node
/**
 * Hermes / generic MCP host smoke — subprocess stdio MCP.
 * Usage: node scripts/hermes-smoke.mjs [--probe]
 * Default: product profile (reader), tools/list, call `occam`.
 * `--probe`: previous full-profile tools/list + `occam_probe` check.
 * Exit 0 on PASS, 1 on FAIL. JSON report on stdout (last line).
 */
import { spawn } from "node:child_process";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const root = process.env.OCCAM_HOME?.trim() || join(scriptDir, "..");
const PROBE_URL = "https://developer.mozilla.org/en-US/docs/Web/JavaScript/Guide";
const REQUEST_TIMEOUT_MS = 60_000;
const EXPECTED_CORE_TOOLS = 16;

/** Core catalog names: `occam` plus every `occam_*` (cascade is not `occam_`). */
function isCoreOccamToolName(name) {
  return typeof name === "string" && (name === "occam" || name.startsWith("occam_"));
}

class McpStdioClient {
  #proc;
  #buffer = "";
  #pending = new Map();
  #id = 1;

  constructor(proc) {
    this.#proc = proc;
    proc.stdout.on("data", (chunk) => this.#onData(chunk.toString()));
    proc.stderr.on("data", () => {});
  }

  #sendLine(obj) {
    this.#proc.stdin.write(`${JSON.stringify(obj)}\n`);
  }

  #onData(chunk) {
    this.#buffer += chunk;
    for (;;) {
      const nl = this.#buffer.indexOf("\n");
      if (nl === -1) break;
      const line = this.#buffer.slice(0, nl).trim();
      this.#buffer = this.#buffer.slice(nl + 1);
      if (!line) continue;
      let msg;
      try {
        msg = JSON.parse(line);
      } catch {
        continue;
      }
      if (msg.id != null && this.#pending.has(msg.id)) {
        const { resolve, reject } = this.#pending.get(msg.id);
        this.#pending.delete(msg.id);
        if (msg.error) reject(new Error(JSON.stringify(msg.error)));
        else resolve(msg.result);
      }
    }
  }

  notify(method, params = {}) {
    this.#sendLine({ jsonrpc: "2.0", method, params });
  }

  request(method, params = {}) {
    const id = this.#id++;
    this.#sendLine({ jsonrpc: "2.0", id, method, params });
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        if (this.#pending.has(id)) {
          this.#pending.delete(id);
          reject(new Error(`MCP timeout ${REQUEST_TIMEOUT_MS}ms: ${method}`));
        }
      }, REQUEST_TIMEOUT_MS);
      this.#pending.set(id, {
        resolve: (v) => {
          clearTimeout(timer);
          resolve(v);
        },
        reject: (e) => {
          clearTimeout(timer);
          reject(e);
        },
      });
    });
  }

  close() {
    this.#proc.stdin.end();
  }
}

function parseToolJson(result) {
  const text = result?.content?.find((c) => c.type === "text")?.text;
  if (!text) return { parsed: null, raw: result };
  try {
    return { parsed: JSON.parse(text), raw: text };
  } catch {
    return { parsed: null, raw: text };
  }
}

async function main() {
  const probeMode = process.argv.includes("--probe");
  const report = {
    ok: false,
    startedAt: new Date().toISOString(),
    occamHome: root,
    profile: probeMode ? "full" : "reader",
    steps: {},
    errors: [],
  };

  const childEnv = {
    ...process.env,
    OCCAM_HOME: root,
    Logging__LogLevel__Default: "None",
    WT_OCCAM_BANNER: "0",
  };
  if (probeMode) {
    // Full core catalog under OCCAM_PROFILE=full (product default is reader=6).
    childEnv.OCCAM_PROFILE = process.env.OCCAM_PROFILE?.trim() || "full";
  } else {
    delete childEnv.OCCAM_PROFILE;
  }

  const launcher = join(root, "scripts", "launch-mcp-host.mjs");
  const proc = spawn(process.execPath, [launcher], {
    cwd: root,
    env: childEnv,
    stdio: ["pipe", "pipe", "pipe"],
  });

  const client = new McpStdioClient(proc);
  const killTimer = setTimeout(() => proc.kill(), 120_000);

  try {
    await client.request("initialize", {
      protocolVersion: "2024-11-05",
      capabilities: {},
      clientInfo: { name: "hermes-smoke", version: "1.0" },
    });
    client.notify("notifications/initialized");

    const toolsResult = await client.request("tools/list", {});
    const allTools = toolsResult?.tools ?? [];
    const occamTools = allTools.filter((t) => isCoreOccamToolName(t.name));
    report.steps.toolsList = {
      total: allTools.length,
      occamCount: occamTools.length,
      size: allTools.length,
      names: occamTools.map((t) => t.name).sort(),
    };
    report.toolListSize = allTools.length;

    if (probeMode) {
      if (occamTools.length !== EXPECTED_CORE_TOOLS) {
        report.errors.push(
          `expected ${EXPECTED_CORE_TOOLS} core Occam tools (occam + occam_*), got ${occamTools.length}`,
        );
      }

      const probeResult = parseToolJson(
        await client.request("tools/call", {
          name: "occam_probe",
          arguments: { url: PROBE_URL },
        }),
      );
      report.steps.probe = {
        url: PROBE_URL,
        ok: probeResult.parsed?.ok === true,
        failureCode: probeResult.parsed?.failure?.code ?? probeResult.parsed?.failureCode ?? null,
        suggestedNextTool: probeResult.parsed?.agentHints?.suggestedNextTool ?? null,
        pageClass: probeResult.parsed?.classification?.pageClass ?? null,
      };
      report.okResult = report.steps.probe.ok;
      report.failureCode = report.steps.probe.failureCode;

      if (!probeResult.parsed?.ok) {
        report.errors.push(`occam_probe failed: ${probeResult.raw}`);
      }
      if (!probeResult.parsed?.agentHints?.suggestedNextTool) {
        report.errors.push("occam_probe missing agentHints.suggestedNextTool");
      }
    } else {
      if (!occamTools.some((t) => t.name === "occam")) {
        report.errors.push("default profile tools/list is missing occam");
      }
      if (occamTools.some((t) => t.name === "occam_probe")) {
        report.errors.push("default profile unexpectedly exposes occam_probe");
      }

      const readResult = parseToolJson(
        await client.request("tools/call", {
          name: "occam",
          arguments: { url: PROBE_URL },
        }),
      );
      const failureCode = readResult.parsed?.failure?.code ?? readResult.parsed?.failureCode ?? null;
      report.steps.occam = {
        url: PROBE_URL,
        ok: readResult.parsed?.ok === true,
        failureCode,
        toolListSize: allTools.length,
      };
      report.callOk = readResult.parsed?.ok === true;
      report.failureCode = failureCode;

      if (readResult.parsed == null || typeof readResult.parsed.ok !== "boolean") {
        report.errors.push(`occam returned no structured result: ${readResult.raw}`);
      } else if (readResult.parsed.ok !== true) {
        report.errors.push(`occam failed: ${failureCode ?? "missing failure.code"}`);
      }
    }

    report.ok = report.errors.length === 0;
    report.finishedAt = new Date().toISOString();
    const quiet =
      process.argv.includes("--quiet") ||
      process.env.OCCAM_INSTALL_QUIET === "1" ||
      process.env.OCCAM_INSTALL_QUIET === "true";
    if (quiet) {
      if (!report.ok) console.error(JSON.stringify(report));
    } else {
      console.log(JSON.stringify(report));
    }
    process.exit(report.ok ? 0 : 1);
  } catch (err) {
    report.errors.push(String(err?.message ?? err));
    report.finishedAt = new Date().toISOString();
    console.log(JSON.stringify(report));
    process.exit(1);
  } finally {
    clearTimeout(killTimer);
    client.close();
    proc.kill();
  }
}

main();
