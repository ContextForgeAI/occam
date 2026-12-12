import http from "node:http";
import { MIN_NODE_VERSION, isNodeVersionSupported } from "../shared/lib/node-version.mjs";

if (!isNodeVersionSupported(process.versions.node)) {
  process.stderr.write(
    `occam-http-daemon requires Node.js >= ${MIN_NODE_VERSION} (found ${process.versions.node}). `
    + `Upgrade Node or set OCCAM_NODE_BIN to a Node ${MIN_NODE_VERSION}+ binary.\n`,
  );
  process.exit(1);
}

const { runHttpExtract } = await import("./lib/http-extract-run.mjs");
const { runWithOverlay } = await import("../shared/lib/playbook-seed.mjs");

const args = process.argv.slice(2);
const portArg = args.find((a) => a.startsWith("--port="));
const port = Number(portArg?.split("=")[1] ?? process.env.OCCAM_HTTP_DAEMON_PORT ?? 39_218);

let runsSinceRecycle = 0;
let inFlight = 0;
let recyclePending = false;
let exiting = false;
let lastActivityMs = Date.now();
const IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024;

function recycleAfterRuns() {
  const raw = Number(process.env.OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS ?? 50);
  return Number.isFinite(raw) && raw >= 1 ? Math.floor(raw) : 50;
}

function recycleRssBytes() {
  const raw = Number(process.env.OCCAM_HTTP_DAEMON_RSS_MB ?? 768);
  const mb = Number.isFinite(raw) && raw >= 32 ? raw : 512;
  return mb * 1024 * 1024;
}

function idleRecycleMs() {
  const raw = process.env.OCCAM_HTTP_DAEMON_IDLE_TTL_MS;
  if (raw === undefined || raw === "") {
    return 120_000;
  }
  const ttlMs = Number(raw);
  return Number.isFinite(ttlMs) && ttlMs >= 0 ? ttlMs : 120_000;
}

function maybeIdleRecycle() {
  const idleMs = idleRecycleMs();
  if (idleMs <= 0 || exiting || recyclePending || inFlight > 0) {
    return;
  }
  if (Date.now() - lastActivityMs < idleMs) {
    return;
  }
  if (process.memoryUsage().rss <= IDLE_RECYCLE_RSS_BYTES) {
    return;
  }
  recyclePending = true;
  scheduleExitIfIdle();
}

function scheduleExitIfIdle() {
  if (!recyclePending || inFlight > 0 || exiting) {
    return;
  }
  exiting = true;
  server.close(() => process.exit(0));
  setTimeout(() => process.exit(0), 1000).unref();
}

async function waitForDrain(timeoutMs) {
  const deadline = Date.now() + timeoutMs;
  while (inFlight > 0 && Date.now() < deadline) {
    await new Promise((resolve) => setTimeout(resolve, 20));
  }
}

function readJson(req) {
  return new Promise((resolve, reject) => {
    const chunks = [];
    req.on("data", (c) => chunks.push(c));
    req.on("end", () => {
      try {
        const raw = Buffer.concat(chunks).toString("utf8").trim();
        resolve(raw.length > 0 ? JSON.parse(raw) : {});
      } catch (error) {
        reject(error);
      }
    });
    req.on("error", reject);
  });
}

function sendJson(res, status, payload) {
  const body = JSON.stringify(payload);
  return new Promise((resolve) => {
    res.writeHead(status, {
      "Content-Type": "application/json; charset=utf-8",
      "Content-Length": Buffer.byteLength(body),
    });
    res.end(body, resolve);
  });
}

function noteRunResult(result, forceRecycle) {
  void result;
  runsSinceRecycle += 1;
  if (forceRecycle || process.memoryUsage().rss >= recycleRssBytes() || runsSinceRecycle >= recycleAfterRuns()) {
    recyclePending = true;
  }
}

// Network fetch runs concurrently inside runHttpExtract (bounded there).
// DOM/Readability/Turndown stays serialized inside the worker CPU section.

const server = http.createServer(async (req, res) => {
  try {
    if (req.method === "GET" && (req.url === "/health" || req.url?.startsWith("/health?"))) {
      if (req.url.includes("gc=1") && typeof global.gc === "function") {
        global.gc();
      }
      const mem = process.memoryUsage();
      sendJson(res, 200, {
        ok: true,
        backend: "http_daemon",
        rss: mem.rss,
        heapUsed: mem.heapUsed,
        heapTotal: mem.heapTotal,
        external: mem.external,
      });
      return;
    }

    if (req.method === "POST" && req.url === "/recycle") {
      recyclePending = true;
      await waitForDrain(30_000);
      await sendJson(res, 200, { ok: true, recycled: true });
      scheduleExitIfIdle();
      return;
    }

    if (req.method === "POST" && req.url === "/extract") {
      const body = await readJson(req);
      const url = body.url;
      if (!url || typeof url !== "string") {
        sendJson(res, 400, { ok: false, failure: "missing_url" });
        return;
      }

      let overlaySeed = null;
      if (typeof body.playbook_overlay_json === "string" && body.playbook_overlay_json.length > 0) {
        try {
          overlaySeed = JSON.parse(body.playbook_overlay_json);
        } catch {
          process.stderr.write("[occam-http-daemon] playbook_overlay_invalid code=parse_failed\n");
          overlaySeed = null;
        }
      }
      const overlayStrict = body.playbook_overlay_strict === true;

      const headersFile =
        body.headers_file
        ?? process.env.OCCAM_REQUEST_HEADERS_FILE
        ?? null;

      inFlight += 1;
      lastActivityMs = Date.now();
      try {
        const result = await runWithOverlay(overlaySeed, overlayStrict, () =>
          runHttpExtract({
            url,
            headersFile,
            htmlFile: body.html_file ?? null,
            finalUrl: body.final_url ?? null,
            features: body.features ?? null,
          }));

        noteRunResult(result, body.force_recycle === true);
        await sendJson(res, 200, result);
      } finally {
        inFlight = Math.max(0, inFlight - 1);
        lastActivityMs = Date.now();
        scheduleExitIfIdle();
      }
      return;
    }

    sendJson(res, 404, { ok: false, failure: "not_found" });
  } catch (error) {
    sendJson(res, 500, {
      ok: false,
      backend: "http_daemon",
      failure: error?.name ?? "error",
    });
  }
});

server.on("error", (err) => {
  if (err && err.code === "EADDRINUSE") {
    process.stdout.write(`OCCAM_HTTP_DAEMON_ADDRINUSE ${port}\n`);
    process.exit(98);
  }
  process.stderr.write(`occam-http-daemon server error: ${err?.message ?? err}\n`);
  process.exit(1);
});

server.listen(port, "127.0.0.1", () => {
  process.stdout.write(`OCCAM_HTTP_DAEMON_READY ${port}\n`);
  process.stderr.write(`occam-http-daemon listening on 127.0.0.1:${port}\n`);
  const idleTimer = setInterval(maybeIdleRecycle, 250);
  idleTimer.unref();
});
