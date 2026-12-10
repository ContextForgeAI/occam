import assert from "node:assert/strict";
import { JsonPathSyntaxError, MAX_PATH_TOKENS, parseJsonPath, resolveJsonPath } from "./json-path.mjs";

const doc = {
  props: {
    listing: {
      total: 8,
      ads: [
        { ad_id: 1, price: "130000", tags: ["a", "b"] },
        { ad_id: 2, price: "0" },
      ],
      pagination: [
        { label: "self", token: null },
        { label: "next", token: "abc==" },
      ],
    },
  },
  "@graph": [{ "@type": "Offer", price: 5 }],
};

// keys + index
assert.equal(resolveJsonPath(doc, "props.listing.total"), 8);
assert.equal(resolveJsonPath(doc, "props.listing.ads[1].ad_id"), 2);
assert.equal(resolveJsonPath(doc, "props.listing.ads[0].tags[1]"), "b");
assert.equal(resolveJsonPath(doc, "@graph[0].price"), 5);

// wildcard fans out
assert.deepEqual(resolveJsonPath(doc, "props.listing.ads[*].ad_id"), [1, 2]);
assert.deepEqual(resolveJsonPath(doc, "props.listing.ads[*].tags"), [["a", "b"]]);

// filter picks the first match (string comparison)
assert.equal(resolveJsonPath(doc, "props.listing.pagination[label=next].token"), "abc==");
assert.equal(resolveJsonPath(doc, "props.listing.ads[ad_id=2].price"), "0");
assert.equal(resolveJsonPath(doc, "props.listing.pagination[label=self].token"), null);

// missing → undefined (never throws)
assert.equal(resolveJsonPath(doc, "props.listing.nope"), undefined);
assert.equal(resolveJsonPath(doc, "props.listing.ads[9].ad_id"), undefined);
assert.equal(resolveJsonPath(doc, "props.listing.pagination[label=prev].token"), undefined);
assert.equal(resolveJsonPath(doc, "props.listing.total.x"), undefined);
assert.equal(resolveJsonPath(doc, "props.listing[0]"), undefined);
assert.equal(resolveJsonPath(doc, "props.toString"), undefined);

// grammar violations
for (const bad of ["", "a..b", "a[", "a[x]", "a[=v]", "a[k=]", "a[k=v=w]", "a]b", "a[1]x"]) {
  assert.throws(() => parseJsonPath(bad), JsonPathSyntaxError, `expected syntax error for "${bad}"`);
}

// depth cap
const deep = Array.from({ length: MAX_PATH_TOKENS }, (_, i) => `k${i}`).join(".");
assert.equal(parseJsonPath(deep).length, MAX_PATH_TOKENS);
assert.throws(() => parseJsonPath(`${deep}.extra`), JsonPathSyntaxError);

console.log("json-path.selftest: OK");
