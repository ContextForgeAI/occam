// Local fixture server for daemon memory soak and idle-recycle checks.
// Serves frozen HTML only. Callers must not point soak loops at live hosts.
import http from "node:http";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

const here = dirname(fileURLToPath(import.meta.url));
const golden = join(here, "..", "..", "..", "benchmarks", "l0-gate", "fixtures", "golden");

const wikipediaHtml = readFileSync(join(golden, "wikipedia-article.html"));
const mdnHtml = readFileSync(join(golden, "mdn-doc.html"));
const nginxHtml = readFileSync(join(golden, "nginx-doc.html"));

function rfcLikePage() {
  const sections = Array.from({ length: 180 }, (_, n) => {
    const paras = Array.from({ length: 6 }, (_, p) =>
      `<p>Section ${n}.${p} defines request semantics, status codes, header fields, and representation metadata for a frozen specification fixture. Token RFC-SOAK-${n}-${p}.</p>`,
    ).join("");
    return `<section id="s${n}"><h2>Section ${n}</h2>${paras}</section>`;
  }).join("");
  return `<!doctype html><html><head><title>RFC 9110 fixture</title></head><body><article><h1>HTTP Semantics fixture</h1>${sections}</article></body></html>`;
}

const rfcHtml = Buffer.from(rfcLikePage(), "utf8");

const routes = new Map([
  ["/wikipedia", wikipediaHtml],
  ["/mdn", mdnHtml],
  ["/nginx", nginxHtml],
  ["/rfc", rfcHtml],
]);

export const MEMORY_SOAK_PATHS = ["/wikipedia", "/mdn", "/rfc", "/nginx"];

export function startMemorySoakFixtureServer() {
  return new Promise((resolve) => {
    const server = http.createServer((req, res) => {
      const path = new URL(req.url ?? "/", "http://127.0.0.1").pathname;
      const body = routes.get(path);
      if (!body) {
        res.writeHead(404, { "Content-Type": "text/html; charset=utf-8" });
        res.end("<!doctype html><html><body><h1>Not found</h1></body></html>");
        return;
      }
      res.writeHead(200, { "Content-Type": "text/html; charset=utf-8" });
      res.end(body);
    });
    server.listen(0, "127.0.0.1", () => {
      const port = server.address().port;
      resolve({
        server,
        port,
        urlFor(path) {
          return `http://127.0.0.1:${port}${path}`;
        },
      });
    });
  });
}
