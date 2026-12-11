import { readFile } from "node:fs/promises";
import { extractStructured, NuxtAttrDisabledError } from "./lib/css-schema-extract.mjs";
import { EgressProxyError, egressFetch } from "../shared/lib/egress-proxy.mjs";
import { getDefaultFetchHeaders } from "../shared/lib/default-fetch-headers.mjs";
import {
  resolveAndValidateHost,
  createPinnedDispatcher,
  shouldSkipPrivateIpCheck,
  isPrivateUrlBlocked,
  isPrivateIp,
  SsrfBlockedError,
} from "../shared/lib/private-ip.mjs";
import {
  resolveMaxResponseBytes,
  readResponseBodyForExtract,
  ResponseTooLargeError,
} from "../shared/lib/response-body-cap.mjs";

const url = process.argv[2];
const fieldsPath = process.argv[3];
const extraArgs = process.argv.slice(4);
const htmlFileArg = extraArgs.find((arg) => arg.startsWith("--html-file="));
const finalUrlArg = extraArgs.find((arg) => arg.startsWith("--final-url="));
const headersFileArg = extraArgs.find((arg) => arg.startsWith("--headers-file="));
const storageStateFileArg = extraArgs.find((arg) => arg.startsWith("--storage-state-file="));
const browserFallback = extraArgs.includes("--browser-fallback");

if (!url || !fieldsPath) {
  console.error("Usage: node css-extract.mjs <url> <fields.json> [--html-file=path] [--final-url=url] [--headers-file=path] [--storage-state-file=path] [--browser-fallback]");
  process.exit(1);
}

const started = performance.now();

try {
  const spec = JSON.parse(await readFile(fieldsPath, "utf8"));
  let html;
  let finalUrl = finalUrlArg?.slice("--final-url=".length).replace(/^"|"$/g, "") ?? url;
  let backend = "css_extract_http";
  /** @type {import("undici").Agent | null} */
  let pinnedDispatcher = null;

  try {
    if (htmlFileArg) {
      const filePath = htmlFileArg.slice("--html-file=".length).replace(/^"|"$/g, "");
      html = await readFile(filePath, "utf8");
    } else {
      const headersFile = headersFileArg?.slice("--headers-file=".length).replace(/^"|"$/g, "");
      const storageStateFile = storageStateFileArg?.slice("--storage-state-file=".length).replace(/^"|"$/g, "") ?? null;
      let requestHeaders = {};
      if (headersFile) {
        const raw = await readFile(headersFile, "utf8");
        requestHeaders = JSON.parse(raw);
      }

      // SSRF / DNS-rebinding parity with http-extract: resolve + private-IP reject + pin.
      const allowPrivate = shouldSkipPrivateIpCheck();
      const pinnedHost = new URL(url).hostname;
      const records = await resolveAndValidateHost(pinnedHost, { allowPrivate });
      pinnedDispatcher = await createPinnedDispatcher(pinnedHost, records, { allowPrivate });

      const defaults = getDefaultFetchHeaders();
      const maxResponseBytes = resolveMaxResponseBytes();
      const response = await egressFetch(url, {
        headers: {
          ...requestHeaders,
          "User-Agent": defaults.userAgent,
          Accept: defaults.accept,
        },
        signal: AbortSignal.timeout(45_000),
        dispatcher: pinnedDispatcher,
      });

      if (!response.ok) {
        await response.body?.cancel().catch(() => {});
        const blocked = response.status === 401 || response.status === 403 || response.status === 429;
        if (browserFallback && blocked) {
          const browserHtml = await fetchHtmlViaBrowser(url, {
            headersFile: headersFile || null,
            storageStateFile,
          });
          if (!browserHtml?.html) {
            console.log(
              JSON.stringify({
                ok: false,
                backend: "css_extract_browser",
                failure: browserHtml?.failure ?? "browser_unavailable",
                latency_ms: Math.round(performance.now() - started),
              }),
            );
            process.exit(0);
          }
          html = browserHtml.html;
          finalUrl = browserHtml.finalUrl;
          backend = "css_extract_browser";
        } else {
          console.log(
            JSON.stringify({
              ok: false,
              backend: "css_extract_http",
              failure: `http_${response.status}`,
              latency_ms: Math.round(performance.now() - started),
            }),
          );
          process.exit(0);
        }
      } else {
        const body = await readResponseBodyForExtract(response, maxResponseBytes);
        html = body.html;
        finalUrl = response.url;

        const redirectBlock = validateFinalUrl(finalUrl);
        if (redirectBlock) {
          console.log(
            JSON.stringify({
              ok: false,
              backend: "css_extract_http",
              failure: redirectBlock,
              latency_ms: Math.round(performance.now() - started),
            }),
          );
          process.exit(0);
        }

        if (body.truncated) {
          console.log(
            JSON.stringify({
              ok: false,
              backend: "css_extract_http",
              failure: "response_too_large",
              bytes_read: body.bytesRead,
              max_bytes: body.maxBytes,
              latency_ms: Math.round(performance.now() - started),
            }),
          );
          process.exit(0);
        }
      }
    }

    const extracted = extractStructured(html, finalUrl, spec);
    if (extracted.assertionFailure) {
      console.log(
        JSON.stringify({
          ok: false,
          backend,
          url: { requested: url, final: finalUrl },
          failure: "playbook_assertion_failed",
          detail: extracted.assertionFailure.detail,
          message: extracted.assertionFailure.message,
          ...(extracted.warnings ? { warnings: extracted.warnings } : {}),
          html_length: html.length,
          latency_ms: Math.round(performance.now() - started),
        }),
      );
      process.exit(0);
    }

    console.log(
      JSON.stringify({
        ok: true,
        backend,
        url: { requested: url, final: finalUrl },
        data: extracted.data,
        ...(extracted.raw ? { raw: extracted.raw } : {}),
        ...(extracted.records ? { records: extracted.records, record_stats: extracted.recordStats } : {}),
        ...(extracted.pagination ? { pagination: extracted.pagination } : {}),
        ...(extracted.empty ? { empty: true } : {}),
        ...(extracted.declaredTotal !== undefined ? { declared_total: extracted.declaredTotal } : {}),
        ...(extracted.warnings ? { warnings: extracted.warnings } : {}),
        html_length: html.length,
        latency_ms: Math.round(performance.now() - started),
      }),
    );
  } finally {
    if (pinnedDispatcher) {
      await pinnedDispatcher.destroy().catch(() => {});
    }
  }
} catch (error) {
  const failure =
    error instanceof NuxtAttrDisabledError
      ? error.code
      : error instanceof SsrfBlockedError
        ? error.failure
        : error instanceof ResponseTooLargeError
          ? "response_too_large"
          : error instanceof EgressProxyError
            ? error.code
            : error?.name === "TimeoutError"
              ? "timeout"
              : "extraction_failed";
  console.log(
    JSON.stringify({
      ok: false,
      backend: browserFallback ? "css_extract_browser" : "css_extract_http",
      failure,
      latency_ms: Math.round(performance.now() - started),
    }),
  );
}

/**
 * Literal private-host check after redirects (parity with http-extract validateFinalUrl).
 * @param {string} candidate
 * @returns {string | null}
 */
function validateFinalUrl(candidate) {
  if (!isPrivateUrlBlocked()) {
    return null;
  }

  try {
    const hostname = new URL(candidate).hostname;
    if (
      hostname === "localhost" ||
      hostname.endsWith(".local") ||
      hostname.endsWith(".internal")
    ) {
      return "private_url_blocked";
    }

    if (/^\d+\.\d+\.\d+\.\d+$/.test(hostname) || /^\[?[0-9a-fA-F:]+\]?$/.test(hostname)) {
      if (isPrivateIp(hostname.replace(/[\[\]]/g, ""))) {
        return "private_url_blocked";
      }
    }
  } catch {
    return null;
  }

  return null;
}

/**
 * @param {string} targetUrl
 * @param {{ headersFile?: string | null, storageStateFile?: string | null }} [session]
 */
async function fetchHtmlViaBrowser(targetUrl, session = {}) {
  try {
    const { createBrowserSession } = await import("../browser-extract/lib/browser-session.mjs");
    const sessionHandle = await createBrowserSession({
      headersFile: session.headersFile ?? undefined,
      storageStateFile: session.storageStateFile ?? undefined,
    });
    try {
      const page = await sessionHandle.context.newPage();
      await page.goto(targetUrl, { waitUntil: "domcontentloaded", timeout: 45_000 });
      await page.waitForTimeout(1500);
      return { html: await page.content(), finalUrl: page.url() };
    } finally {
      await sessionHandle.close();
    }
  } catch (error) {
    return {
      failure: error?.message?.includes("playwright") ? "browser_unavailable" : "browser_failed",
    };
  }
}
