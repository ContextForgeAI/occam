#!/usr/bin/env node
/**
 * Copy skills/occam/ onto packages/occam-skill/skill/.
 *   node scripts/docs/sync-skill.mjs
 *   node scripts/docs/sync-skill.mjs --check
 */
import { cpSync, existsSync, mkdirSync, readdirSync, readFileSync, rmSync, statSync } from "node:fs";
import { dirname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";

const repoRoot = join(dirname(fileURLToPath(import.meta.url)), "..", "..");
const source = join(repoRoot, "skills", "occam");
const target = join(repoRoot, "packages", "occam-skill", "skill");
const check = process.argv.includes("--check");

function files(root, base = root, out = []) {
  for (const entry of readdirSync(root, { withFileTypes: true })) {
    const full = join(root, entry.name);
    if (entry.isDirectory()) files(full, base, out);
    else out.push(relative(base, full).replaceAll("\\", "/"));
  }
  return out.sort();
}

function sameTree() {
  if (!existsSync(target)) return false;
  const left = files(source);
  const right = files(target);
  if (left.join("\n") !== right.join("\n")) return false;
  return left.every((rel) => readFileSync(join(source, rel)).equals(readFileSync(join(target, rel))));
}

if (sameTree()) {
  console.log("skill-sync: OK");
} else if (check) {
  console.error("skill-sync: packages/occam-skill/skill is not a copy of skills/occam");
  process.exit(1);
} else {
  rmSync(target, { recursive: true, force: true });
  mkdirSync(dirname(target), { recursive: true });
  cpSync(source, target, { recursive: true });
  if (!statSync(target).isDirectory() || !sameTree()) {
    console.error("skill-sync: copy failed");
    process.exit(1);
  }
  console.log("skill-sync: copied skills/occam");
}
