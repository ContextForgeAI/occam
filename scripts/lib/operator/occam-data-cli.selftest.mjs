import assert from "node:assert/strict";
import { buildToolCall, formatPlain, parseDataArgs, runDataCommand } from "./occam-data-cli.mjs";

const read = parseDataArgs("read", [
  "https://example.com/",
  "--json",
  "--focus",
  "timeout",
  "--max-tokens",
  "800",
]);
assert.equal(read.json, true);
assert.equal(read.focus, "timeout");
assert.equal(read.maxTokens, 800);
assert.equal(read.fit, null);
assert.equal(read.backend, null);
assert.deepEqual(read.transcodeOnlyFlags, []);
assert.deepEqual(read.positionals, ["https://example.com/"]);
assert.deepEqual(buildToolCall(read), {
  tool: "occam",
  arguments: {
    url: "https://example.com/",
    task: "timeout",
    budget: 800,
  },
});

const search = parseDataArgs("search", ["nginx", "proxy", "--max-results=5"]);
assert.deepEqual(buildToolCall(search), {
  tool: "occam_search",
  arguments: { query: "nginx proxy", max_results: 5 },
});

const digest = parseDataArgs("digest", [
  "https://a.example/",
  "https://b.example/",
  "--focus=proxy_pass",
  "--max-tokens=400",
]);
assert.deepEqual(buildToolCall(digest), {
  tool: "occam_digest",
  arguments: {
    urls: ["https://a.example/", "https://b.example/"],
    focus_query: "proxy_pass",
    per_url_max_tokens: 400,
  },
});

assert.equal(buildToolCall(parseDataArgs("read", [])).error, "missing url");
assert.equal(parseDataArgs("read", ["--max-tokens", "12"]).error, "--max-tokens must be an integer >= 128");

assert.match(formatPlain("read", { ok: false, failure: { code: "http_404", message: "gone" } }), /http_404/);
assert.equal(formatPlain("read", { ok: true, markdown: "hello" }), "hello");
assert.equal(
  formatPlain("search", { ok: true, results: [{ id: "S1", title: "A", url: "https://a" }] }),
  "S1\tA\thttps://a",
);

const usage = await runDataCommand("read", ["--help"]);
assert.equal(usage, 0);
const bad = await runDataCommand("read", []);
assert.equal(bad, 2);

const hooked = await runDataCommand("read", ["https://example.com/", "--focus", "timeout", "--max-tokens", "800", "--json"], {
  callTool: async (tool, args) => {
    assert.equal(tool, "occam");
    assert.deepEqual(args, { url: "https://example.com/", task: "timeout", budget: 800 });
    return { ok: true, markdown: "ok" };
  },
});
assert.equal(hooked, 0);

const originalError = console.error;
try {
  for (const [argv, expected] of [
    [["https://example.com/", "--backend", "http"], "error: --backend needs OCCAM_PROFILE=researcher or full"],
    [["https://example.com/", "--fit"], "error: --fit needs OCCAM_PROFILE=researcher or full"],
    [["https://example.com/", "--no-fit"], "error: --no-fit needs OCCAM_PROFILE=researcher or full"],
    [["https://example.com/", "--backend=browser", "--fit"], "error: --backend, --fit need OCCAM_PROFILE=researcher or full"],
  ]) {
    const lines = [];
    console.error = (line) => lines.push(String(line));
    let called = false;
    const code = await runDataCommand("read", argv, {
      callTool: async () => {
        called = true;
        return { ok: true, markdown: "nope" };
      },
    });
    assert.equal(code, 2, argv.join(" "));
    assert.equal(called, false);
    assert.deepEqual(lines, [expected]);
  }
} finally {
  console.error = originalError;
}

const failed = await runDataCommand("search", ["q"], {
  callTool: async () => ({ ok: false, failure: { code: "search_unconfigured", message: "off" } }),
});
assert.equal(failed, 1);

console.log("OCCAM_DATA_CLI_SELFTEST_OK");
