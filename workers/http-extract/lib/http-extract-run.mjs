import { Readability } from "@mozilla/readability";
import { readFile } from "node:fs/promises";
import { JSDOM, VirtualConsole } from "jsdom";
import TurndownService from "turndown";
import { appendIframeMarkdownBlocks, collectIframeMarkdownBlocks } from "../../shared/lib/process-iframes.mjs";
import { mergeFetchHeaders, readRequestHeadersFile, stripCrossOriginSensitiveHeaders } from "../../shared/lib/request-headers.mjs";
import { getDefaultFetchHeaders } from "../../shared/lib/default-fetch-headers.mjs";
import { parseMetaRefreshTarget } from "../../shared/lib/meta-refresh.mjs";
import { genericMarkdownPrune } from "../../shared/lib/generic-markdown-prune.mjs";
import {
  applySeedPostMarkdown,
  getActiveOverlayPaginationForUrl,
  getContentSelectorsForUrl,
  getDomStripSelectorsForUrl,
  isStrictPlaybookOverlay,
  stripDomSelectors,
  wasOverlayApplied,
} from "../../shared/lib/playbook-seed.mjs";
import { discoverNextPage } from "../../shared/lib/pagination-next.mjs";
import { plainTextToMarkdown, shouldPassThroughPlainText } from "../../shared/lib/plain-text-pass-through.mjs";
import { EgressProxyError, egressFetch } from "../../shared/lib/egress-proxy.mjs";
import { collectMediaRefs } from "../../shared/lib/media-refs.mjs";
import {
  readResponseBodyForExtract,
  resolveMaxResponseBytes,
  ResponseTooLargeError,
} from "../../shared/lib/response-body-cap.mjs";
import { isPrivateIp, isPrivateUrlBlocked, getPooledPinnedDispatcher } from "../../shared/lib/private-ip.mjs";
import { classifyPinSetupError } from "./pin-error-classifier.mjs";
import { buildStageTimings, createFetchTimingCollector } from "./stage-timings.mjs";
import { runPlugins } from "../../shared/lib/plugins-runner.mjs";
import { collectBlocks } from "../../shared/lib/dom-blocks.mjs";
import { collectTables } from "../../shared/lib/dom-tables.mjs";
import { addTableRule } from "../../shared/lib/turndown-table-rule.mjs";
import { restoreMissingDataTables, snapshotDataTables } from "../../shared/lib/preserve-data-tables.mjs";
import { collectFeedItems, collectJsonFeed, looksLikeFeed, looksLikeJsonFeed } from "../../shared/lib/feed-items.mjs";
import { shouldTryPdf, extractPdfMarkdown } from "../../shared/lib/pdf-extract.mjs";
import { tryPdfOcr } from "../../shared/lib/pdf-ocr.mjs";
import { collectDocumentTitle, collectPageMetadata } from "../../shared/lib/page-metadata.mjs";
import { collectAccessEvidence } from "../../shared/lib/access-evidence.mjs";
import { applyErrorShellAccess } from "../../shared/lib/error-shell.mjs";
import { isFastlyClientChallengeHtml } from "../../shared/lib/fastly-challenge.mjs";
import { preserveCodeWrappers } from "../../shared/lib/preserve-code-wrappers.mjs";
import {
  shouldTrySourceAdapterFirst,
  trySourceAdapter,
} from "../../shared/lib/source-adapter.mjs";

const HTTP_FETCH_CONCURRENCY = 8;
let httpFetchActive = 0;
/** @type {Array<() => void>} */
const httpFetchWaiters = [];

async function acquireHttpFetchSlot() {
  if (httpFetchActive >= HTTP_FETCH_CONCURRENCY) {
    await new Promise((resolve) => httpFetchWaiters.push(resolve));
    return;
  }
  httpFetchActive += 1;
}

function releaseHttpFetchSlot() {
  const next = httpFetchWaiters.shift();
  if (next) {
    next();
    return;
  }
  httpFetchActive = Math.max(0, httpFetchActive - 1);
}

let cpuTail = Promise.resolve();

/**
 * Serialize JSDOM/Readability/Turndown. Wait time is recorded as stage.cpu_queue
 * and is not treated as a fetch timeout.
 * @template T
 * @param {Record<string, number>} stage
 * @param {() => T | Promise<T>} fn
 * @returns {Promise<T>}
 */
async function withCpuSection(stage, fn) {
  const queuedAt = performance.now();
  let release;
  const done = new Promise((resolve) => {
    release = resolve;
  });
  const prev = cpuTail;
  cpuTail = prev.then(() => done, () => done);
  await prev.then(() => {}, () => {});
  stage.cpu_queue = (stage.cpu_queue ?? 0) + (performance.now() - queuedAt);
  try {
    return await fn();
  } finally {
    release();
  }
}

/** True when the given OCCAM feature is active for this run. */
function featureActive(features, name) {
  const raw = features ?? process.env.OCCAM_FEATURES ?? "";
  return raw
    .split(",")
    .map((f) => f.trim().toLowerCase())
    .includes(name);
}

/**
 * Validates a URL against private IP/host policy.
 * Returns a failure object if the URL is blocked, null otherwise.
 * Respects OCCAM_ALLOW_PRIVATE_URLS environment variable.
 * @param {string} url
 * @returns {{ ok: false, backend: string, failure: string, latency_ms: number } | null}
 */
function validateFinalUrl(url, started) {
  // If private URLs are allowed via env var, skip all checks
  if (!isPrivateUrlBlocked()) {
    return null;
  }
  
  try {
    const parsed = new URL(url);
    const hostname = parsed.hostname;
    
    // Check for localhost, .local, .internal
    if (hostname === "localhost" || 
        hostname.endsWith(".local") || 
        hostname.endsWith(".internal")) {
      return {
        ok: false,
        backend: "node_readability_turndown",
        failure: "private_url_blocked",
        latency_ms: Math.round(performance.now() - started),
      };
    }
    
    // Check if hostname is an IP address
    if (/^\d+\.\d+\.\d+\.\d+$/.test(hostname) || /^\[?[0-9a-fA-F:]+\]?$/.test(hostname)) {
      if (isPrivateIp(hostname.replace(/[\[\]]/g, ''))) {
        return {
          ok: false,
          backend: "node_readability_turndown",
          failure: "private_url_blocked",
          latency_ms: Math.round(performance.now() - started),
        };
      }
    }
  } catch {
    // Invalid URL - treat as blocked
    return {
      ok: false,
      backend: "node_readability_turndown",
      failure: "private_url_blocked",
      latency_ms: Math.round(performance.now() - started),
    };
  }
  return null;
}

/**
 * @param {{
 *   url: string,
 *   htmlFile?: string | null,
 *   finalUrl?: string | null,
 *   headersFile?: string | null,
 * }} options
 */
export async function runHttpExtract(options) {
  const result = await runHttpExtractCore(options);
  // A3: honest provenance — stamp overlay_applied on success when the active overlay (per-request
  // AsyncLocalStorage in daemon mode, or argv global in one-shot mode) matched this host.
  if (result && typeof result === "object" && result.ok) {
    result.overlay_applied = wasOverlayApplied(result?.url?.final ?? options.url);
  }
  return result;
}

async function runHttpExtractCore(options) {
  const { url } = options;
  const started = performance.now();
  // Split point for the "with-internet vs without" breakdown: timestamp set the moment the
  // response body is fully in memory. Everything before = network I/O (DNS + connect + TLS +
  // TTFB + download); everything after = CPU (JSDOM + Readability + Turndown + prune).
  let fetchDoneAt = null;
  let requestHeaders = {};
  let sourceAdapterAttempted = false;
  /** @type {Record<string, number>} */
  const stage = {};
  const addStage = (key, ms) => {
    if (typeof ms === "number" && Number.isFinite(ms)) {
      stage[key] = (stage[key] ?? 0) + Math.max(0, ms);
    }
  };
  const timing = () => {
    const now = performance.now();
    const timings = buildStageTimings(stage);
    return {
      latency_ms: Math.round(now - started),
      network_ms: fetchDoneAt == null ? 0 : Math.round(fetchDoneAt - started),
      parse_ms: fetchDoneAt == null ? 0 : Math.round(now - fetchDoneAt),
      ...(timings ? { timings } : {}),
    };
  };
  const maxResponseBytes = resolveMaxResponseBytes();
  /** @type {import('undici').Agent | undefined} */
  let pinnedDispatcher;
  let fetchSlotHeld = false;
  const releaseFetchIfHeld = () => {
    if (!fetchSlotHeld) {
      return;
    }
    fetchSlotHeld = false;
    releaseHttpFetchSlot();
  };

  try {
    let html;
    let finalUrl;
    let responseContentType = "";
    /** @type {{ truncated: boolean, bytesRead: number, maxBytes: number }} */
    let sizeMeta = { truncated: false, bytesRead: 0, maxBytes: maxResponseBytes };

    if (options.htmlFile) {
      html = await readFile(options.htmlFile, "utf8");
      finalUrl = options.finalUrl ?? url;
      sizeMeta.bytesRead = Buffer.byteLength(html, "utf8");
      fetchDoneAt = performance.now(); // cached HTML: no network leg
    } else {
      await acquireHttpFetchSlot();
      fetchSlotHeld = true;
      requestHeaders = await readRequestHeadersFile(options.headersFile ?? undefined);
      if (shouldTrySourceAdapterFirst(url)) {
        sourceAdapterAttempted = true;
        const adapted = await trySourceAdapter({
          requestedUrl: url,
          requestHeaders,
          maxResponseBytes,
          started,
        });
        if (adapted) {
          return await runPlugins(adapted, options.features);
        }
      }

      // SSRF / DNS-rebinding protection: resolve the host across BOTH families and pin connections
      // in a shared keep-alive Agent (isolated by allowPrivate policy) so repeated requests and
      // same-host redirects reuse TCP+TLS sockets without weakening DNS-rebinding protection.
      try {
        pinnedDispatcher = await getPooledPinnedDispatcher(url);
        addStage("dns", performance.now() - started);
      } catch (error) {
        const classified = classifyPinSetupError(error);
        return {
          ok: false,
          backend: "node_readability_turndown",
          failure: classified.failure,
          ...(classified.reason ? { reason: classified.reason } : {}),
          latency_ms: Math.round(performance.now() - started),
        };
      }

      const defaults = getDefaultFetchHeaders();
      const defaultHeaders = {
        "User-Agent": defaults.userAgent,
        Accept: defaults.accept,
      };
      const fetchCollector = createFetchTimingCollector();
      const fetchStarted = performance.now();
      let response;
      try {
        response = await egressFetch(url, {
          headers: mergeFetchHeaders(requestHeaders, defaultHeaders),
          signal: AbortSignal.timeout(30_000),
          ...(pinnedDispatcher ? { dispatcher: pinnedDispatcher } : {}),
        });
      } finally {
        const net = fetchCollector.finish(performance.now() - fetchStarted);
        if (net.connect !== undefined) addStage("connect", net.connect);
        if (net.tls !== undefined) addStage("tls", net.tls);
        addStage("ttfb", net.ttfb);
      }

      if (!response.ok) {
        // Release the body we are deliberately not reading. Without this the request stays in-flight:
        // it leaks a connection in the long-lived daemon, and it is what made the pool teardown below
        // hang forever on a large error page (see the destroy() note in `finally`).
        await response.body?.cancel().catch(() => {});
        const adapted = sourceAdapterAttempted ? null : await trySourceAdapter({
          requestedUrl: url, requestHeaders, maxResponseBytes, started,
        });
        if (adapted) {
          return await runPlugins(adapted, options.features);
        }
        return {
          ok: false,
          backend: "node_readability_turndown",
          failure: `http_${response.status}`,
          status_code: response.status,
          latency_ms: Math.round(performance.now() - started),
        };
      }

      responseContentType = response.headers.get("content-type") ?? "";

      // PDF path: read as binary and extract text (Readability cannot parse PDF). One-way (the
      // body stream is consumed), so only commit when confident; always returns a result.
      if (shouldTryPdf(responseContentType, response.url)) {
        const pdfResult = await extractPdfResponse(response, url, started, responseContentType, options.features);
        releaseFetchIfHeld();
        return pdfResult;
      }

      const bodyStarted = performance.now();
      const body = await readResponseBodyForExtract(response, maxResponseBytes);
      fetchDoneAt = performance.now(); // body fully read: network leg ends here
      if (typeof body.bodyMs === "number") {
        addStage("body", body.bodyMs);
        addStage("decode", body.decodeMs ?? 0);
      } else {
        addStage("body", fetchDoneAt - bodyStarted);
      }
      html = body.html;
      sizeMeta = body;
      finalUrl = response.url;

      // P0-1: Final URL validation after redirects (SSRF protection)
      const urlValidation = validateFinalUrl(finalUrl, started);
      if (urlValidation) {
        return urlValidation;
      }

      if (shouldPassThroughPlainText(responseContentType, html)) {
        const markdown = plainTextToMarkdown(html, finalUrl);
        if (markdown.length > 0) {
          if (sizeMeta.truncated) {
            return buildTruncatedResult(markdown, finalUrl, url, sizeMeta, started, responseContentType, html.length);
          }

          return await runPlugins({
            ok: true,
            backend: "plain_text",
            url: { requested: url, final: finalUrl },
            title: "",
            markdown,
            text_length: markdown.length,
            html_length: html.length,
            content_type: responseContentType,
            ...timing(),
          }, options.features);
        }
      }

      for (let hop = 0; hop < 3; hop += 1) {
        const refreshTarget = parseMetaRefreshTarget(html, finalUrl);
        if (!refreshTarget || refreshTarget === finalUrl) {
          break;
        }

        // SSRF: the meta-refresh target comes from the untrusted page HTML — an app-level
        // redirect that bypasses undici's (guarded) HTTP-3xx path. Resolve+validate and pin the
        // target host before fetching, exactly like the initial fetch, so a <meta refresh> to an
        // internal host / cloud-metadata endpoint can't slip past via a DNS-resolving name
        // (validateFinalUrl below is a literal-only check and won't catch a hostname).
        let refreshDispatcher;
        const refreshDnsStarted = performance.now();
        try {
          refreshDispatcher = await getPooledPinnedDispatcher(refreshTarget);
          addStage("dns", performance.now() - refreshDnsStarted);
        } catch (error) {
          const classified = classifyPinSetupError(error);
          return {
            ok: false,
            backend: "node_readability_turndown",
            failure: classified.failure,
            ...(classified.reason ? { reason: classified.reason } : {}),
            latency_ms: Math.round(performance.now() - started),
          };
        }

        // Drop session Cookie/Authorization when the meta-refresh crosses to a different origin —
        // otherwise host A's credentials leak to a third-party redirect target (host B).
        const refreshHeaders = stripCrossOriginSensitiveHeaders(requestHeaders, finalUrl, refreshTarget);
        const refreshCollector = createFetchTimingCollector();
        const refreshFetchStarted = performance.now();
        let refreshResponse;
        try {
          refreshResponse = await egressFetch(refreshTarget, {
            headers: mergeFetchHeaders(refreshHeaders, defaultHeaders),
            signal: AbortSignal.timeout(30_000),
            ...(refreshDispatcher ? { dispatcher: refreshDispatcher } : {}),
          });
        } finally {
          const net = refreshCollector.finish(performance.now() - refreshFetchStarted);
          if (net.connect !== undefined) addStage("connect", net.connect);
          if (net.tls !== undefined) addStage("tls", net.tls);
          addStage("ttfb", net.ttfb);
        }
        if (!refreshResponse.ok) {
          await refreshResponse.body?.cancel().catch(() => {});
          break;
        }

        const refreshBodyStarted = performance.now();
        const refreshBody = await readResponseBodyForExtract(refreshResponse, maxResponseBytes);
        fetchDoneAt = performance.now(); // refresh hop adds to the network leg
        if (typeof refreshBody.bodyMs === "number") {
          addStage("body", refreshBody.bodyMs);
          addStage("decode", refreshBody.decodeMs ?? 0);
        } else {
          addStage("body", fetchDoneAt - refreshBodyStarted);
        }
        html = refreshBody.html;
        sizeMeta = refreshBody;
        finalUrl = refreshResponse.url;

        // P0-1: Final URL validation after meta refresh redirects
        const urlValidation = validateFinalUrl(finalUrl, started);
        if (urlValidation) {
          return urlValidation;
        }
      }
    }

    releaseFetchIfHeld();

    // Opt-in feed codec: feeds are XML or JSON Feed, not articles. When json_feed is requested and
    // the body looks like a feed we parse it directly and short-circuit (Readability would fail on
    // XML). Additive: without the flag, or for non-feed bodies, extraction proceeds as before.
    const wantFeed = featureActive(options.features, "json_feed");
    if (wantFeed && looksLikeFeed(responseContentType, html)) {
      const feed = await withCpuSection(stage, () => parseFeedBody(html, finalUrl, responseContentType));
      if (feed) {
        const markdown = renderFeedMarkdown(feed);
        return await runPlugins({
          ok: true,
          backend: "node_readability_turndown",
          url: { requested: url, final: finalUrl },
          title: feed.title,
          markdown,
          media_refs: [],
          feed,
          text_length: markdown.length,
          html_length: html.length,
          ...timing(),
        }, options.features);
      }
    }

    // Fail fast on Fastly Client Challenge raw HTML BEFORE JSDOM/Readability so the hidden
    // #loading-error alert text is never misclassified as usable content.
    if (isFastlyClientChallengeHtml(html)) {
      return {
        ok: false,
        backend: "node_readability_turndown",
        failure: "captcha_or_challenge",
        challenge_kind: "js_challenge",
        recommended_action: "try_browser",
        url: { requested: url, final: finalUrl },
        html_length: html.length,
        ...timing(),
      };
    }

    const wantBlocks = featureActive(options.features, "json_blocks");
    const wantTables = featureActive(options.features, "json_tables");
    const extracted = await withCpuSection(stage, () => extractHtmlToMarkdown(html, finalUrl, url, wantBlocks, wantTables));
    if (extracted.stageTimings) {
      addStage("dom_parse", extracted.stageTimings.dom_parse);
      addStage("readability", extracted.stageTimings.readability);
      addStage("turndown", extracted.stageTimings.turndown);
      addStage("postprocess", extracted.stageTimings.postprocess);
    }
    if (!extracted.ok) {
      if (sizeMeta.truncated) {
        return {
          ok: false,
          backend: "node_readability_turndown",
          failure: "response_too_large",
          bytes_read: sizeMeta.bytesRead,
          max_bytes: sizeMeta.maxBytes,
          latency_ms: Math.round(performance.now() - started),
        };
      }

      const adapted = options.htmlFile || sourceAdapterAttempted ? null : await trySourceAdapter({
        requestedUrl: url, requestHeaders, maxResponseBytes, started,
      });
      if (adapted) {
        return await runPlugins(adapted, options.features);
      }

      return {
        ...extracted.payload,
        ...timing(),
      };
    }

    if (sizeMeta.truncated) {
      return buildTruncatedResult(
        extracted.payload.markdown,
        finalUrl,
        url,
        sizeMeta,
        started,
        responseContentType,
        html.length,
        extracted.payload);
    }

    return await runPlugins({
      ok: true,
      backend: "node_readability_turndown",
      url: { requested: url, final: finalUrl },
      title: extracted.payload.title,
      markdown: extracted.payload.markdown,
      media_refs: extracted.payload.media_refs,
      blocks: extracted.payload.blocks,
      tables: extracted.payload.tables,
      meta: extracted.payload.meta,
      document_title: extracted.payload.document_title,
      access: extracted.payload.access,
      pagination: extracted.payload.pagination,
      warnings: extracted.payload.warnings,
      text_length: extracted.payload.markdown.length,
      html_length: html.length,
      ...timing(),
    }, options.features);
  } catch (error) {
    if (error instanceof ResponseTooLargeError) {
      return {
        ok: false,
        backend: "node_readability_turndown",
        failure: "response_too_large",
        bytes_read: error.bytesRead,
        max_bytes: error.maxBytes,
        latency_ms: Math.round(performance.now() - started),
      };
    }

    const failure = error instanceof EgressProxyError
      ? error.code
      : (error?.cause?.code ?? error?.name ?? "error");
    return {
      ok: false,
      backend: "node_readability_turndown",
      failure,
      latency_ms: Math.round(performance.now() - started),
    };
  } finally {
    releaseFetchIfHeld();
    // Shared pooled pinned dispatcher stays alive across requests in http-daemon.mjs;
    // one-shot extract.mjs tears it down on process exit via closeSharedPinnedDispatchers().
  }
}

/**
 * @param {string} markdown
 * @param {string} finalUrl
 * @param {string} requestedUrl
 * @param {{ truncated: boolean, bytesRead: number, maxBytes: number }} sizeMeta
 * @param {number} started
 * @param {string} responseContentType
 * @param {number} htmlLength
 * @param {{ title?: string, media_refs?: unknown[] }} [extra]
 */
function buildTruncatedResult(markdown, finalUrl, requestedUrl, sizeMeta, started, responseContentType, htmlLength, extra = {}) {
  return {
    ok: false,
    backend: "node_readability_turndown",
    failure: "response_truncated",
    truncated: true,
    url: { requested: requestedUrl, final: finalUrl },
    title: extra.title ?? "",
    markdown,
    media_refs: extra.media_refs,
    access: extra.access,
    text_length: markdown.length,
    html_length: htmlLength,
    content_type: responseContentType || undefined,
    bytes_read: sizeMeta.bytesRead,
    max_bytes: sizeMeta.maxBytes,
    latency_ms: Math.round(performance.now() - started),
  };
}

/**
 * @param {string} html
 * @param {string} finalUrl
 * @param {string} requestedUrl
 */
const DEFAULT_MAX_PDF_BYTES = 16 * 1024 * 1024; // 16 MiB — PDFs routinely exceed the 1 MiB HTML cap.

function resolveMaxPdfBytes() {
  const raw = Number(process.env.OCCAM_MAX_PDF_BYTES);
  if (Number.isFinite(raw) && raw > 0) {
    return Math.min(Math.max(raw, 64 * 1024), 128 * 1024 * 1024);
  }
  return DEFAULT_MAX_PDF_BYTES;
}

/** Reads a response body as bytes, bounded by maxBytes. @returns {{ bytes: Uint8Array, truncated: boolean, total: number }} */
async function readBinaryCapped(response, maxBytes) {
  const reader = response.body.getReader();
  const chunks = [];
  let total = 0;
  let truncated = false;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) {
      break;
    }
    total += value.byteLength;
    if (total > maxBytes) {
      truncated = true;
      try { await reader.cancel(); } catch { /* ignore */ }
      break;
    }
    chunks.push(value);
  }
  const bytes = new Uint8Array(chunks.reduce((n, c) => n + c.byteLength, 0));
  let offset = 0;
  for (const c of chunks) {
    bytes.set(c, offset);
    offset += c.byteLength;
  }
  return { bytes, truncated, total };
}

async function extractPdfResponse(response, requestedUrl, started, contentType, features) {
  const maxPdfBytes = resolveMaxPdfBytes();
  const elapsed = () => Math.round(performance.now() - started);

  const lenHeader = Number(response.headers.get("content-length") ?? "0");
  if (Number.isFinite(lenHeader) && lenHeader > maxPdfBytes) {
    await response.body?.cancel().catch(() => {});
    return {
      ok: false,
      backend: "pdf",
      failure: "response_too_large",
      bytes_read: lenHeader,
      max_bytes: maxPdfBytes,
      latency_ms: elapsed(),
    };
  }

  const { bytes, truncated } = await readBinaryCapped(response, maxPdfBytes);
  if (truncated) {
    return {
      ok: false,
      backend: "pdf",
      failure: "response_too_large",
      bytes_read: bytes.length,
      max_bytes: maxPdfBytes,
      latency_ms: elapsed(),
    };
  }

  let parsed;
  try {
    parsed = await extractPdfMarkdown(bytes, response.url);
  } catch {
    return {
      ok: false,
      backend: "pdf",
      failure: "extraction_failed",
      note: "pdf_parse_error",
      content_type: contentType || undefined,
      latency_ms: elapsed(),
    };
  }

  if (parsed === null || parsed.markdown.length === 0) {
    // No %PDF magic, or a scanned/image-only PDF with no extractable text.
    // Optional OCR is off by default (OCCAM_PDF_OCR=1 + OCCAM_PDF_OCR_BIN).
    if (parsed !== null && parsed.markdown.length === 0) {
      const ocr = await tryPdfOcr(bytes);
      if (ocr.ok) {
        return await runPlugins({
          ok: true,
          backend: "pdf",
          url: { requested: requestedUrl, final: response.url },
          title: parsed.title || undefined,
          markdown: ocr.markdown,
          pdf_pages: parsed.pages,
          pdf_ocr: true,
          text_length: ocr.markdown.length,
          content_type: contentType || undefined,
          latency_ms: elapsed(),
        }, features);
      }
      if (ocr.note !== "pdf_ocr_disabled") {
        return {
          ok: false,
          backend: "pdf",
          failure: "extraction_failed",
          note: ocr.note,
          content_type: contentType || undefined,
          latency_ms: elapsed(),
        };
      }
    }

    return {
      ok: false,
      backend: "pdf",
      failure: "extraction_failed",
      note: parsed === null ? "not_a_pdf" : "pdf_no_text_layer",
      content_type: contentType || undefined,
      latency_ms: elapsed(),
    };
  }

  return await runPlugins({
    ok: true,
    backend: "pdf",
    url: { requested: requestedUrl, final: response.url },
    title: parsed.title,
    markdown: parsed.markdown,
    pdf_pages: parsed.pages,
    text_length: parsed.markdown.length,
    content_type: contentType || undefined,
    latency_ms: elapsed(),
  }, features);
}

function parseFeedBody(body, finalUrl, contentType) {
  if (looksLikeJsonFeed(contentType, body)) {
    try {
      const parsed = JSON.parse(body);
      return collectJsonFeed(parsed, { baseUrl: finalUrl });
    } catch {
      // Fall through to XML — some servers mislabel.
    }
  }
  return parseFeedFromHtml(body, finalUrl);
}

function closeJsdom(dom) {
  try {
    dom?.window?.close();
  } catch {
    // Closing a window must not hide the extract result.
  }
}

function parseFeedFromHtml(html, finalUrl) {
  let dom;
  try {
    const virtualConsole = new VirtualConsole();
    virtualConsole.on("jsdomError", () => {});
    dom = new JSDOM(html, { url: finalUrl, contentType: "text/xml", virtualConsole });
    return collectFeedItems(dom.window.document, { baseUrl: finalUrl });
  } catch {
    return null;
  } finally {
    closeJsdom(dom);
  }
}

function renderFeedMarkdown(feed) {
  const lines = [];
  if (feed.title) {
    lines.push(`# ${feed.title}`, "");
  }
  for (const item of feed.items) {
    const heading = item.title || item.link || "(untitled)";
    lines.push(`## ${heading}`);
    if (item.link) {
      lines.push(item.link);
    }
    if (item.publishedAt) {
      lines.push(`_${item.publishedAt}_`);
    }
    const body = item.summaryMarkdown || item.summaryText || item.summary;
    if (body) {
      lines.push("", body);
    }
    lines.push("");
  }
  return lines.join("\n").trim();
}

function extractHtmlToMarkdown(html, finalUrl, requestedUrl, wantBlocks = false, wantTables = false) {
  const tDomStart = performance.now();
  const virtualConsole = new VirtualConsole();
  virtualConsole.on("jsdomError", () => {});
  const dom = new JSDOM(html, { url: finalUrl, virtualConsole });
  try {
    return extractHtmlToMarkdownFromDom(dom, html, finalUrl, requestedUrl, wantBlocks, wantTables, tDomStart);
  } finally {
    closeJsdom(dom);
  }
}

function extractHtmlToMarkdownFromDom(dom, html, finalUrl, requestedUrl, wantBlocks, wantTables, tDomStart) {
  const doc = dom.window.document;
  const access = collectAccessEvidence(doc, { requestedUrl, finalUrl });
  const iframeBlocks = collectIframeMarkdownBlocks(doc, finalUrl);
  // Before any DOM stripping / Readability (both mutate the document).
  const paginationDiscovery = discoverNextPage(doc, finalUrl, getActiveOverlayPaginationForUrl(finalUrl));
  const pagination = paginationDiscovery.result ?? undefined;
  const warnings = paginationDiscovery.warnings.length > 0 ? paginationDiscovery.warnings : undefined;

  stripPromoBanners(doc);
  stripDomSelectors(doc, getDomStripSelectorsForUrl(finalUrl));
  preserveCodeWrappers(doc);
  const dataTables = snapshotDataTables(doc);

  // Collect structured blocks/tables from the pristine (post-strip) DOM BEFORE Readability runs.
  // Readability.parse() mutates the passed document destructively, so running collection after it
  // gutted the live content element for some page shapes (0 blocks on a real article) — Q-025.
  const blockRoot = wantBlocks
    ? (pickMainContent(doc, finalUrl)?.root
        ?? doc.querySelector("article, [role='main'], main")
        ?? doc.body)
    : null;
  const blocks = blockRoot ? collectBlocks(blockRoot, { doc, baseUrl: finalUrl }) : undefined;
  const tableRoot = wantTables
    ? (pickMainContent(doc, finalUrl)?.root
        ?? doc.querySelector("article, [role='main'], main")
        ?? doc.body)
    : null;
  const tables = tableRoot ? collectTables(tableRoot, { doc }) : undefined;
  const tReadStart = performance.now();

  const hasSeedSelectors = getContentSelectorsForUrl(finalUrl).length > 0;
  let article = hasSeedSelectors || isStrictPlaybookOverlay() ? pickMainContent(doc, finalUrl) : null;
  if (!article?.content && !isStrictPlaybookOverlay()) {
    article = new Readability(doc).parse();
  }
  if (!article?.content && !isStrictPlaybookOverlay()) {
    article = pickMainContent(doc, finalUrl);
  }
  const tTurnStart = performance.now();

  if (!article?.content) {
    const bodyText = (doc.body?.textContent ?? "").replace(/\s+/g, " ").trim();
    const htmlLower = html.toLowerCase();
    const spaStub =
      bodyText.length < 500
      && (htmlLower.includes('id="app"')
        || htmlLower.includes("id='app'")
        || htmlLower.includes('id="root"')
        || htmlLower.includes('id="__next"')
        || htmlLower.includes("__next_data__")
        || htmlLower.includes("__nuxt__")
        || htmlLower.includes("data-reactroot"));
    return {
      ok: false,
      stageTimings: {
        dom_parse: tReadStart - tDomStart,
        readability: tTurnStart - tReadStart,
      },
      payload: {
        ok: false,
        backend: "node_readability_turndown",
        failure: "extraction_failed",
        spa_stub: spaStub,
      },
    };
  }

  const turndown = new TurndownService({ headingStyle: "atx", codeBlockStyle: "fenced" });
  addTableRule(turndown);
  const body = turndown.turndown(article.content);
  const tPostStart = performance.now();
  const title = (article.title ?? "").trim();
  let markdown = title.length > 0 ? `# ${title}\n\n${body}` : body;
  markdown = appendIframeMarkdownBlocks(markdown, iframeBlocks);
  markdown = genericMarkdownPrune(markdown);
  markdown = restoreMissingDataTables(markdown, dataTables, turndown);
  markdown = applySeedPostMarkdown(markdown, finalUrl);
  let mediaRoot = article.root ?? null;
  if (!mediaRoot && article.content) {
    const wrapper = doc.createElement("div");
    wrapper.innerHTML = article.content;
    mediaRoot = wrapper;
  }
  const media_refs = collectMediaRefs(doc, finalUrl, { root: mediaRoot });
  const meta = collectPageMetadata(doc, finalUrl);
  const accessOut = applyErrorShellAccess(access, markdown);
  const tEnd = performance.now();

  return {
    ok: true,
    stageTimings: {
      dom_parse: tReadStart - tDomStart,
      readability: tTurnStart - tReadStart,
      turndown: tPostStart - tTurnStart,
      postprocess: tEnd - tPostStart,
    },
    payload: {
      title,
      document_title: collectDocumentTitle(doc),
      markdown,
      media_refs,
      blocks,
      tables,
      meta,
      access: accessOut,
      pagination,
      warnings,
    },
  };
}

function stripPromoBanners(document) {
  for (const selector of [".banner", ".banner-content", '[class*="promo-banner"]', '[class*="site-banner"]']) {
    document.querySelectorAll(selector).forEach((el) => el.remove());
  }
}

function pickMainContent(document, pageUrl) {
  const seedSelectors = getContentSelectorsForUrl(pageUrl);
  const selectors = isStrictPlaybookOverlay() && seedSelectors.length > 0
    ? seedSelectors
    : [
        ...seedSelectors,
        "article",
        '[role="main"]',
        "main",
        ".docs-content",
        ".docs-post-content",
        ".markdown-body",
        "#main-content",
        "#content",
        "div.section",
        "div.sect1",
        "#docs",
        ".article-body",
        ".post-content",
      ];
  for (const selector of selectors) {
    const el = document.querySelector(selector);
    const len = el?.textContent?.trim().length ?? 0;
    if (len > 200) {
      return { title: document.title, content: el.innerHTML, root: el };
    }
    if (len > 120 && el?.querySelectorAll("h2, h3, a").length >= 4) {
      return { title: document.title, content: el.innerHTML, root: el };
    }
  }
  return null;
}
