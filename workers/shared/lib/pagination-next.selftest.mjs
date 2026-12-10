import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { JSDOM } from "jsdom";
import { discoverNextPage } from "./pagination-next.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const golden = join(here, "..", "..", "..", "benchmarks", "l0-gate", "fixtures", "golden");
const listUrl = "https://www.kufar.by/l/r~minsk/videokarty?query=rtx%203060";

function doc(html, url = listUrl) {
  return new JSDOM(html, { url }).window.document;
}

const kufarPagination = {
  next: {
    selector: "script#__NEXT_DATA__",
    attr: "json",
    path: "props.initialState.listing.pagination[label=next].token",
    param: "cursor",
  },
};

// Frozen p1 → next URL carries the cursor token, query preserved
const p1 = readFileSync(join(golden, "kufar-listing-p1.html"), "utf8");
const n1 = discoverNextPage(doc(p1), listUrl, kufarPagination);
assert.equal(n1.result?.source, "playbook");
const next = new URL(n1.result.next_url);
assert.equal(next.origin + next.pathname, "https://www.kufar.by/l/r~minsk/videokarty");
assert.equal(next.searchParams.get("query"), "rtx 3060");
assert.equal(next.searchParams.get("cursor"), "eyJ0IjoiYWJzIiwiZiI6dHJ1ZSwicCI6MiwicGl0IjoiMjk5NDYwODkifQ==");
assert.deepEqual(n1.warnings, []);

// Cursor already present (we are on page 2 asking for page 3) → replaced, not duplicated
const onP2 = `${listUrl}&cursor=OLD`;
const n1b = discoverNextPage(doc(p1, onP2), onP2, kufarPagination);
assert.equal(new URL(n1b.result.next_url).searchParams.getAll("cursor").length, 1);

// Frozen p2 has no next token → no pagination; the generic fallback is NOT consulted
const p2 = readFileSync(join(golden, "kufar-listing-p2.html"), "utf8");
const p2WithRel = p2.replace("<head>", '<head><link rel="next" href="/should-not-be-used">');
assert.equal(discoverNextPage(doc(p2WithRel), listUrl, kufarPagination).result, null);

// Generic fallback: <link rel=next>, then <a rel=next>
const linkNext = discoverNextPage(doc('<head><link rel="next" href="/list?page=2"></head>'), listUrl, undefined);
assert.deepEqual(linkNext.result, { next_url: "https://www.kufar.by/list?page=2", source: "rel_next" });
const aNext = discoverNextPage(doc('<body><a rel="nofollow next" href="?page=3">More</a></body>'), listUrl, undefined);
assert.equal(aNext.result?.next_url, "https://www.kufar.by/l/r~minsk/videokarty?page=3");

// No "Next"-text heuristics
assert.equal(discoverNextPage(doc('<a href="/p/2">Next</a><a href="/p/2">Следующая</a>'), listUrl, undefined).result, null);

// Cross-origin dropped with a warning
const cross = discoverNextPage(doc('<link rel="next" href="https://evil.example/p2">'), listUrl, undefined);
assert.equal(cross.result, null);
assert.deepEqual(cross.warnings, ["pagination_cross_origin"]);

// Self-loop and non-http schemes dropped
assert.equal(discoverNextPage(doc(`<link rel="next" href="${listUrl}#top">`), listUrl, undefined).result, null);
assert.equal(discoverNextPage(doc('<link rel="next" href="javascript:alert(1)">'), listUrl, undefined).result, null);

// href mode from a playbook selector
const hrefMode = discoverNextPage(
  doc('<nav><a class="pager-next" href="/l/videokarty?page=2">›</a></nav>'),
  listUrl,
  { next: { selector: "a.pager-next" } },
);
assert.deepEqual(hrefMode.result, { next_url: "https://www.kufar.by/l/videokarty?page=2", source: "playbook" });

// Broken JSON source → no pagination + warning, never throws
const broken = discoverNextPage(doc(p1.replace('"props":{', '"props":{,')), listUrl, kufarPagination);
assert.equal(broken.result, null);
assert.deepEqual(broken.warnings, ["pagination_source_unresolved"]);

console.log("pagination-next.selftest: OK");
