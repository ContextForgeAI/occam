/**
 * Unified `occam <subcommand>` map — data only.
 * @typedef {'node'|'shell'|'powershell'|'internal'} DelegateKind
 * @typedef {{
 *   name: string,
 *   aliases?: string[],
 *   summary: string,
 *   delegate: DelegateKind,
 *   script?: string,
 *   internalAction?: string,
 *   registryId?: string,
 *   passthrough?: boolean,
 * }} CliSubcommand
 */

/** @type {CliSubcommand[]} */
export const CLI_SUBCOMMANDS = [
  {
    name: "doctor",
    summary: "Health check — runtime, browser, web safety (use --verbose for detail)",
    delegate: "shell",
    script: "occam-doctor",
    registryId: "occam-doctor",
    passthrough: true,
  },
  {
    name: "install-workers",
    summary: "Install/repair workers npm deps (HTTP extract); --with-browser for Playwright",
    delegate: "node",
    script: "occam-install-workers.mjs",
    registryId: "occam-install-workers",
    passthrough: true,
  },
  {
    name: "onboard",
    aliases: ["settings"],
    summary: "Profile wizard → ~/.occam/onboard.json + MCP snippet",
    delegate: "node",
    script: "occam-onboard.mjs",
    registryId: "occam-onboard",
    passthrough: true,
  },
  {
    name: "connect",
    summary: "Detect MCP hosts/runtimes and auto-connect validated hosts",
    delegate: "node",
    script: "occam-connect.mjs",
    registryId: "occam-connect",
    passthrough: true,
  },
  {
    name: "disconnect",
    summary: "Remove only Occam-managed registrations from AI/MCP hosts",
    delegate: "node",
    script: "occam-disconnect.mjs",
    registryId: "occam-disconnect",
    passthrough: true,
  },
  {
    name: "uninstall",
    summary: "Preview or remove this release install without deleting state by default",
    delegate: "node",
    script: "occam-uninstall.mjs",
    registryId: "occam-uninstall",
    passthrough: true,
  },
  {
    name: "help",
    summary: "CLI catalog and command detail",
    delegate: "node",
    script: "occam-help.mjs",
    registryId: "occam-help",
    passthrough: true,
  },
  {
    name: "refresh",
    aliases: ["restart"],
    summary: "Stop MCP host processes + re-run doctor",
    delegate: "node",
    script: "occam-refresh-host.mjs",
    registryId: "occam-refresh-host",
    passthrough: true,
  },
  {
    name: "smoke",
    summary: "stdio MCP smoke — default profile tools/list + occam",
    delegate: "node",
    script: "hermes-smoke.mjs",
    registryId: "hermes-smoke",
    passthrough: true,
  },
  {
    name: "update",
    summary: "Update install when a newer release exists (idempotent; --force reinstall)",
    delegate: "internal",
    internalAction: "update",
  },
  {
    name: "session",
    summary: "Session profiles — init, list, import, export-state",
    delegate: "node",
    script: "occam-session.mjs",
    registryId: "occam-session",
    passthrough: true,
  },
  {
    name: "snippet",
    summary: "Paste-ready MCP JSON for OCCAM_HOME",
    delegate: "node",
    script: "lib/print-mcp-snippet.mjs",
    registryId: "print-mcp-snippet",
    passthrough: true,
  },
  {
    name: "skill",
    summary: "Install portable occam skill for any agent harness",
    delegate: "node",
    script: "occam-skill-install.mjs",
    registryId: "occam-skill-install",
    passthrough: true,
  },
  {
    name: "control",
    summary: "Interactive operator menu (soft TUI)",
    delegate: "internal",
    internalAction: "control",
  },
  {
    name: "status",
    summary: "Install summary — version, onboard, optional update",
    delegate: "internal",
    internalAction: "status",
  },
  {
    name: "contract",
    aliases: ["version-surface"],
    summary: "Public MCP tools/list contract + version-surface fingerprint",
    delegate: "node",
    script: "check-public-mcp-contract.mjs",
    registryId: "check-public-mcp-contract",
    passthrough: true,
  },
  {
    name: "chat",
    summary: "Experimental local chat — Ollama + Occam web tools",
    delegate: "node",
    script: "occam-chat.mjs",
    registryId: "occam-chat",
    passthrough: true,
  },
  {
    name: "read",
    summary: "Read one live URL as Markdown (occam facade, default profile)",
    delegate: "node",
    script: "occam-read.mjs",
    registryId: "occam-read",
    passthrough: true,
  },
  {
    name: "search",
    summary: "Search the open web (occam_search; local SearXNG if JSON answers, else duckduckgo+mojeek+bing)",
    delegate: "node",
    script: "occam-search.mjs",
    registryId: "occam-search",
    passthrough: true,
  },
  {
    name: "digest",
    summary: "Research several URLs (occam_digest)",
    delegate: "node",
    script: "occam-digest.mjs",
    registryId: "occam-digest",
    passthrough: true,
  },
  {
    name: "pack",
    summary: "Build a context pack (task + sources + budget + excerpts + omissions)",
    delegate: "node",
    script: "occam-pack.mjs",
    registryId: "occam-pack",
    passthrough: true,
  },
  {
    name: "research",
    summary: "Bounded site research (map then transcode under URL/page/time/byte budgets)",
    delegate: "node",
    script: "occam-research.mjs",
    registryId: "occam-research",
    passthrough: true,
  },
  {
    name: "brief",
    summary: "Docs change brief (re-read URLs; unchanged vs changed vs failed)",
    delegate: "node",
    script: "occam-brief.mjs",
    registryId: "occam-brief",
    passthrough: true,
  },
  {
    name: "cite",
    summary: "Citation inspector (claim + URL → retrieved blocks; you judge support)",
    delegate: "node",
    script: "occam-cite.mjs",
    registryId: "occam-cite",
    passthrough: true,
  },
];

/** @param {string} name */
export function findSubcommand(name) {
  const key = name.trim().toLowerCase();
  return CLI_SUBCOMMANDS.find(
    (row) =>
      row.name === key || row.aliases?.some((alias) => alias.toLowerCase() === key),
  );
}

/** @returns {string} */
export function formatSubcommandUsage() {
  const lines = ["occam — unified Occam operator CLI", "", "Usage:", "  occam                  Open control menu (TTY)", "  occam <command> [args]", ""];
  lines.push("Commands:");
  for (const row of CLI_SUBCOMMANDS) {
    const alias = row.aliases?.length ? ` (${row.aliases.join(", ")})` : "";
    lines.push(`  ${row.name.padEnd(10)} ${row.summary}${alias}`);
  }
  lines.push(
    "",
    "Global flags: --json, --help, -h, --version, -V",
    "Env: OCCAM_HOME (optional). The install puts `occam` on PATH via ~/.local/bin.",
  );
  return lines.join("\n");
}
