import assert from "node:assert/strict";
import {
  TransformSpecError,
  applyTransforms,
  parseNumber,
  parseTransform,
  transformListFor,
} from "./field-transforms.mjs";

const base = "https://www.example.by/l/list?query=x";

// parse_number
assert.equal(parseNumber("1 300 р."), 1300);
assert.equal(parseNumber("2 073.34 р."), 2073.34);
assert.equal(parseNumber("1\u00a0300,50 BYN"), 1300.5);
assert.equal(parseNumber("1\u202f234\u2009567"), 1234567);
assert.equal(parseNumber("1,5"), 1.5);
assert.equal(parseNumber("1.234.567"), 1234567);
assert.equal(parseNumber("1,234,567.89"), 1234567.89);
assert.equal(parseNumber("1.234,5"), 1234.5);
assert.equal(parseNumber("$42.00"), 42);
assert.equal(parseNumber("-15"), -15);
assert.equal(parseNumber("Договорная"), null);
assert.equal(parseNumber(""), null);
assert.equal(parseNumber(true), null);
assert.equal(parseNumber(7), 7);

// minor units (×100) — the Kufar case; never ÷10000
assert.equal(applyTransforms("130000", ["parse_number", "divide:100"], base), 1300);
assert.equal(applyTransforms("42851", ["parse_number", "divide:100"], base), 428.51);
assert.equal(applyTransforms("207334", ["parse_number", "divide:100"], base), 2073.34);
assert.equal(applyTransforms(0, ["divide:100"], base), 0);
assert.equal(applyTransforms("abc", ["divide:100"], base), null);
assert.equal(applyTransforms("12.5", ["multiply:4"], base), 50);
assert.equal(applyTransforms(2.345, ["round:2"], base), 2.35);
assert.equal(applyTransforms(null, ["parse_number"], base), null);
assert.equal(applyTransforms("Negotiable", ["parse_number", "divide:100"], base), null);

// "0" means "no price" on some listings (e.g. negotiable) → null, so numeric filters exclude it
assert.equal(applyTransforms("0", ["parse_number", "zero_to_null", "divide:100"], base), null);
assert.equal(applyTransforms("68000", ["parse_number", "zero_to_null", "divide:100"], base), 680);
assert.equal(applyTransforms("abc", ["zero_to_null"], base), "abc");

// ids as strings
assert.equal(applyTransforms(1099704878, ["to_string"], base), "1099704878");
assert.equal(applyTransforms("x1", ["to_string"], base), "x1");

// strings
assert.equal(applyTransforms("  RTX \n 3060  ", ["trim"], base), "RTX 3060");
assert.equal(applyTransforms("AbC", ["lower"], base), "abc");
assert.equal(applyTransforms("AbC", ["upper"], base), "ABC");
assert.equal(applyTransforms("/item/1", ["absolute_url"], base), "https://www.example.by/item/1");
assert.equal(applyTransforms("https://other.example/x", ["absolute_url"], base), "https://other.example/x");

// dates: ISO or epoch only
assert.equal(applyTransforms("2026-12-08T16:10:37Z", ["parse_date"], base), "2026-12-08T16:10:37.000Z");
assert.equal(applyTransforms(1765210237, ["parse_date"], base), "2025-12-08T16:10:37.000Z");
assert.equal(applyTransforms("1765210237000", ["parse_date"], base), "2025-12-08T16:10:37.000Z");
assert.equal(applyTransforms("08.12.2026", ["parse_date"], base), null);

// closed vocabulary
for (const bad of ["regex_replace", "divide", "divide:0", "divide:1.5", "divide:1000000001", "round:7", "trim:1", "divide:10:1", ""]) {
  assert.throws(() => parseTransform(bad), TransformSpecError, `expected rejection for "${bad}"`);
}
assert.deepEqual(parseTransform("divide:100"), { name: "divide", arg: 100 });

// legacy divide ≡ parse_number + divide:N
assert.deepEqual(transformListFor({ divide: 100 }), ["parse_number", "divide:100"]);
assert.deepEqual(transformListFor({ divide: 1 }), []);
assert.deepEqual(transformListFor({ transforms: ["trim"], divide: 100 }), ["trim"]);

console.log("field-transforms.selftest: OK");
