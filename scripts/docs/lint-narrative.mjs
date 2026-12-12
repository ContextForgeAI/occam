/**
 * Phase-2 doc gates: generated freshness, page budget, default-profile examples,
 * forbidden claims, skill copy. Forbidden docs/ directories are detected and
 * enforced only when page-budget.json sets enforceForbiddenDocDirs (phase 3).
 */
import { spawnSync } from "node:child_process";
import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import { dirname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));

const READER_TOOLS = new Set([
  "occam",
  "occam_client_capabilities",
  "occam_search",
  "occam_digest",
  "occam_map",
  "occam_crawl",
]);

const FORBIDDEN_CLAIM = [
  { id: "global-success", pattern: /works on 95%\s+of all websites/i },
  { id: "browser-megabytes", pattern: /20\s*MB with browser/i },
  { id: "universal-bypass", pattern: /bypasses cookie\/login walls universally/i },
  { id: "aot-boast", pattern: /\bAOT-compatible\b/i },
  { id: "tokens-equal-quality", pattern: /token reduction\s*=\s*quality/i },
];

function stripRegions(text, pattern) {
  return text.replace(pattern, "");
}

function outsideAdvanced(text) {
  return stripRegions(text, /<!--\s*advanced:[^>]*-->[\s\S]*?<!--\s*\/advanced:[^>]*-->/g, "");
}

function fences(text) {
  const blocks = [];
  const re = /```[\s\S]*?```/g;
  for (const match of text.matchAll(re)) blocks.push(match[0]);
  return blocks.join("\n");
}

function toolNames(text) {
  return [...text.matchAll(/\boccam(?:_[a-z0-9_]+)?\b/g)].map((match) => match[0]);
}

function navFiles(repoRoot) {
  const lines = readFileSync(join(repoRoot, "mkdocs.yml"), "utf8").split(/\r?\n/);
  const files = [];
  let inNav = false;
  for (const line of lines) {
    if (!inNav) {
      if (line === "nav:") inNav = true;
      continue;
    }
    if (line && !line.startsWith(" ")) break;
    const match = line.match(/:\s*([A-Za-z0-9_./-]+\.md)\s*$/);
    if (match) files.push(`docs/${match[1]}`);
  }
  return files;
}

export function checkNarrative(repoRoot) {
  const errors = [];
  const budget = JSON.parse(readFileSync(join(here, "page-budget.json"), "utf8"));
  const narrative = new Set(budget.narrative);

  const generate = spawnSync(process.execPath, [join(here, "generate.mjs"), "--check"], {
    cwd: repoRoot,
    encoding: "utf8",
  });
  if (generate.status !== 0) {
    errors.push(`scripts/docs/generate.mjs --check failed: ${(generate.stderr || generate.stdout || "").trim()}`);
  }

  const skill = spawnSync(process.execPath, [join(here, "sync-skill.mjs"), "--check"], {
    cwd: repoRoot,
    encoding: "utf8",
  });
  if (skill.status !== 0) {
    errors.push((skill.stderr || skill.stdout || "skill copy drift").trim());
  }

  const nav = navFiles(repoRoot);
  const navNarrative = nav.filter(
    (path) => !path.startsWith("docs/adr/") && !path.startsWith("docs/architecture/"),
  );
  const missing = [...narrative].filter((path) => !navNarrative.includes(path));
  const extra = navNarrative.filter((path) => !narrative.has(path));
  if (missing.length || extra.length || navNarrative.length !== narrative.size) {
    errors.push(
      `mkdocs narrative nav must match scripts/docs/page-budget.json. missing=${missing.join(",") || "-"} extra=${extra.join(",") || "-"}`,
    );
  }
  if (navNarrative.length > narrative.size) {
    errors.push(`narrative page budget is ${narrative.size}; nav lists ${navNarrative.length}`);
  }

  const index = readFileSync(join(repoRoot, "docs/index.md"), "utf8");
  for (const path of narrative) {
    if (path === "docs/index.md") continue;
    const base = path.slice("docs/".length);
    if (!index.includes(`(${base})`) && !index.includes(`(${base}#`)) {
      errors.push(`docs/index.md does not link narrative page ${base}`);
    }
  }

  const exampleFiles = [
    "README.md",
    "llms.txt",
    "MCP_API_SPEC.md",
    ...budget.narrative,
  ];
  const skillRoot = join(repoRoot, "skills/occam");
  const walk = (dir) => {
    for (const entry of readdirSync(dir, { withFileTypes: true })) {
      const full = join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else if (entry.name.endsWith(".md")) exampleFiles.push(relative(repoRoot, full).replaceAll("\\", "/"));
    }
  };
  walk(skillRoot);

  for (const rel of exampleFiles) {
    const text = readFileSync(join(repoRoot, rel), "utf8");
    const visible = outsideAdvanced(stripRegions(text, /<!--\s*gen:[^>]*-->[\s\S]*?<!--\s*\/gen:[^>]*-->/g));
    for (const name of toolNames(fences(visible))) {
      if (!READER_TOOLS.has(name)) {
        errors.push(`${rel}: example calls \`${name}\`, which is not on the default reader profile`);
      }
    }
    for (const rule of FORBIDDEN_CLAIM) {
      if (rule.pattern.test(visible)) errors.push(`${rel}: forbidden claim ${rule.id}`);
    }
  }

  const countFiles = ["README.md", "docs/index.md", "llms.txt", "docs/quick-start.md", "docs/why-occam.md"];
  const handCount = /\b(?:11|14|15|18)\b[^\n]{0,48}\btools?\b|\breader\b[^\n]{0,48}\b(?:11|18)\b|\b18\s+core\s+tools\b/i;
  for (const rel of countFiles) {
    const text = readFileSync(join(repoRoot, rel), "utf8").replace(/\r\n/g, "\n");
    const hand = stripRegions(text, /<!--\s*gen:[^>]*-->[\s\S]*?<!--\s*\/gen:[^>]*-->/g);
    if (handCount.test(hand)) errors.push(`${rel}: tool count must come from a generated include`);
  }

  const readme = readFileSync(join(repoRoot, "README.md"), "utf8").replace(/\r\n/g, "\n");
  const readmeLines = readme.endsWith("\n") ? readme.split("\n").length - 1 : readme.split("\n").length;
  if (readmeLines > budget.readmeMaxLines) {
    errors.push(`README.md is ${readmeLines} lines; budget is ${budget.readmeMaxLines}`);
  }

  if (budget.enforceForbiddenDocDirs) {
    for (const dir of budget.forbiddenDocDirs) {
      const full = join(repoRoot, dir);
      if (existsSync(full) && statSync(full).isDirectory()) {
        errors.push(`${dir} is forbidden under the public docs tree (phase 3)`);
      }
    }
  }

  return errors;
}

function main() {
  const repoRoot = join(here, "..", "..");
  const errors = checkNarrative(repoRoot);
  if (errors.length) {
    console.error(`narrative-lint: FAILED (${errors.length})`);
    for (const error of errors) console.error(`  - ${error}`);
    process.exit(1);
  }
  console.log("narrative-lint: OK");
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) main();
