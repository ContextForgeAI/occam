import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";
import { extractStructured } from "./css-schema-extract.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const golden = join(here, "..", "..", "..", "benchmarks", "l0-gate", "fixtures", "golden");
const p1 = readFileSync(join(golden, "kufar-listing-p1.html"), "utf8");
const url = "https://www.kufar.by/l/r~minsk/videokarty?query=rtx%203060";

const assertions = {
  records_min: 1,
  unit_from: { selector: "script[type='application/ld+json']", attr: "json", path: "offers.priceCurrency", field: "price" },
  range_from: { selector: "script[type='application/ld+json']", attr: "json", min_path: "offers.lowPrice", max_path: "offers.highPrice", field: "price" },
  total_from: { selector: "script[type='application/ld+json']", attr: "json", path: "offers.offerCount" },
  empty_result: { selector: "script#__NEXT_DATA__", attr: "json", path: "props.initialState.listing.total", equals: 0 },
};

const baseRecords = {
  source: { selector: "script#__NEXT_DATA__", attr: "json", path: "props.initialState.listing.ads" },
  key: "id",
  fields: {
    id: { path: "ad_id", transforms: ["to_string"] },
    title: { path: "subject", transforms: ["trim"] },
    price: { path: "price_byn", transforms: ["parse_number", "zero_to_null", "divide:100"], unit: "BYN" },
  },
};

// 1. Clean fixture with divide:100 → assertions pass, declaredTotal == 8
const ok = extractStructured(p1, url, { fields: {}, records: baseRecords, assertions });
assert.equal(ok.assertionFailure, undefined);
assert.equal(ok.declaredTotal, 8);
assert.equal(ok.empty, undefined);
assert.equal(ok.warnings, undefined);

// 2. Same fixture without divide:100 (×100 minor units) → price_out_of_declared_range
const badScale = extractStructured(p1, url, {
  fields: {},
  records: {
    ...baseRecords,
    fields: { ...baseRecords.fields, price: { path: "price_byn", transforms: ["parse_number", "zero_to_null"], unit: "BYN" } },
  },
  assertions,
});
assert.equal(badScale.assertionFailure?.detail, "price_out_of_declared_range");

// 3. Unit mismatch → unit_mismatch
const badUnit = extractStructured(p1, url, {
  fields: {},
  records: {
    ...baseRecords,
    fields: { ...baseRecords.fields, price: { ...baseRecords.fields.price, unit: "USD" } },
  },
  assertions,
});
assert.equal(badUnit.assertionFailure?.detail, "unit_mismatch");

// 4. Empty listing (total = 0, ads = []) → ok, empty:true, no records_below_min failure
const emptyHtml = `<!doctype html><html><head><script id="__NEXT_DATA__" type="application/json">${JSON.stringify({
  props: { initialState: { listing: { ads: [], pagination: [], total: 0 } } },
})}</script></head><body></body></html>`;
const emptyRes = extractStructured(emptyHtml, url, { fields: {}, records: baseRecords, assertions });
assert.equal(emptyRes.assertionFailure, undefined);
assert.equal(emptyRes.empty, true);
assert.equal(emptyRes.records.length, 0);

// 5. Missing JSON-LD → ok, assertion_source_missing warnings
const noLd = p1.replace(/<script type="application\/ld\+json">[\s\S]*?<\/script>/i, "");
const noLdRes = extractStructured(noLd, url, { fields: {}, records: baseRecords, assertions });
assert.equal(noLdRes.assertionFailure, undefined);
assert.ok(noLdRes.warnings?.includes("assertion_source_missing:unit_from"));
assert.ok(noLdRes.warnings?.includes("assertion_source_missing:range_from"));
assert.ok(noLdRes.warnings?.includes("assertion_source_missing:total_from"));

console.log("playbook-assertions.selftest: OK");
