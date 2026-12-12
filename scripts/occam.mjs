#!/usr/bin/env node
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { runControlLoop } from "./lib/operator/control-loop.mjs";
import { dispatchSubcommand } from "./lib/operator/occam-cli-dispatch.mjs";
import {
  CLI_SUBCOMMANDS,
  findSubcommand,
  formatSubcommandUsage,
} from "./lib/operator/occam-cli-subcommands.mjs";
import { runControlAction, showStatus } from "./lib/operator/control-actions.mjs";
import { readInstalledVersion } from "./lib/operator/update-check.mjs";

const scriptDir = dirname(fileURLToPath(import.meta.url));
const defaultHome = process.env.OCCAM_HOME?.trim() || join(scriptDir, "..");
process.env.OCCAM_HOME = defaultHome;

/**
 * @param {string[]} argv
 */
function parseGlobalArgs(argv) {
  const args = [...argv];
  let json = false;
  let help = false;
  let version = false;

  while (args[0]?.startsWith("-")) {
    const flag = args.shift();
    if (flag === "--json") {
      json = true;
    } else if (flag === "-h" || flag === "--help") {
      help = true;
    } else if (flag === "--version" || flag === "-V") {
      version = true;
    } else {
      break;
    }
  }

  return { json, help, version, args };
}

/**
 * @param {{ json: boolean }} opts
 */
function printUsage(opts) {
  const text = formatSubcommandUsage();
  if (opts.json) {
    console.log(JSON.stringify({ usage: text, commands: CLI_SUBCOMMANDS.map((c) => c.name) }, null, 2));
    return;
  }

  console.log(text);
}

async function main() {
  const { json, help, version, args } = parseGlobalArgs(process.argv.slice(2));

  if (version && args.length === 0) {
    const installedVersion = readInstalledVersion(defaultHome);
    if (json) {
      console.log(JSON.stringify({ version: installedVersion }, null, 2));
    } else {
      console.log(installedVersion);
    }
    process.exit(0);
  }

  if (help && args.length === 0) {
    printUsage({ json });
    process.exit(0);
  }

  const subName = args[0]?.toLowerCase();
  const passthrough = args.slice(1);

  if (!subName) {
    if (process.stdin.isTTY && !json && process.env.CI !== "1" && process.env.CI !== "true") {
      process.exit(await runControlLoop(defaultHome));
    }

    printUsage({ json });
    process.exit(1);
  }

  const sub = findSubcommand(subName);
  if (sub && (passthrough.includes("--help") || passthrough.includes("-h") || help)) {
    console.log(`occam ${sub.name} — ${sub.summary}`);
    console.log(`Usage: occam ${sub.name} [--help]`);
    process.exit(0);
  }
  if (!sub) {
    if (json) {
      console.log(JSON.stringify({ error: `unknown command: ${subName}` }, null, 2));
    } else {
      console.error(`error: unknown command '${subName}'`);
      printUsage({ json: false });
    }
    process.exit(1);
  }

  if (sub.delegate === "internal") {
    if (sub.internalAction === "control") {
      process.exit(await runControlLoop(defaultHome, { json }));
    }

    if (sub.internalAction === "status") {
      const status = await showStatus(defaultHome);
      if (json) {
        console.log(JSON.stringify(status.data ?? status, null, 2));
      } else {
        console.log(status.message);
        if (status.data?.update) {
          console.log(status.data.update.upgradeHint);
        }
      }
      // Prefer exitCode over process.exit — Windows Node+fetch can assert in libuv on hard exit.
      process.exitCode = status.ok ? 0 : 1;
      return;
    }

    if (sub.internalAction === "update") {
      const result = await runControlAction("update", defaultHome, {
        args: passthrough,
      });
      if (json) {
        console.log(JSON.stringify(result.data ?? result, null, 2));
      } else {
        console.log(result.message);
      }
      process.exitCode = result.ok ? 0 : 1;
      return;
    }

    console.error(`error: unhandled internal action ${sub.internalAction}`);
    process.exit(1);
  }

  const forwarded = json ? ["--json", ...passthrough] : passthrough;
  const code = dispatchSubcommand(sub, defaultHome, forwarded);
  process.exit(code);
}

main().catch((err) => {
  console.error(err instanceof Error ? err.message : err);
  process.exit(1);
});
