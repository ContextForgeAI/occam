import { JSDOM, VirtualConsole } from "jsdom";
import { JsonPathSyntaxError, UNPARSABLE, parseJsonElement, resolveJsonPath } from "../../shared/lib/json-path.mjs";
import { TransformSpecError, applyTransforms, transformListFor } from "./field-transforms.mjs";
import { discoverNextPage } from "../../shared/lib/pagination-next.mjs";
import { evaluateAssertions } from "./playbook-assertions.mjs";

/** Thrown when a schema field uses attr=nuxt — page JS must never execute in Node (EF-013). */
export class NuxtAttrDisabledError extends Error {
  constructor() {
    super("nuxt_attr_disabled");
    this.name = "NuxtAttrDisabledError";
    this.code = "nuxt_attr_disabled";
  }
}

export const MAX_RECORDS_PER_PAGE = 200;

/**
 * Flat field extract + optional row mode (back-compat surface: returns only `data`).
 * @param {string} html
 * @param {string} finalUrl
 * @param {Record<string, unknown>} spec
 */
export function extractStructuredData(html, finalUrl, spec) {
  return extractStructured(html, finalUrl, spec).data;
}

/**
 * Full structured extract: scalar fields, optional `records` block, warnings, and raw values
 * for fields whose transformed value is null.
 * @param {string} html
 * @param {string} finalUrl
 * @param {Record<string, unknown>} spec
 * @returns {{ data: Record<string, unknown>, raw?: Record<string, string>, records?: Record<string, unknown>[], recordStats?: { extracted: number, deduped: number, truncated: boolean }, pagination?: { next_url: string, source: string }, warnings?: string[] }}
 */
export function extractStructured(html, finalUrl, spec) {
  const virtualConsole = new VirtualConsole();
  virtualConsole.on("jsdomError", () => {});
  const dom = new JSDOM(html, { url: finalUrl, virtualConsole });
  try {
    return extractStructuredFromDom(dom, html, finalUrl, spec);
  } finally {
    try {
      dom.window.close();
    } catch {
      // Closing a window must not hide the extract result.
    }
  }
}

function extractStructuredFromDom(dom, html, finalUrl, spec) {
  const ctx = {
    doc: dom.window.document,
    html,
    finalUrl,
    jsonCache: new Map(),
    warnings: new Set(),
    raw: {},
  };

  const baseSelector = readString(spec, "base_selector", "baseSelector");
  const recordsSpec = isRecordsSpec(spec.records) ? spec.records : null;
  const fields = spec.fields ?? omitKeys(spec, ["records", "pagination", "assertions", "base_selector", "baseSelector"]);

  const result = {};
  if (baseSelector) {
    result.data = extractCssRows(ctx, baseSelector, fields);
  } else {
    result.data = extractFlat(ctx, fields);
  }

  if (recordsSpec) {
    const { records, stats } = extractRecords(ctx, recordsSpec);
    result.records = records;
    result.recordStats = stats;
  }

  const next = discoverNextPage(ctx.doc, finalUrl, spec.pagination, { jsonCache: ctx.jsonCache });
  if (next.result) {
    result.pagination = next.result;
  }
  for (const warning of next.warnings) {
    ctx.warnings.add(warning);
  }

  if (spec.assertions && typeof spec.assertions === "object") {
    const assertionOutcome = evaluateAssertions(
      ctx.doc,
      result.records ?? [],
      recordsSpec?.fields ?? {},
      spec.assertions,
      { jsonCache: ctx.jsonCache },
    );
    for (const warning of assertionOutcome.warnings) {
      ctx.warnings.add(warning);
    }
    if (assertionOutcome.declaredTotal !== undefined) {
      result.declaredTotal = assertionOutcome.declaredTotal;
    }
    if (assertionOutcome.empty) {
      result.empty = true;
    }
    if (assertionOutcome.failed) {
      result.assertionFailure = assertionOutcome.failed;
    }
  }

  if (Object.keys(ctx.raw).length > 0) {
    result.raw = ctx.raw;
  }
  if (ctx.warnings.size > 0) {
    result.warnings = [...ctx.warnings];
  }
  return result;
}

function extractFlat(ctx, fields) {
  const data = {};
  for (const [name, fieldSpec] of Object.entries(fields)) {
    const spec = /** @type {Record<string, unknown>} */ (fieldSpec);
    const rawValue = readFieldSource(ctx, name, spec);
    const value = transformField(ctx, name, spec, rawValue);
    data[name] = value;
    if (value === null && rawValue !== null && rawValue !== undefined && !Array.isArray(rawValue)) {
      ctx.raw[name] = typeof rawValue === "string" ? rawValue : JSON.stringify(rawValue);
    }
  }
  return data;
}

/** Legacy CSS row mode (base_selector at the top level). */
function extractCssRows(ctx, baseSelector, fields) {
  const rows = [...ctx.doc.querySelectorAll(baseSelector)]
    .map((base) => readCssRecord(ctx, base, fields))
    .filter((row) => Object.values(row).some((value) => value !== null && value !== ""));
  return { rows, row_count: rows.length };
}

/**
 * @param {object} ctx
 * @param {Record<string, unknown>} recordsSpec
 */
function extractRecords(ctx, recordsSpec) {
  const source = /** @type {Record<string, unknown>} */ (recordsSpec.source);
  const fields = /** @type {Record<string, Record<string, unknown>>} */ (recordsSpec.fields);
  const key = typeof recordsSpec.key === "string" && recordsSpec.key ? recordsSpec.key : null;
  const baseSelector = readString(source, "base_selector", "baseSelector");

  let candidates = [];
  if (baseSelector) {
    candidates = [...ctx.doc.querySelectorAll(baseSelector)].map((base) => readCssRecord(ctx, base, fields));
  } else {
    const items = readJsonSource(ctx, "records", source);
    if (Array.isArray(items)) {
      candidates = items.map((item) => readJsonRecord(ctx, item, fields));
    } else if (items !== null) {
      ctx.warnings.add("records_source_not_array");
    }
  }

  const nonEmpty = candidates.filter((row) => Object.values(row).some((value) => value !== null && value !== ""));
  const seen = new Set();
  const records = [];
  let deduped = 0;
  for (const row of nonEmpty) {
    if (key) {
      const keyValue = row[key];
      if (keyValue === null || keyValue === undefined || keyValue === "") {
        ctx.warnings.add("records_key_missing");
      } else {
        const keyText = String(keyValue);
        if (seen.has(keyText)) {
          deduped += 1;
          continue;
        }
        seen.add(keyText);
      }
    }
    records.push(row);
  }

  const truncated = records.length > MAX_RECORDS_PER_PAGE;
  if (truncated) {
    records.length = MAX_RECORDS_PER_PAGE;
    ctx.warnings.add("records_truncated");
  }

  return { records, stats: { extracted: nonEmpty.length, deduped, truncated } };
}

function readJsonRecord(ctx, item, fields) {
  const row = {};
  for (const [name, spec] of Object.entries(fields)) {
    let rawValue;
    try {
      rawValue = typeof spec.path === "string" ? resolveJsonPath(item, spec.path) : undefined;
    } catch (error) {
      if (!(error instanceof JsonPathSyntaxError)) {
        throw error;
      }
      rawValue = undefined;
    }

    if (rawValue === undefined) {
      ctx.warnings.add(`field_source_unresolved:${name}`);
      row[name] = null;
      continue;
    }

    row[name] = scalarOrNull(ctx, name, transformField(ctx, name, spec, rawValue));
  }
  return row;
}

function readCssRecord(ctx, base, fields) {
  const row = {};
  for (const [name, fieldSpec] of Object.entries(fields)) {
    const spec = /** @type {Record<string, unknown>} */ (fieldSpec);
    const attr = String(spec.attr ?? "text");
    if (attr === "nuxt" || attr === "regex" || attr === "const" || attr === "json") {
      row[name] = transformField(ctx, name, spec, readFieldSource(ctx, name, spec));
      continue;
    }

    const selector = String(spec.selector ?? "");
    const nodes = selector ? [...base.querySelectorAll(selector)] : [base];
    const values = nodes.map((node) => readValue(node, attr)).filter((value) => value !== null && value !== "");
    const rawValue = spec.multiple ? values : (values[0] ?? null);
    row[name] = transformField(ctx, name, spec, rawValue);
  }
  return row;
}

/**
 * @param {object} ctx
 * @param {string} name
 * @param {Record<string, unknown>} spec
 */
function readFieldSource(ctx, name, spec) {
  const attr = String(spec.attr ?? "text");
  if (attr === "nuxt") {
    // EF-013: never eval page-controlled __NUXT__ in Node. Typed failure for callers.
    throw new NuxtAttrDisabledError();
  }
  if (attr === "regex") {
    return readHtmlRegex(ctx.html, String(spec.selector ?? ""));
  }
  if (attr === "const") {
    return spec.selector ?? null;
  }
  if (attr === "json") {
    const value = readJsonSource(ctx, name, spec);
    return value === undefined ? null : value;
  }

  const nodes = [...ctx.doc.querySelectorAll(String(spec.selector ?? ""))];
  const values = nodes.map((node) => readValue(node, attr)).filter((value) => value !== null && value !== "");
  return spec.multiple ? values : (values[0] ?? null);
}

/**
 * JSON.parse the first element matching `selector` (cached per selector), then resolve `path`.
 * Unparsable JSON or a missing path → null plus `field_source_unresolved:<name>`.
 */
function readJsonSource(ctx, name, spec) {
  const parsed = parseJsonElement(ctx.doc, String(spec.selector ?? ""), ctx.jsonCache);
  if (parsed === UNPARSABLE || typeof spec.path !== "string") {
    ctx.warnings.add(`field_source_unresolved:${name}`);
    return null;
  }

  try {
    const value = resolveJsonPath(parsed, spec.path);
    if (value === undefined) {
      ctx.warnings.add(`field_source_unresolved:${name}`);
      return null;
    }
    return value;
  } catch (error) {
    if (error instanceof JsonPathSyntaxError) {
      ctx.warnings.add(`field_source_unresolved:${name}`);
      return null;
    }
    throw error;
  }
}

function transformField(ctx, name, spec, rawValue) {
  if (rawValue === null || rawValue === undefined) {
    return null;
  }
  const list = transformListFor(spec);
  if (list.length === 0) {
    return rawValue;
  }
  if (Array.isArray(rawValue)) {
    return rawValue.map((v) => safeTransform(ctx, name, v, list));
  }
  return safeTransform(ctx, name, rawValue, list);
}

function safeTransform(ctx, name, value, list) {
  try {
    return applyTransforms(value, list, ctx.finalUrl);
  } catch (error) {
    if (error instanceof TransformSpecError) {
      ctx.warnings.add(`transform_invalid:${name}`);
      return null;
    }
    throw error;
  }
}

/** Records are flat: nested objects/arrays become null. */
function scalarOrNull(ctx, name, value) {
  if (value !== null && typeof value === "object") {
    ctx.warnings.add(`record_field_not_scalar:${name}`);
    return null;
  }
  return value;
}

function readHtmlRegex(html, pattern) {
  const match = html.match(new RegExp(pattern, "s"));
  return match?.[1]?.trim() ?? null;
}

function isRecordsSpec(value) {
  return (
    value !== null &&
    typeof value === "object" &&
    value.source !== null &&
    typeof value.source === "object" &&
    value.fields !== null &&
    typeof value.fields === "object"
  );
}

function readString(obj, ...names) {
  for (const n of names) {
    if (typeof obj?.[n] === "string" && obj[n]) {
      return obj[n];
    }
  }
  return null;
}

function omitKeys(obj, keys) {
  return Object.fromEntries(Object.entries(obj).filter(([k]) => !keys.includes(k)));
}

/**
 * @param {Element} node
 * @param {string} attr
 */
function readValue(node, attr) {
  if (attr === "text") {
    return (node.textContent ?? "").replace(/\s+/g, " ").trim();
  }

  if (attr === "html") {
    return (node.innerHTML ?? "").trim();
  }

  return node.getAttribute(attr);
}
