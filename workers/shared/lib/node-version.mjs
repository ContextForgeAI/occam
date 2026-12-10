/**
 * Minimal Node.js SemVer helper for worker self-checks (zero external deps, safe on Node 18).
 * Minimum 20.18.1 matches undici 7.30.1 engines requirement.
 */
export const MIN_NODE_VERSION = "20.18.1";

/**
 * @param {string | null | undefined} raw
 * @returns {{ major: number, minor: number, patch: number } | null}
 */
export function parseNodeVersion(raw) {
  if (typeof raw !== "string") {
    return null;
  }
  const trimmed = raw.trim().replace(/^v/i, "").split(/[-+\s]/, 1)[0];
  if (!trimmed) {
    return null;
  }
  const parts = trimmed.split(".");
  if (parts.length < 2 || parts.length > 3) {
    return null;
  }
  const major = Number.parseInt(parts[0], 10);
  const minor = Number.parseInt(parts[1], 10);
  const patch = parts.length === 3 ? Number.parseInt(parts[2], 10) : 0;
  if (
    !Number.isInteger(major) || major < 0 || String(major) !== parts[0]
    || !Number.isInteger(minor) || minor < 0 || String(minor) !== parts[1]
    || !Number.isInteger(patch) || patch < 0 || (parts.length === 3 && String(patch) !== parts[2])
  ) {
    return null;
  }
  return { major, minor, patch };
}

/**
 * @param {{ major: number, minor: number, patch: number }} a
 * @param {{ major: number, minor: number, patch: number }} b
 * @returns {-1 | 0 | 1}
 */
export function compareNodeVersion(a, b) {
  if (a.major !== b.major) return a.major < b.major ? -1 : 1;
  if (a.minor !== b.minor) return a.minor < b.minor ? -1 : 1;
  if (a.patch !== b.patch) return a.patch < b.patch ? -1 : 1;
  return 0;
}

/**
 * @param {string | null | undefined} raw
 * @param {string} [min]
 * @returns {boolean}
 */
export function isNodeVersionSupported(raw, min = MIN_NODE_VERSION) {
  const parsed = parseNodeVersion(raw);
  const minimum = parseNodeVersion(min);
  if (!parsed || !minimum) {
    return false;
  }
  return compareNodeVersion(parsed, minimum) >= 0;
}
