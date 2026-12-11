import assert from "node:assert/strict";
import { SsrfBlockedError } from "../../shared/lib/private-ip.mjs";
import { MIN_NODE_VERSION, parseNodeVersion, isNodeVersionSupported } from "../../shared/lib/node-version.mjs";
import { classifyPinSetupError } from "./pin-error-classifier.mjs";

// 1. Version parsing and >= 20.18.1 comparison
assert.deepEqual(parseNodeVersion("v20.18.1"), { major: 20, minor: 18, patch: 1 });
assert.deepEqual(parseNodeVersion("20.18.1"), { major: 20, minor: 18, patch: 1 });
assert.deepEqual(parseNodeVersion("v22.0.0-nightly.1"), { major: 22, minor: 0, patch: 0 });
assert.equal(parseNodeVersion("not-a-version"), null);
assert.equal(parseNodeVersion(""), null);
assert.equal(isNodeVersionSupported("18.19.1"), false);
assert.equal(isNodeVersionSupported("20.18.0"), false);
assert.equal(isNodeVersionSupported("20.18.1"), true);
assert.equal(isNodeVersionSupported("20.19.0"), true);
assert.equal(isNodeVersionSupported("22.1.0"), true);

// 2. SSRF errors pass through untouched
assert.deepEqual(classifyPinSetupError(new SsrfBlockedError("private_ip_blocked")), {
  failure: "private_ip_blocked",
});
assert.deepEqual(classifyPinSetupError(new SsrfBlockedError("dns_resolution_failed")), {
  failure: "dns_resolution_failed",
});

// 3. Real DNS errors map to dns_resolution_failed
for (const code of ["ENOTFOUND", "EAI_AGAIN", "ENODATA", "ESERVFAIL"]) {
  const err = Object.assign(new Error(`lookup failed: ${code}`), { code });
  assert.deepEqual(classifyPinSetupError(err), { failure: "dns_resolution_failed" });
}
const wrappedDns = new Error("wrapped", { cause: Object.assign(new Error("dns"), { code: "EAI_AGAIN" }) });
assert.deepEqual(classifyPinSetupError(wrappedDns), { failure: "dns_resolution_failed" });

// 4. Non-DNS runtime errors (e.g. undici File ReferenceError on Node 18) map to workers_unavailable + Node version
const refErr = new ReferenceError("File is not defined");
const classified = classifyPinSetupError(refErr, "18.19.1");
assert.equal(classified.failure, "workers_unavailable");
assert.ok(classified.reason?.includes("18.19.1"), "reason must name Node version");
assert.ok(classified.reason?.includes(MIN_NODE_VERSION), "reason must name minimum Node version");
assert.ok(classified.reason?.includes("File is not defined"), "reason must include error summary");

const modErr = Object.assign(new Error("Cannot find package 'undici'"), { code: "ERR_MODULE_NOT_FOUND" });
const classifiedMod = classifyPinSetupError(modErr, "20.10.0");
assert.equal(classifiedMod.failure, "workers_unavailable");
assert.ok(classifiedMod.reason?.includes("20.10.0"));

console.log("pin-error-classifier.selftest: OK");
