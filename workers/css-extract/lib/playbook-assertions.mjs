import { parseJsonElement, resolveJsonPath, UNPARSABLE } from "../../shared/lib/json-path.mjs";
import { parseNumber } from "./field-transforms.mjs";

export const ASSERTION_KEYS = new Set([
  "records_min",
  "unit_from",
  "range_from",
  "total_from",
  "empty_result",
]);

function readAssertionSource(doc, spec, jsonCache) {
  if (!spec || typeof spec !== "object" || typeof spec.selector !== "string" || !spec.selector.trim()) {
    return { missing: true, value: undefined };
  }
  const root = parseJsonElement(doc, spec.selector, jsonCache);
  if (root === undefined || root === UNPARSABLE) {
    return { missing: true, value: undefined };
  }
  return { missing: false, root };
}

function toFiniteNumber(value) {
  if (typeof value === "number" && Number.isFinite(value)) return value;
  const parsed = parseNumber(value);
  return typeof parsed === "number" && Number.isFinite(parsed) ? parsed : null;
}

/**
 * Evaluate playbook self-verification assertions (WP9) against extracted records and page JSON-LD/state.
 * Missing or unparsable assertion sources skip the assertion with `assertion_source_missing:<name>`.
 */
export function evaluateAssertions(doc, records, schemaFields, assertions, { jsonCache } = {}) {
  const warnings = [];
  if (!assertions || typeof assertions !== "object") {
    return { warnings };
  }

  const list = Array.isArray(records) ? records : [];
  let declaredTotal;
  let empty = false;

  // 1. empty_result
  if (assertions.empty_result && typeof assertions.empty_result === "object") {
    const spec = assertions.empty_result;
    const src = readAssertionSource(doc, spec, jsonCache);
    if (src.missing) {
      warnings.push("assertion_source_missing:empty_result");
    } else {
      const val = typeof spec.path === "string" ? resolveJsonPath(src.root, spec.path) : undefined;
      if (val === undefined) {
        warnings.push("assertion_source_missing:empty_result");
      } else if (val === spec.equals && list.length === 0) {
        empty = true;
      }
    }
  }

  // 2. total_from
  if (assertions.total_from && typeof assertions.total_from === "object") {
    const spec = assertions.total_from;
    const src = readAssertionSource(doc, spec, jsonCache);
    if (src.missing) {
      warnings.push("assertion_source_missing:total_from");
    } else {
      const raw = typeof spec.path === "string" ? resolveJsonPath(src.root, spec.path) : undefined;
      const num = toFiniteNumber(raw);
      if (num === null || num < 0) {
        warnings.push("assertion_source_missing:total_from");
      } else {
        declaredTotal = Math.round(num);
      }
    }
  }

  // 3. unit_from
  if (assertions.unit_from && typeof assertions.unit_from === "object") {
    const spec = assertions.unit_from;
    const src = readAssertionSource(doc, spec, jsonCache);
    if (src.missing) {
      warnings.push("assertion_source_missing:unit_from");
    } else {
      const raw = typeof spec.path === "string" ? resolveJsonPath(src.root, spec.path) : undefined;
      if (typeof raw !== "string" || !raw.trim()) {
        warnings.push("assertion_source_missing:unit_from");
      } else {
        const declaredUnit = schemaFields?.[spec.field]?.unit;
        if (typeof declaredUnit === "string" && declaredUnit.trim()) {
          if (raw.trim().toUpperCase() !== declaredUnit.trim().toUpperCase()) {
            return {
              failed: {
                detail: "unit_mismatch",
                message: `Playbook assertion failed (unit_mismatch): field "${spec.field}" declared unit "${declaredUnit}" does not match page unit "${raw.trim()}". Extracted values are untrusted and must not be used.`,
              },
              declaredTotal,
              empty: empty || undefined,
              warnings,
            };
          }
        }
      }
    }
  }

  // 4. range_from (> 10% non-null numeric values outside [min, max] → fail; <= 10% → soft warning)
  if (assertions.range_from && typeof assertions.range_from === "object") {
    const spec = assertions.range_from;
    const src = readAssertionSource(doc, spec, jsonCache);
    if (src.missing) {
      warnings.push("assertion_source_missing:range_from");
    } else {
      const min = toFiniteNumber(typeof spec.min_path === "string" ? resolveJsonPath(src.root, spec.min_path) : undefined);
      const max = toFiniteNumber(typeof spec.max_path === "string" ? resolveJsonPath(src.root, spec.max_path) : undefined);
      if (min === null || max === null || min > max) {
        warnings.push("assertion_source_missing:range_from");
      } else {
        const values = [];
        for (const rec of list) {
          const v = rec?.[spec.field];
          if (typeof v === "number" && Number.isFinite(v)) {
            values.push(v);
          }
        }
        if (values.length > 0) {
          let outside = 0;
          for (const v of values) {
            if (v < min || v > max) outside += 1;
          }
          if (outside > 0) {
            const ratio = outside / values.length;
            if (ratio > 0.10) {
              return {
                failed: {
                  detail: "price_out_of_declared_range",
                  message: `Playbook assertion failed (price_out_of_declared_range): ${outside}/${values.length} values for "${spec.field}" fell outside declared [${min}, ${max}]. Extracted values are untrusted and must not be used.`,
                },
                declaredTotal,
                empty: empty || undefined,
                warnings,
              };
            }
            warnings.push("assertion_soft_violation:range_from");
          }
        }
      }
    }
  }

  // 5. records_min
  if (typeof assertions.records_min === "number" && Number.isFinite(assertions.records_min)) {
    if (list.length < assertions.records_min && !empty) {
      return {
        failed: {
          detail: "records_below_min",
          message: `Playbook assertion failed (records_below_min): extracted ${list.length} records, minimum required is ${assertions.records_min}. Extracted values are untrusted and must not be used.`,
        },
        declaredTotal,
        empty: empty || undefined,
        warnings,
      };
    }
  }

  return {
    declaredTotal,
    empty: empty || undefined,
    warnings,
  };
}
