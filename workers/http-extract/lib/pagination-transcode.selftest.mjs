import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { mkdtempSync, rmSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

// Transcode path: http-extract emits `pagination` from the raw HTML (before Readability mutates it),
// only when a next page is found. Runs on the frozen fixture via --html-file — no network.
const here = dirname(fileURLToPath(import.meta.url));
const worker = join(here, "..", "extract.mjs");
const golden = join(here, "..", "..", "..", "benchmarks", "l0-gate", "fixtures", "golden");
const listUrl = "https://www.kufar.by/l/r~minsk/videokarty?query=rtx%203060";

const tmp = mkdtempSync(join(tmpdir(), "pagination-transcode-"));
try {
  const overlay = join(tmp, "overlay.json");
  writeFileSync(overlay, JSON.stringify({
    schema_version: "1.0",
    id: "kufar.by",
    hosts: ["kufar.by"],
    extract: { contentSelectors: ["main"] },
    pagination: {
      next: {
        selector: "script#__NEXT_DATA__",
        attr: "json",
        path: "props.initialState.listing.pagination[label=next].token",
        param: "cursor",
      },
    },
  }));

  const run = (htmlFile, finalUrl, extra = []) => {
    const r = spawnSync(process.execPath, [worker, finalUrl, `--html-file=${htmlFile}`, `--final-url=${finalUrl}`, ...extra], {
      encoding: "utf8",
      env: { ...process.env, OCCAM_HTTP_DAEMON: "0" },
    });
    const line = r.stdout.trim().split("\n").pop();
    return JSON.parse(line);
  };

  const p1 = run(join(golden, "kufar-listing-p1.html"), listUrl, [`--playbook-overlay-soft=${overlay}`]);
  assert.equal(p1.ok, true, JSON.stringify(p1).slice(0, 300));
  assert.equal(p1.pagination?.source, "playbook");
  assert.ok(new URL(p1.pagination.next_url).searchParams.get("cursor").startsWith("eyJ0Ijoi"));
  assert.ok(!p1.markdown.includes("cursor="), "pagination must not leak into markdown");

  const p2 = run(join(golden, "kufar-listing-p2.html"), listUrl, [`--playbook-overlay-soft=${overlay}`]);
  assert.equal(p2.ok, true);
  assert.equal("pagination" in p2, false, "no next page → key omitted");

  // Generic rel=next on a host without a playbook
  const relHtml = join(tmp, "rel.html");
  writeFileSync(relHtml, `<!doctype html><html><head><title>List</title><link rel="next" href="/list?page=2"></head><body><main><h1>Results</h1>${"<p>Item description text for the listing page.</p>".repeat(12)}</main></body></html>`);
  const rel = run(relHtml, "https://listing.example.org/list?page=1");
  assert.equal(rel.ok, true);
  assert.deepEqual(rel.pagination, { next_url: "https://listing.example.org/list?page=2", source: "rel_next" });
  assert.equal(rel.warnings, undefined);

  // Without an overlay (playbook_policy=off), p1 has no rel=next and must not emit pagination
  const offP1 = run(join(golden, "kufar-listing-p1.html"), listUrl);
  assert.equal(offP1.ok, true);
  assert.equal("pagination" in offP1, false);

  // Cross-origin next link surfaces pagination_cross_origin in warnings[]
  const crossHtml = join(tmp, "cross.html");
  writeFileSync(crossHtml, `<!doctype html><html><head><title>List</title><link rel="next" href="https://evil.example.net/list?page=2"></head><body><main><h1>Results</h1>${"<p>Item description text for the listing page.</p>".repeat(12)}</main></body></html>`);
  const cross = run(crossHtml, "https://listing.example.org/list?page=1");
  assert.equal(cross.ok, true);
  assert.equal("pagination" in cross, false);
  assert.deepEqual(cross.warnings, ["pagination_cross_origin"]);

  // Self-loop next link surfaces pagination_self_loop in warnings[]
  const loopHtml = join(tmp, "loop.html");
  writeFileSync(loopHtml, `<!doctype html><html><head><title>List</title><link rel="next" href="https://listing.example.org/list?page=1"></head><body><main><h1>Results</h1>${"<p>Item description text for the listing page.</p>".repeat(12)}</main></body></html>`);
  const loop = run(loopHtml, "https://listing.example.org/list?page=1");
  assert.equal(loop.ok, true);
  assert.equal("pagination" in loop, false);
  assert.deepEqual(loop.warnings, ["pagination_self_loop"]);

  // Playbook overlay pointing to missing JSON selector surfaces pagination_source_unresolved
  const badOverlay = join(tmp, "bad-overlay.json");
  writeFileSync(badOverlay, JSON.stringify({
    schema_version: "1.0",
    id: "listing.example.org",
    hosts: ["listing.example.org"],
    extract: { contentSelectors: ["main"] },
    pagination: { next: { selector: "script#MISSING", attr: "json", path: "next", param: "cursor" } },
  }));
  const unresolved = run(relHtml, "https://listing.example.org/list?page=1", [`--playbook-overlay-soft=${badOverlay}`]);
  assert.equal(unresolved.ok, true);
  assert.equal("pagination" in unresolved, false);
  assert.deepEqual(unresolved.warnings, ["pagination_source_unresolved"]);
} finally {
  rmSync(tmp, { recursive: true, force: true });
}

console.log("pagination-transcode.selftest: OK");
