/**
 * Production environment-variable reads. Skips selftests, *Tests.cs, and benchmarks.
 * Resolves a const string used as the argument of Get/GetFlag/process.env[CONST]
 * when that const is assigned in the same file.
 */
import { readdirSync, readFileSync, statSync } from "node:fs";
import { extname, join } from "node:path";

const SCAN_DIRS = ["src", "workers", "scripts", "packages"];
const SCAN_EXT = new Set([".cs", ".mjs", ".js", ".sh", ".ps1"]);
const SKIP_DIR = new Set(["node_modules", "obj", ".git", "dist", "coverage", "benchmarks"]);

function walk(root, out) {
  let entries;
  try {
    entries = readdirSync(root, { withFileTypes: true });
  } catch {
    return;
  }
  for (const entry of entries) {
    const full = join(root, entry.name);
    if (entry.name === "bin" && !full.replaceAll("\\", "/").includes("/packages/")) continue;
    if (SKIP_DIR.has(entry.name)) continue;
    if (entry.isDirectory()) walk(full, out);
    else if (SCAN_EXT.has(extname(entry.name).toLowerCase())) out.push(full);
  }
}

function isTestFile(rel) {
  const norm = rel.replaceAll("\\", "/");
  return (
    norm.includes(".selftest.")
    || norm.endsWith("Tests.cs")
    || norm.includes("/tests/")
    || norm.includes("/test/")
    || norm.startsWith("benchmarks/")
  );
}

function lineOf(text, index) {
  return text.slice(0, index).split(/\n/).length;
}

const ENV_NAME = "((?:OCCAM|WT)_[A-Z0-9_]+|PLAYWRIGHT_BROWSERS_PATH)";

function fileConsts(text) {
  const map = new Map();
  const re = new RegExp(
    `(?:const|let)\\s+(?:string\\s+)?([A-Za-z_][A-Za-z0-9_]*)\\s*=\\s*"${ENV_NAME}"`,
    "g",
  );
  for (const match of text.matchAll(re)) map.set(match[1], match[2]);
  return map;
}

/**
 * @returns {Map<string, {file:string, line:number}[]>}
 */
export function scanEnvReads(repoRoot) {
  const files = [];
  for (const dir of SCAN_DIRS) {
    const full = join(repoRoot, dir);
    if (statSync(full, { throwIfNoEntry: false })?.isDirectory()) walk(full, files);
  }
  const globalConsts = new Map();
  for (const file of files) {
    for (const [key, value] of fileConsts(readFileSync(file, "utf8"))) globalConsts.set(key, value);
  }
  /** @type {Map<string, {file:string, line:number}[]>} */
  const reads = new Map();
  const add = (name, file, index, text) => {
    if (!name || !(name.startsWith("OCCAM_") || name.startsWith("WT_") || name === "PLAYWRIGHT_BROWSERS_PATH")) return;
    const rel = file.slice(repoRoot.length + 1).replaceAll("\\", "/");
    if (isTestFile(rel)) return;
    const list = reads.get(name) ?? [];
    list.push({ file: rel, line: lineOf(text, index) });
    reads.set(name, list);
  };

  for (const file of files) {
    const text = readFileSync(file, "utf8");
    const consts = fileConsts(text);
    const patterns = [
      /Environment\.GetEnvironmentVariable\(\s*(?:nameof\()?"([A-Z][A-Z0-9_]+)"/g,
      /(?:GetFlag|GetInt|Get|ResolveBinary|Flag)\(\s*"([A-Z][A-Z0-9_]+)"/g,
      /fallback:\s*"([A-Z][A-Z0-9_]+)"/g,
      /process\.env\.([A-Z][A-Z0-9_]+)/g,
      /process\.env\[\s*['"]([A-Z][A-Z0-9_]+)['"]\s*\]/g,
      /(?:^|[^.\w])env\.((?:OCCAM|WT)_[A-Z0-9_]+|PLAYWRIGHT_BROWSERS_PATH)/g,
      /\$env:([A-Z][A-Z0-9_]+)/g,
      /\$\{?((?:OCCAM|WT)_[A-Z0-9_]+|PLAYWRIGHT_BROWSERS_PATH)\b/g,
    ];
    for (const regex of patterns) {
      for (const match of text.matchAll(regex)) add(match[1], file, match.index ?? 0, text);
    }
    const viaConst = /(?:GetFlag|GetInt|Get|GetEnvironmentVariable|process\.env|env)\s*(?:\(\s*|\[[\s]*)(?:[A-Za-z_][A-Za-z0-9_]*\.)*([A-Za-z_][A-Za-z0-9_]*)/g;
    for (const match of text.matchAll(viaConst)) {
      const name = consts.get(match[1]) ?? globalConsts.get(match[1]);
      if (name) add(name, file, match.index ?? 0, text);
    }
    if (text.includes("process.env[") || text.includes("GetEnvironmentVariable(")) {
      for (const [ident, name] of consts) {
        if (text.split(ident).length > 2) add(name, file, text.indexOf(ident), text);
      }
    }
  }
  return reads;
}
