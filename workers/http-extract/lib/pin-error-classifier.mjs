import { SsrfBlockedError } from "../../shared/lib/private-ip.mjs";
import { MIN_NODE_VERSION } from "../../shared/lib/node-version.mjs";

/**
 * Node/c-ares/getaddrinfo error codes that genuinely indicate DNS failure.
 * Non-DNS runtime crashes (e.g. ReferenceError: File is not defined when loading undici on Node < 20.18.1)
 * must NOT be mislabelled as dns_resolution_failed.
 */
export const DNS_ERROR_CODES = new Set([
  "ENOTFOUND",
  "EAI_AGAIN",
  "EAI_NONAME",
  "EAI_NODATA",
  "EAI_FAIL",
  "ENODATA",
  "ESERVFAIL",
  "EREFUSED",
  "ETIMEOUT",
  "EFORMERR",
  "ENOTIMP",
  "EBADQUERY",
  "EBADNAME",
  "EBADFAMILY",
  "EBADRESP",
]);

/**
 * Classifies errors thrown during SSRF DNS validation / pinned dispatcher creation.
 * @param {unknown} error
 * @param {string} [nodeVersion]
 * @returns {{ failure: string, reason?: string }}
 */
export function classifyPinSetupError(error, nodeVersion = process.versions.node) {
  if (error instanceof SsrfBlockedError) {
    return { failure: error.failure };
  }

  const code = typeof error?.code === "string"
    ? error.code.toUpperCase()
    : typeof error?.cause?.code === "string"
      ? error.cause.code.toUpperCase()
      : null;

  if (code && DNS_ERROR_CODES.has(code)) {
    return { failure: "dns_resolution_failed" };
  }

  const name = error?.name ?? "Error";
  const msg = typeof error?.message === "string" && error.message.length > 0
    ? error.message
    : String(error);
  const summary = `${name}: ${msg}`.slice(0, 200);

  return {
    failure: "workers_unavailable",
    reason: `HTTP worker failed during fetch setup on Node ${nodeVersion} (requires >= ${MIN_NODE_VERSION}): ${summary}`,
  };
}
