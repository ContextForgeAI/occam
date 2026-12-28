#!/usr/bin/env node
/**
 * Honest token-budget comparison on a small documentation corpus.
 *
 * Arms, all starting from the same live Occam extract:
 *   full     — occam read, no budget
 *   occam    — occam read --focus TASK --max-tokens N
 *   head     — prefix of the full Markdown whose o200k_base count is <= N
 *
 * A smaller token count is not a quality score. A miss is reported as a miss.
 *
 *   $env:OCCAM_HOME = "<install or repo>"
 *   node scripts/bench/token-budget-docs.mjs
 */
import { spawn } from "node:child_process";
import fs from "node:fs";
import { createRequire } from "node:module";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const root = join(here, "../..");
const require = createRequire(join(here, "package.json"));
const { get_encoding } = require("tiktoken");

const CORPUS = join(root, "corpora/token-budget-docs.jsonl");
const OUT_DIR = join(root, "artifacts", `token-budget-docs-${new Date().toISOString().slice(0, 10)}`);
const BUDGETS = [128, 512, 1500];
const o200k = get_encoding("o200k_base");
const cl100k = get_encoding("cl100k_base");

function tokens(enc, text) {
  return text ? enc.encode(text).length : 0;
}

function heuristicEstimate(text) {
  if (!text) return 0;
  let cost = 0;
  for (const ch of text) {
    const c = ch.codePointAt(0);
    if (c <= 0x7f) cost += 0.25;
    else if (
      (c >= 0x4e00 && c <= 0x9fff) ||
      (c >= 0x3400 && c <= 0x4dbf) ||
      (c >= 0x3040 && c <= 0x30ff) ||
      (c >= 0xac00 && c <= 0xd7a3) ||
      (c >= 0xf900 && c <= 0xfaff)
    ) cost += 1.0;
    else if (c > 0xffff) cost += 1.0;
    else cost += 0.5;
  }
  return Math.max(1, Math.ceil(cost));
}

function headPrefix(text, budget) {
  if (!text) return "";
  if (tokens(o200k, text) <= budget) return text;
  let lo = 0;
  let hi = text.length;
  while (lo < hi) {
    const mid = Math.ceil((lo + hi) / 2);
    if (tokens(o200k, text.slice(0, mid)) <= budget) lo = mid;
    else hi = mid - 1;
  }
  return text.slice(0, lo);
}

function containsMarker(text, marker) {
  return (text || "").toLowerCase().includes(marker.toLowerCase());
}

function readCorpus() {
  return fs.readFileSync(CORPUS, "utf8")
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean)
    .map((line) => JSON.parse(line));
}

function occamLaunch() {
  const home = process.env.OCCAM_HOME?.trim();
  if (!home) {
    throw new Error("OCCAM_HOME is required");
  }
  return {
    command: process.env.OCCAM_NODE_BIN?.trim() || process.execPath,
    prefix: [join(home, "scripts", "occam.mjs")],
  };
}

function occamRead(url, extraArgs) {
  return new Promise((resolve) => {
    const launch = occamLaunch();
    const child = spawn(launch.command, [...launch.prefix, "read", url, "--json", ...extraArgs], {
      env: process.env,
      windowsHide: true,
    });
    let stdout = "";
    let stderr = "";
    child.stdout.on("data", (chunk) => { stdout += chunk; });
    child.stderr.on("data", (chunk) => { stderr += chunk; });
    child.on("error", (error) => {
      resolve({ code: 1, json: null, stderr: String(error) });
    });
    child.on("close", (code) => {
      try {
        resolve({ code, json: JSON.parse(stdout), stderr });
      } catch {
        resolve({ code, json: null, stderr: stderr || stdout });
      }
    });
  });
}

function summarize(rows) {
  const budgets = {};
  for (const budget of BUDGETS) {
    const slice = rows.filter((row) => row.budget === budget);
    const labeled = slice.filter((row) => row.expect_on_page && row.full_ok && row.full_hit);
    budgets[budget] = {
      n: slice.length,
      labeled: labeled.length,
      occam_hit: labeled.filter((row) => row.occam_hit).length,
      head_hit: labeled.filter((row) => row.head_hit).length,
      occam_wins: labeled.filter((row) => row.occam_hit && !row.head_hit).length,
      head_wins: labeled.filter((row) => row.head_hit && !row.occam_hit).length,
      both_hit: labeled.filter((row) => row.occam_hit && row.head_hit).length,
      both_miss: labeled.filter((row) => !row.occam_hit && !row.head_hit).length,
      occam_over_o200k: slice.filter((row) => row.occam_ok && row.occam_o200k > budget).length,
      occam_over_heuristic: slice.filter((row) => row.occam_ok && row.occam_heuristic > budget).length,
    };
  }
  return {
    pages: new Set(rows.map((row) => row.id)).size,
    full_ok: new Set(rows.filter((row) => row.full_ok).map((row) => row.id)).size,
    full_marker: new Set(rows.filter((row) => row.expect_on_page && row.full_hit).map((row) => row.id)).size,
    no_answer_clean: rows.filter((row) => !row.expect_on_page && row.budget === 128 && row.full_ok && !row.full_hit).length,
    budgets,
  };
}

function estimatorReport(samples) {
  const groups = {};
  for (const sample of samples) {
    const key = `${sample.lang}/${sample.kind}`;
    groups[key] ??= [];
    groups[key].push(sample);
  }
  const report = { tokenizer: "tiktoken o200k_base and cl100k_base", estimator: "heuristic-unicode-v1", groups: {} };
  for (const [key, items] of Object.entries(groups)) {
    const rows = items.map((item) => {
      const o = tokens(o200k, item.markdown);
      const c = tokens(cl100k, item.markdown);
      const h = heuristicEstimate(item.markdown);
      return { o200k: o, cl100k: c, heuristic: h, err_o200k: h - o, err_cl100k: h - c };
    });
    const mean = (field) => rows.reduce((sum, row) => sum + row[field], 0) / rows.length;
    report.groups[key] = {
      n: rows.length,
      mean_o200k: Number(mean("o200k").toFixed(1)),
      mean_heuristic: Number(mean("heuristic").toFixed(1)),
      mean_err_o200k: Number(mean("err_o200k").toFixed(1)),
      mean_err_cl100k: Number(mean("err_cl100k").toFixed(1)),
      undercount_o200k: rows.filter((row) => row.heuristic < row.o200k).length,
      overcount_o200k: rows.filter((row) => row.heuristic > row.o200k).length,
    };
  }
  return report;
}

const pages = readCorpus();
fs.mkdirSync(OUT_DIR, { recursive: true });
const rows = [];
const samples = [];

for (const page of pages) {
  process.stderr.write(`full ${page.id}\n`);
  const full = await occamRead(page.url, []);
  const fullMd = full.json?.ok ? (full.json.markdown || "") : "";
  const fullHit = containsMarker(fullMd, page.marker);
  if (full.json?.ok) {
    samples.push({ id: page.id, lang: page.lang, kind: page.kind, markdown: fullMd });
    fs.writeFileSync(join(OUT_DIR, `${page.id}.full.md`), fullMd);
  }

  for (const budget of BUDGETS) {
    process.stderr.write(`  ${page.id} budget=${budget}\n`);
    const focused = await occamRead(page.url, [`--focus=${page.task}`, `--max-tokens=${budget}`]);
    const occamMd = focused.json?.ok ? (focused.json.markdown || "") : "";
    const headMd = headPrefix(fullMd, budget);
    const row = {
      id: page.id,
      url: page.url,
      lang: page.lang,
      kind: page.kind,
      task: page.task,
      marker: page.marker,
      expect_on_page: page.expect_on_page,
      budget,
      full_ok: Boolean(full.json?.ok),
      full_hit: fullHit,
      full_o200k: tokens(o200k, fullMd),
      full_heuristic: heuristicEstimate(fullMd),
      occam_ok: Boolean(focused.json?.ok),
      occam_hit: containsMarker(occamMd, page.marker),
      occam_o200k: tokens(o200k, occamMd),
      occam_heuristic: heuristicEstimate(occamMd),
      occam_failure: focused.json?.ok ? null : (focused.json?.failure?.code || focused.stderr || `exit ${focused.code}`),
      head_hit: containsMarker(headMd, page.marker),
      head_o200k: tokens(o200k, headMd),
      omitted: focused.json?.omitted || [],
    };
    rows.push(row);
    if (focused.json?.ok) fs.writeFileSync(join(OUT_DIR, `${page.id}.${budget}.md`), occamMd);
  }
}

const summary = summarize(rows);
const estimator = estimatorReport(samples);
fs.writeFileSync(join(OUT_DIR, "results.jsonl"), rows.map((row) => JSON.stringify(row)).join("\n") + "\n");
fs.writeFileSync(join(OUT_DIR, "summary.json"), JSON.stringify({ summary, estimator }, null, 2));
o200k.free();
cl100k.free();
console.log(JSON.stringify({ out: OUT_DIR, summary, estimator }, null, 2));
