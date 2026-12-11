/**
 * Closed JSON path grammar for playbook field sources (attr="json").
 *
 *   path     := segment ("." segment)*
 *   segment  := name? bracket*
 *   bracket  := "[" N "]" | "[*]" | "[" key "=" value "]"
 *
 * `[N]` indexes an array, `[*]` fans out over an array (the result becomes an array),
 * `[key=value]` picks the first array element whose `key` equals `value` (string comparison).
 * No recursion, no expressions, max 32 tokens. Sources are parsed with JSON.parse only (EF-013).
 */

export const MAX_PATH_TOKENS = 32;

export class JsonPathSyntaxError extends Error {
  constructor(message) {
    super(message);
    this.name = "JsonPathSyntaxError";
  }
}

const NAME_RE = /^[^.[\]=]+$/;

/**
 * @param {string} path
 * @returns {Array<{ type: "key", name: string } | { type: "index", index: number } | { type: "wild" } | { type: "filter", key: string, value: string }>}
 */
export function parseJsonPath(path) {
  if (typeof path !== "string" || path.trim() === "") {
    throw new JsonPathSyntaxError("path is empty");
  }

  const tokens = [];
  for (const segment of path.split(".")) {
    if (segment === "") {
      throw new JsonPathSyntaxError("empty path segment");
    }

    const open = segment.indexOf("[");
    const name = open === -1 ? segment : segment.slice(0, open);
    if (name !== "") {
      if (!NAME_RE.test(name)) {
        throw new JsonPathSyntaxError(`invalid key "${name}"`);
      }
      tokens.push({ type: "key", name });
    }

    let rest = open === -1 ? "" : segment.slice(open);
    while (rest !== "") {
      const match = rest.match(/^\[([^\]]*)\]/);
      if (!match) {
        throw new JsonPathSyntaxError(`invalid bracket in "${segment}"`);
      }

      const inner = match[1];
      if (inner === "*") {
        tokens.push({ type: "wild" });
      } else if (/^\d+$/.test(inner)) {
        tokens.push({ type: "index", index: Number(inner) });
      } else {
        const eq = inner.indexOf("=");
        const key = eq > 0 ? inner.slice(0, eq) : "";
        const value = eq > 0 ? inner.slice(eq + 1) : "";
        if (!key || !NAME_RE.test(key) || value === "" || value.includes("=")) {
          throw new JsonPathSyntaxError(`invalid filter "[${inner}]"`);
        }
        tokens.push({ type: "filter", key, value });
      }

      rest = rest.slice(match[0].length);
    }

    if (tokens.length > MAX_PATH_TOKENS) {
      throw new JsonPathSyntaxError(`path exceeds ${MAX_PATH_TOKENS} tokens`);
    }
  }

  return tokens;
}

/** Returned by {@link parseJsonElement} when the element is missing or its text is not JSON. */
export const UNPARSABLE = Symbol("unparsable");

/**
 * JSON.parse the text of the first element matching `selector` (never executes it).
 * @param {Document} doc
 * @param {string} selector
 * @param {Map<string, unknown>} [cache] per-document cache keyed by selector
 */
export function parseJsonElement(doc, selector, cache) {
  if (cache?.has(selector)) {
    return cache.get(selector);
  }

  let parsed = UNPARSABLE;
  if (selector) {
    try {
      const node = doc.querySelector(selector);
      parsed = node ? JSON.parse(node.textContent ?? "") : UNPARSABLE;
    } catch {
      parsed = UNPARSABLE;
    }
  }

  cache?.set(selector, parsed);
  return parsed;
}

const MISSING = Symbol("missing");

/**
 * Resolve a path against parsed JSON. Returns `undefined` when any step is missing.
 * @param {unknown} root
 * @param {string} path
 */
export function resolveJsonPath(root, path) {
  const result = walk(root, parseJsonPath(path), 0);
  return result === MISSING ? undefined : result;
}

function walk(node, tokens, i) {
  if (i === tokens.length) {
    return node;
  }

  const token = tokens[i];
  if (token.type === "key") {
    if (node === null || typeof node !== "object" || Array.isArray(node) || !Object.hasOwn(node, token.name)) {
      return MISSING;
    }
    return walk(node[token.name], tokens, i + 1);
  }

  if (!Array.isArray(node)) {
    return MISSING;
  }

  if (token.type === "index") {
    return token.index < node.length ? walk(node[token.index], tokens, i + 1) : MISSING;
  }

  if (token.type === "filter") {
    const hit = node.find(
      (el) => el !== null && typeof el === "object" && Object.hasOwn(el, token.key) && String(el[token.key]) === token.value,
    );
    return hit === undefined ? MISSING : walk(hit, tokens, i + 1);
  }

  const out = [];
  for (const el of node) {
    const value = walk(el, tokens, i + 1);
    if (value !== MISSING) {
      out.push(value);
    }
  }
  return out;
}
