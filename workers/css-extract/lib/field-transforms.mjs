/**
 * Closed transform vocabulary for playbook fields, applied left to right.
 * A null value stays null through every step; a failed step yields null (never 0).
 * Mirrors OccamMcp.Core.Extract.FieldTransformVocabulary — keep both lists in sync.
 */

export const TRANSFORM_NAMES = Object.freeze([
  "trim",
  "parse_number",
  "divide",
  "multiply",
  "round",
  "lower",
  "upper",
  "absolute_url",
  "parse_date",
  "zero_to_null",
  "to_string",
]);

const MAX_SCALE = 1_000_000_000;

export class TransformSpecError extends Error {
  constructor(message) {
    super(message);
    this.name = "TransformSpecError";
  }
}

/**
 * @param {string} spec e.g. "divide:100"
 * @returns {{ name: string, arg: number | null }}
 */
export function parseTransform(spec) {
  if (typeof spec !== "string" || spec.trim() === "") {
    throw new TransformSpecError("transform is empty");
  }

  const [name, rawArg, extra] = spec.trim().split(":");
  if (extra !== undefined || !TRANSFORM_NAMES.includes(name)) {
    throw new TransformSpecError(`unknown transform "${spec}"`);
  }

  if (name === "divide" || name === "multiply") {
    const n = /^\d+$/.test(rawArg ?? "") ? Number(rawArg) : NaN;
    if (!Number.isInteger(n) || n < 1 || n > MAX_SCALE) {
      throw new TransformSpecError(`${name} needs a positive integer ≤ ${MAX_SCALE}`);
    }
    return { name, arg: n };
  }

  if (name === "round") {
    const d = /^\d$/.test(rawArg ?? "") ? Number(rawArg) : NaN;
    if (!(d >= 0 && d <= 6)) {
      throw new TransformSpecError("round needs 0..6 decimals");
    }
    return { name, arg: d };
  }

  if (rawArg !== undefined) {
    throw new TransformSpecError(`${name} takes no argument`);
  }
  return { name, arg: null };
}

/**
 * Field transform list: explicit `transforms`, else legacy `divide: N`.
 * @param {Record<string, unknown>} spec
 * @returns {string[]}
 */
export function transformListFor(spec) {
  if (Array.isArray(spec.transforms)) {
    return spec.transforms.map(String);
  }

  const divide = Number(spec.divide);
  if (Number.isInteger(divide) && divide > 1) {
    return ["parse_number", `divide:${divide}`];
  }

  return [];
}

/**
 * @param {unknown} value
 * @param {string[]} list
 * @param {string} baseUrl
 */
export function applyTransforms(value, list, baseUrl) {
  let current = value;
  for (const spec of list) {
    if (current === null || current === undefined) {
      return null;
    }
    const { name, arg } = parseTransform(spec);
    current = applyOne(current, name, arg, baseUrl);
  }
  return current ?? null;
}

function applyOne(value, name, arg, baseUrl) {
  switch (name) {
    case "trim":
      return typeof value === "string" ? value.replace(/\s+/g, " ").trim() : value;
    case "lower":
      return typeof value === "string" ? value.toLowerCase() : value;
    case "upper":
      return typeof value === "string" ? value.toUpperCase() : value;
    case "parse_number":
      return parseNumber(value);
    case "divide":
      return scale(value, (n) => n / arg);
    case "multiply":
      return scale(value, (n) => n * arg);
    case "round": {
      const n = toNumber(value);
      return n === null ? null : Number(n.toFixed(arg));
    }
    case "absolute_url":
      return absoluteUrl(value, baseUrl);
    case "parse_date":
      return parseDate(value);
    case "zero_to_null":
      return value === 0 ? null : value;
    case "to_string":
      return typeof value === "number" || typeof value === "boolean" ? String(value) : value;
    default:
      return null;
  }
}

function scale(value, fn) {
  const n = toNumber(value);
  return n === null ? null : clean(fn(n));
}

/** Strip binary float noise (428.51000000000005 → 428.51). */
function clean(n) {
  return Number.isFinite(n) ? Number(n.toPrecision(15)) : null;
}

/** Strict coercion for numeric steps: numbers pass, plain numeric strings parse, anything else is null. */
function toNumber(value) {
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : null;
  }
  if (typeof value === "string" && /^-?\d+(\.\d+)?$/.test(value.trim())) {
    return Number(value.trim());
  }
  return null;
}

/**
 * "1 300 р." → 1300, "2 073.34 р." → 2073.34, "1,5" → 1.5, "1.234.567" → 1234567, "Negotiable" → null.
 * @param {unknown} value
 */
export function parseNumber(value) {
  if (typeof value === "number") {
    return Number.isFinite(value) ? value : null;
  }
  if (typeof value !== "string") {
    return null;
  }

  const negative = /^\s*[-−]/.test(value);
  let s = value.replace(/[^\d.,]/g, "").replace(/^[.,]+|[.,]+$/g, "");
  if (!/\d/.test(s)) {
    return null;
  }

  const lastDot = s.lastIndexOf(".");
  const lastComma = s.lastIndexOf(",");
  if (lastDot !== -1 && lastComma !== -1) {
    const decimal = lastDot > lastComma ? "." : ",";
    const thousands = decimal === "." ? "," : ".";
    s = s.split(thousands).join("");
    s = decimal === "," ? s.replace(",", ".") : s;
  } else if (lastComma !== -1) {
    s = s.split(",").length === 2 ? s.replace(",", ".") : s.split(",").join("");
  } else if (lastDot !== -1 && s.split(".").length > 2) {
    s = s.split(".").join("");
  }

  if (!/^\d+(\.\d+)?$/.test(s)) {
    return null;
  }

  const n = Number(s);
  return Number.isFinite(n) ? (negative ? -n : n) : null;
}

function absoluteUrl(value, baseUrl) {
  if (typeof value !== "string" || value.trim() === "") {
    return null;
  }
  try {
    return new URL(value.trim(), baseUrl).href;
  } catch {
    return null;
  }
}

/** ISO-8601 or epoch seconds/milliseconds only — no locale guessing. */
function parseDate(value) {
  let epoch = null;
  if (typeof value === "number") {
    epoch = value;
  } else if (typeof value === "string" && /^\d+$/.test(value.trim())) {
    epoch = Number(value.trim());
  }

  if (epoch !== null) {
    const ms = epoch >= 1e12 ? epoch : epoch * 1000;
    const date = new Date(ms);
    return Number.isNaN(date.getTime()) ? null : date.toISOString();
  }

  if (typeof value === "string" && /^\d{4}-\d{2}-\d{2}([T ][\d:.]+(Z|[+-]\d{2}:?\d{2})?)?$/.test(value.trim())) {
    const date = new Date(value.trim());
    return Number.isNaN(date.getTime()) ? null : date.toISOString();
  }

  return null;
}
