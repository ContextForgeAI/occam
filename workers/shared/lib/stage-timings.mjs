import dc from "node:diagnostics_channel";

/**
 * Passive per-request network stage collector using Node diagnostics_channel.
 * Splits a fetch headers leg into TCP connect, TLS handshake, and TTFB without
 * touching undici's connector or SSRF DNS-pinning behavior.
 */
export function createFetchTimingCollector() {
  let connectMs = 0;
  let tlsMs = 0;
  let sawConnect = false;
  let sawTls = false;

  let activeBefore = null;
  let activeProtocol = null;
  let activeTcpDone = null;

  const onBeforeConnect = (msg) => {
    activeBefore = performance.now();
    activeProtocol = msg?.connectParams?.protocol ?? null;
    activeTcpDone = null;
  };

  const onNetSocket = (msg) => {
    const socket = msg?.socket;
    if (!socket || typeof socket.once !== "function") {
      return;
    }
    socket.once("connect", () => {
      if (activeBefore !== null && activeTcpDone === null) {
        activeTcpDone = performance.now();
      }
    });
  };

  const onConnected = () => {
    if (activeBefore === null) {
      return;
    }
    const now = performance.now();
    sawConnect = true;
    if (activeProtocol === "https:" && activeTcpDone !== null && activeTcpDone >= activeBefore) {
      connectMs += activeTcpDone - activeBefore;
      tlsMs += Math.max(0, now - activeTcpDone);
      sawTls = true;
    } else {
      connectMs += Math.max(0, now - activeBefore);
    }
    activeBefore = null;
    activeProtocol = null;
    activeTcpDone = null;
  };

  dc.subscribe("undici:client:beforeConnect", onBeforeConnect);
  dc.subscribe("net.client.socket", onNetSocket);
  dc.subscribe("undici:client:connected", onConnected);

  let unsubscribed = false;
  const dispose = () => {
    if (unsubscribed) {
      return;
    }
    unsubscribed = true;
    dc.unsubscribe("undici:client:beforeConnect", onBeforeConnect);
    dc.unsubscribe("net.client.socket", onNetSocket);
    dc.unsubscribe("undici:client:connected", onConnected);
  };

  return {
    /**
     * @param {number} fetchHeadersElapsedMs total elapsed ms for the fetch() headers await
     * @returns {{ connect?: number, tls?: number, ttfb: number }}
     */
    finish(fetchHeadersElapsedMs) {
      dispose();
      const total = Math.max(0, fetchHeadersElapsedMs);
      const clampedConnect = sawConnect ? Math.min(total, Math.max(0, connectMs)) : 0;
      const clampedTls = sawTls ? Math.min(Math.max(0, total - clampedConnect), Math.max(0, tlsMs)) : 0;
      const ttfb = Math.max(0, total - clampedConnect - clampedTls);
      const out = {};
      if (sawConnect) {
        out.connect = clampedConnect;
      }
      if (sawTls) {
        out.tls = clampedTls;
      }
      out.ttfb = ttfb;
      return out;
    },
    dispose,
  };
}

const STAGE_KEYS = [
  "dns",
  "connect",
  "tls",
  "ttfb",
  "body",
  "decode",
  "dom_parse",
  "readability",
  "turndown",
  "postprocess",
  "cpu_queue",
];

/**
 * Formats non-null measured stage durations into a compact integer-ms object,
 * omitting stages that were not measured.
 * @param {Record<string, number | null | undefined>} raw
 * @returns {Record<string, number> | undefined}
 */
export function buildStageTimings(raw) {
  if (!raw || typeof raw !== "object") {
    return undefined;
  }
  const out = {};
  let count = 0;
  for (const key of STAGE_KEYS) {
    const val = raw[key];
    if (typeof val === "number" && Number.isFinite(val)) {
      out[key] = Math.max(0, Math.round(val));
      count += 1;
    }
  }
  return count > 0 ? out : undefined;
}
