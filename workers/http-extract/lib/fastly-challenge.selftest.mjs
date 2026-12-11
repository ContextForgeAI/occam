import assert from "node:assert";
import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { isFastlyClientChallengeHtml } from "../../shared/lib/fastly-challenge.mjs";
import { runHttpExtract } from "./http-extract-run.mjs";

const here = dirname(fileURLToPath(import.meta.url));
const fixturePath = resolve(here, "../../../benchmarks/l0-gate/fixtures/golden/challenge-fastly.html");
const fixtureHtml = readFileSync(fixturePath, "utf8");

// Positive: vendor markers present (/_fs-ch- AND <title>Client Challenge</title>).
assert.strictEqual(isFastlyClientChallengeHtml(fixtureHtml), true, "fixture must match Fastly Client Challenge");
assert.strictEqual(
  isFastlyClientChallengeHtml('<html><head><TITLE>client challenge</TITLE><script src="/_FS-CH-abc/script.js"></script></head></html>'),
  true,
  "detection must be case-insensitive");

// Negative: single marker alone must NOT match.
assert.strictEqual(
  isFastlyClientChallengeHtml("<html><head><title>Client Challenge</title></head><body><p>Normal page</p></body></html>"),
  false,
  "title alone without /_fs-ch- must not match");
assert.strictEqual(
  isFastlyClientChallengeHtml('<html><head><title>Docs</title></head><body><p>Mentions /_fs-ch- path</p></body></html>'),
  false,
  "/_fs-ch- alone without title must not match");
assert.strictEqual(
  isFastlyClientChallengeHtml("# Client Challenge\n\nA required part of this site couldn't load."),
  false,
  "plain markdown without raw HTML vendor markers must not match");

// End-to-end worker fast-fail before Readability against the shared committed fixture.
const res = await runHttpExtract({
  url: "https://pypi.org/project/django/",
  htmlFile: fixturePath,
  finalUrl: "https://pypi.org/project/django/",
});
assert.strictEqual(res.ok, false, "worker must fail fast on Fastly challenge HTML");
assert.strictEqual(res.failure, "captcha_or_challenge", "failure must be captcha_or_challenge");
assert.strictEqual(res.challenge_kind, "js_challenge", "challenge_kind must be js_challenge");
assert.strictEqual(res.recommended_action, "try_browser", "recommended_action must be try_browser");
assert.strictEqual(res.markdown, undefined, "worker must not emit alert text as markdown");
assert.strictEqual(res.timings?.readability, undefined, "must fail fast BEFORE Readability runs");
assert.strictEqual(res.timings?.dom_parse, undefined, "must fail fast BEFORE JSDOM parse runs");

console.log("fastly-challenge.selftest: OK");
