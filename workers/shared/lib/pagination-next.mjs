import { JsonPathSyntaxError, UNPARSABLE, parseJsonElement, resolveJsonPath } from "./json-path.mjs";

/**
 * Next-page discovery for listings.
 *
 * Playbook block (`pagination.next`):
 *   { selector, attr: "json", path, param? }   value from page JSON
 *   { selector, attr?: "href" | <attr>, param? } value from an element attribute
 * With `param`, the value is a token written into that query parameter of the current URL;
 * without it, the value is a URL resolved against the current URL.
 *
 * Without a playbook block: `<link rel="next">`, then `<a rel="next">` — nothing else
 * (no "Next"-text heuristics). A playbook block that resolves to nothing means "no next page found";
 * the generic fallback is not consulted. Same-origin only; absence is "unknown", not "last page".
 *
 * @param {Document} doc
 * @param {string} pageUrl
 * @param {unknown} pagination playbook `pagination` block (may be undefined)
 * @param {{ jsonCache?: Map<string, unknown> }} [options]
 * @returns {{ result: { next_url: string, source: "playbook" | "rel_next" } | null, warnings: string[] }}
 */
export function discoverNextPage(doc, pageUrl, pagination, options = {}) {
  const warnings = [];
  const spec = isObject(pagination) && isObject(pagination.next) ? pagination.next : null;

  let candidate = null;
  let source = null;
  if (spec) {
    source = "playbook";
    candidate = fromPlaybook(doc, pageUrl, spec, options.jsonCache, warnings);
  } else {
    source = "rel_next";
    candidate = fromRelNext(doc);
  }

  if (!candidate) {
    return { result: null, warnings };
  }

  let next;
  let current;
  try {
    current = new URL(pageUrl);
    next = new URL(candidate, current);
  } catch {
    warnings.push("pagination_invalid_url");
    return { result: null, warnings };
  }

  if (next.protocol !== "http:" && next.protocol !== "https:") {
    warnings.push("pagination_invalid_url");
    return { result: null, warnings };
  }

  if (next.origin !== current.origin) {
    warnings.push("pagination_cross_origin");
    return { result: null, warnings };
  }

  next.hash = "";
  if (next.href === stripHash(current)) {
    warnings.push("pagination_self_loop");
    return { result: null, warnings };
  }

  return { result: { next_url: next.href, source }, warnings };
}

function fromPlaybook(doc, pageUrl, spec, jsonCache, warnings) {
  const selector = typeof spec.selector === "string" ? spec.selector : "";
  const attr = typeof spec.attr === "string" && spec.attr ? spec.attr : "href";
  let value = null;

  if (attr === "json") {
    const parsed = parseJsonElement(doc, selector, jsonCache);
    if (parsed === UNPARSABLE || typeof spec.path !== "string") {
      warnings.push("pagination_source_unresolved");
      return null;
    }
    try {
      value = resolveJsonPath(parsed, spec.path) ?? null;
    } catch (error) {
      if (!(error instanceof JsonPathSyntaxError)) {
        throw error;
      }
      warnings.push("pagination_source_unresolved");
      return null;
    }
  } else if (selector) {
    try {
      value = doc.querySelector(selector)?.getAttribute(attr) ?? null;
    } catch {
      warnings.push("pagination_source_unresolved");
      return null;
    }
  }

  if (typeof value === "number") {
    value = String(value);
  }
  if (typeof value !== "string" || value.trim() === "") {
    return null;
  }

  const param = typeof spec.param === "string" && spec.param ? spec.param : null;
  if (!param) {
    return value.trim();
  }

  try {
    const url = new URL(pageUrl);
    url.searchParams.set(param, value.trim());
    return url.href;
  } catch {
    return null;
  }
}

function fromRelNext(doc) {
  for (const selector of ['link[rel~="next" i][href]', 'a[rel~="next" i][href]']) {
    const href = doc.querySelector(selector)?.getAttribute("href");
    if (typeof href === "string" && href.trim() !== "") {
      return href.trim();
    }
  }
  return null;
}

function stripHash(url) {
  const copy = new URL(url.href);
  copy.hash = "";
  return copy.href;
}

function isObject(value) {
  return value !== null && typeof value === "object" && !Array.isArray(value);
}
