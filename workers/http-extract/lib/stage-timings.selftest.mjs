import assert from "node:assert/strict";
import http from "node:http";
import { buildStageTimings, createFetchTimingCollector } from "./stage-timings.mjs";
import { runHttpExtract } from "./http-extract-run.mjs";

// 1. buildStageTimings omits unmeasured fields and rounds cleanly
assert.equal(buildStageTimings({}), undefined);
assert.deepEqual(
  buildStageTimings({ dns: 12.4, ttfb: 40.6, tls: undefined, body: null, dom_parse: -0.2 }),
  { dns: 12, ttfb: 41, dom_parse: 0 },
);

// 2. End-to-end local HTTP extract produces stage timings summing within 5% (or <= 5 ms) of latency_ms
const html = "<!doctype html><html><head><title>Timing Test</title></head><body><main><article><h1>Timing Test</h1>"
  + "<p>".concat("Paragraph content for timing verification across JSDOM, Readability, and Turndown. ".repeat(30), "</p>")
  + "</article></main></body></html>";

const prevAllowPrivate = process.env.OCCAM_ALLOW_PRIVATE_URLS;
process.env.OCCAM_ALLOW_PRIVATE_URLS = "1";

const server = http.createServer((_req, res) => {
  res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
  res.end(html);
});
await new Promise((resolve) => server.listen(0, "127.0.0.1", resolve));
const { port } = server.address();

try {
  // Also test collector directly on plain HTTP (no tls key emitted)
  const collector = createFetchTimingCollector();
  const t0 = performance.now();
  const resp = await fetch(`http://127.0.0.1:${port}/`);
  const netStages = collector.finish(performance.now() - t0);
  await resp.text();
  assert.equal(typeof netStages.ttfb, "number");
  assert.equal(netStages.tls, undefined, "plain HTTP must omit tls");

  const res = await runHttpExtract({ url: `http://127.0.0.1:${port}/article` });
  assert.equal(res.ok, true);
  assert.ok(res.timings && typeof res.timings === "object", "timings object must be present");
  for (const key of ["dns", "ttfb", "body", "decode", "dom_parse", "readability", "turndown", "postprocess"]) {
    assert.equal(typeof res.timings[key], "number", `missing stage ${key}`);
  }
  assert.equal(res.timings.tls, undefined, "plain HTTP must omit tls in worker timings");

  const stageSum = Object.values(res.timings).reduce((a, b) => a + b, 0);
  const diff = Math.abs(stageSum - res.latency_ms);
  const rel = res.latency_ms > 0 ? diff / res.latency_ms : 0;
  assert.ok(diff <= 5 || rel <= 0.05, `stage sum ${stageSum}ms too far from latency_ms ${res.latency_ms}ms`);
} finally {
  server.close();
  if (prevAllowPrivate === undefined) {
    delete process.env.OCCAM_ALLOW_PRIVATE_URLS;
  } else {
    process.env.OCCAM_ALLOW_PRIVATE_URLS = prevAllowPrivate;
  }
}

console.log("stage-timings.selftest: OK");
