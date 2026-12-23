import assert from "node:assert/strict";
import { JSDOM } from "jsdom";
import TurndownService from "turndown";
import { addTableRule } from "./turndown-table-rule.mjs";
import { restoreMissingDataTables, snapshotDataTables } from "./preserve-data-tables.mjs";

const html = `<!doctype html><html><body>
<nav><table class="navbox"><tr><td>Nav A</td><td>Nav B</td></tr><tr><td>Nav C</td><td>Nav D</td></tr><tr><td>Nav E</td><td>Nav F</td></tr></table></nav>
<div class="navbox"><table class="navbox-inner"><tr><td>Box A long</td><td>Box B long</td></tr><tr><td>Box C long</td><td>Box D long</td></tr><tr><td>Box E long</td><td>Box F long</td></tr></table></div>
<table class="wikitable">
  <tr><th>Country</th><th>GDP</th></tr>
  <tr><td>United States marker</td><td>1</td></tr>
  <tr><td>Zimbabwe marker</td><td>2</td></tr>
  <tr><td><style>.mw-parser-output .sr-only{border:0}</style>Styled cell marker</td><td>3</td></tr>
</table>
</body></html>`;

const dom = new JSDOM(html);
const snapshots = snapshotDataTables(dom.window.document);
assert.equal(snapshots.length, 1);
assert.match(snapshots[0].marker, /United States marker|Zimbabwe marker|Styled cell marker/);
assert.doesNotMatch(snapshots[0].html, /mw-parser-output/);

const turndown = new TurndownService({ headingStyle: "atx" });
addTableRule(turndown);
const proseOnly = "## Table\n\nThe table ranks United States marker and Zimbabwe marker.\n";
const restored = restoreMissingDataTables(proseOnly, snapshots, turndown);
assert.match(restored, /\|/);
assert.match(restored, /Zimbabwe marker/);
assert.match(restored, /United States marker/);
assert.doesNotMatch(restored, /Nav A/);
assert.doesNotMatch(restored, /Box A long/);

const kept = restoreMissingDataTables(restored, snapshots, turndown);
assert.equal(kept, restored);
console.log("preserve-data-tables.selftest: OK");
