import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { MAX_RECORDS_PER_PAGE, extractStructured } from "./css-schema-extract.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const golden = join(here, "..", "..", "..", "benchmarks", "l0-gate", "fixtures", "golden");
const p1 = readFileSync(join(golden, "kufar-listing-p1.html"), "utf8");
const p2 = readFileSync(join(golden, "kufar-listing-p2.html"), "utf8");
const url = "https://www.kufar.by/l/r~minsk/videokarty?query=rtx%203060";

const NEXT = "script#__NEXT_DATA__";
const recordsSpec = {
  source: { selector: NEXT, attr: "json", path: "props.initialState.listing.ads" },
  key: "id",
  fields: {
    id: { path: "ad_id", transforms: ["to_string"] },
    title: { path: "subject", transforms: ["trim"] },
    price: { path: "price_byn", transforms: ["parse_number", "zero_to_null", "divide:100"], unit: "BYN" },
    price_usd_equiv: { path: "price_usd", transforms: ["parse_number", "zero_to_null", "divide:100"], unit: "USD" },
    url: { path: "ad_link", transforms: ["absolute_url"] },
  },
};

// --- JSON records on the frozen p1 fixture (5 ads kept; NOT the live 42/43) ---
const r1 = extractStructured(p1, url, {
  fields: { total: { selector: NEXT, attr: "json", path: "props.initialState.listing.total" } },
  records: recordsSpec,
});
assert.equal(r1.data.total, 8);
assert.equal(r1.records.length, 5);
assert.deepEqual(r1.recordStats, { extracted: 5, deduped: 0, truncated: false });
assert.deepEqual(r1.records[0], {
  id: "1099704878",
  title: "RTX 3060 12GB GAMING OC GIGABYTE",
  price: 1300,
  price_usd_equiv: 428.51,
  url: "https://www.kufar.by/item/1099704878",
});
assert.equal(typeof r1.records[0].price, "number");
assert.deepEqual(r1.records.map((r) => r.price), [1300, 1250, null, 2073.34, 680]);
assert.equal(r1.records[2].title.startsWith("Обмен"), true);
assert.equal(r1.warnings, undefined);
assert.equal(r1.pagination, undefined);

// --- pagination block from the playbook (passed through the wire spec) ---
const withNext = extractStructured(p1, url, {
  fields: {},
  records: recordsSpec,
  pagination: {
    next: { selector: NEXT, attr: "json", path: "props.initialState.listing.pagination[label=next].token", param: "cursor" },
  },
});
assert.equal(withNext.pagination.source, "playbook");
assert.ok(new URL(withNext.pagination.next_url).searchParams.get("cursor").startsWith("eyJ0Ijoi"));
const lastPage = extractStructured(p2, url, {
  fields: {},
  pagination: { next: { selector: NEXT, attr: "json", path: "props.initialState.listing.pagination[label=next].token", param: "cursor" } },
});
assert.equal(lastPage.pagination, undefined);

// --- dedupe within a page (first wins) ---
const dupHtml = p1.replace(
  /("ads":\[)(\{[\s\S]*?"type":"sell"\})/,
  (_m, head, first) => `${head}${first},${first}`,
);
const dup = extractStructured(dupHtml, url, { fields: {}, records: recordsSpec });
assert.equal(dup.records.length, 5);
assert.equal(dup.recordStats.deduped, 1);
assert.equal(dup.recordStats.extracted, 6);

// --- p2: scalar pagination fields and JSON-LD ---
const r2 = extractStructured(p2, url, {
  fields: {
    prevToken: { selector: NEXT, attr: "json", path: "props.initialState.listing.pagination[label=prev].token" },
    nextToken: { selector: NEXT, attr: "json", path: "props.initialState.listing.pagination[label=next].token" },
    currency: { selector: "script[type='application/ld+json']", attr: "json", path: "offers.priceCurrency" },
    high: { selector: "script[type='application/ld+json']", attr: "json", path: "offers.highPrice" },
    offers: { selector: "script[type='application/ld+json']", attr: "json", path: "offers.offerCount", transforms: ["parse_number"] },
  },
});
assert.equal(typeof r2.data.prevToken, "string");
assert.equal(r2.data.nextToken, null);
assert.equal(r2.data.currency, "BYN");
assert.equal(r2.data.high, 2100);
assert.equal(r2.data.offers, 8);
assert.deepEqual(r2.warnings, ["field_source_unresolved:nextToken"]);

// --- malformed JSON / missing node / bad path → null + warning, never throw ---
const broken = p1.replace('"props":{', '"props":{,');
const rb = extractStructured(broken, url, {
  fields: {
    total: { selector: NEXT, attr: "json", path: "props.initialState.listing.total" },
    missingNode: { selector: "script#nope", attr: "json", path: "a" },
    badPath: { selector: "script[type='application/ld+json']", attr: "json", path: "offers..x" },
  },
  records: recordsSpec,
});
assert.equal(rb.data.total, null);
assert.equal(rb.data.missingNode, null);
assert.equal(rb.data.badPath, null);
assert.deepEqual(rb.records, []);
assert.ok(rb.warnings.includes("field_source_unresolved:total"));
assert.ok(rb.warnings.includes("field_source_unresolved:missingNode"));
assert.ok(rb.warnings.includes("field_source_unresolved:badPath"));
assert.ok(rb.warnings.includes("field_source_unresolved:records"));

// --- raw only when the transformed value is null ---
const rr = extractStructured(p1, url, {
  fields: {
    firstCardPrice: { selector: "[data-testid='card-price']", transforms: ["parse_number"] },
    negotiable: { selector: "section:nth-of-type(3) [data-testid='card-price']", transforms: ["parse_number"] },
  },
});
assert.equal(rr.data.firstCardPrice, 1300);
assert.equal(rr.data.negotiable, null);
assert.deepEqual(rr.raw, { negotiable: "Договорная" });

// --- CSS records variant (base_selector + relative selectors) ---
const css = extractStructured(p1, url, {
  fields: {},
  records: {
    source: { base_selector: "a[data-testid='kufar-ad']" },
    key: "url",
    fields: {
      title: { selector: "h3" },
      price: { selector: "[data-testid='card-price']", transforms: ["parse_number"], unit: "BYN" },
      url: { selector: "", attr: "href", transforms: ["absolute_url"] },
    },
  },
});
assert.equal(css.records.length, 5);
assert.equal(css.records[0].title, "RTX 3060 12GB GAMING OC GIGABYTE");
assert.equal(css.records[0].price, 1300);
assert.equal(css.records[2].price, null);
assert.equal(css.records[3].price, 2073.34);
assert.ok(css.records[0].url.startsWith("https://www.kufar.by/item/1099704878"));

// --- nested values are not allowed inside a flat record ---
const nested = extractStructured(p1, url, {
  fields: {},
  records: { ...recordsSpec, fields: { id: { path: "ad_id", transforms: ["to_string"] }, params: { path: "ad_parameters" } } },
});
assert.equal(nested.records[0].params, null);
assert.ok(nested.warnings.includes("record_field_not_scalar:params"));

// --- per-page cap ---
const many = JSON.stringify({ items: Array.from({ length: MAX_RECORDS_PER_PAGE + 5 }, (_, i) => ({ id: i })) });
const capped = extractStructured(`<script id="d" type="application/json">${many}</script>`, url, {
  fields: {},
  records: { source: { selector: "script#d", attr: "json", path: "items" }, key: "id", fields: { id: { path: "id" } } },
});
assert.equal(capped.records.length, MAX_RECORDS_PER_PAGE);
assert.equal(capped.recordStats.truncated, true);
assert.deepEqual(capped.warnings, ["records_truncated"]);

// --- page JS never runs for json sources (EF-013) ---
const hostile = `<script id="d" type="application/json">{"a":1}</script><script>globalThis.__pwned = 1</script>`;
assert.equal(extractStructured(hostile, url, { fields: { a: { selector: "script#d", attr: "json", path: "a" } } }).data.a, 1);
assert.equal(globalThis.__pwned, undefined);

console.log("css-schema-records.selftest: OK");
