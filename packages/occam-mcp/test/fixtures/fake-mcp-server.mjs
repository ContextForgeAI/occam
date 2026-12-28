import { writeFileSync } from "node:fs";
import { createInterface } from "node:readline";

const markerPath = process.argv[2];
const mode = process.argv[3] || "normal";

if (mode === "exit-immediately") {
  process.exit(7);
}

let initialized = false;
let requestedProtocolVersion = null;
let requestedClientVersion = null;
const input = createInterface({ input: process.stdin, crlfDelay: Infinity });

function respond(id, result) {
  process.stdout.write(JSON.stringify({ jsonrpc: "2.0", id, result }) + "\n");
}

for await (const line of input) {
  if (!line.trim()) continue;
  const message = JSON.parse(line);

  if (message.method === "initialize") {
    requestedProtocolVersion = message.params.protocolVersion;
    requestedClientVersion = message.params.clientInfo?.version ?? null;
    respond(message.id, {
      protocolVersion:
        mode === "legacy-protocol"
          ? "2024-11-05"
          : mode === "unsupported-protocol"
            ? "2099-01-01"
            : message.params.protocolVersion,
      capabilities: { tools: { listChanged: false } },
      serverInfo: { name: "fake-occam", version: "1.0.0" },
    });
    continue;
  }

  if (message.method === "notifications/initialized") {
    initialized = true;
    continue;
  }

  if (message.method === "tools/list") {
    respond(message.id, {
      tools: [{ name: "occam_probe", description: "Test probe", inputSchema: {} }],
    });
    continue;
  }

  if (message.method === "tools/call") {
    if (mode === "ignore-tool") continue;
    const typedFailure = mode === "typed-error" || mode === "typed-error-structured";
    const payload = typedFailure
      ? {
          ok: false,
          url: message.params.arguments?.url,
          failure: { code: "http_401", message: "HTTP 401" },
        }
      : {
          ok: true,
          tool: message.params.name,
          arguments: message.params.arguments,
          initialized,
          requestedProtocolVersion,
          requestedClientVersion,
          text: mode === "split-utf8" ? "Привет 😀" : undefined,
        };
    const result = {
      content: [{ type: "text", text: JSON.stringify(payload) }],
      isError: typedFailure,
    };
    if (mode === "typed-error-structured") {
      result.structuredContent = payload;
    }
    const line = JSON.stringify({
      jsonrpc: "2.0",
      id: message.id,
      result,
    }) + "\n";
    if (mode === "split-utf8") {
      const buf = Buffer.from(line, "utf8");
      const cyrillic = buf.indexOf(Buffer.from("Привет", "utf8"));
      const emoji = buf.indexOf(Buffer.from("😀", "utf8"));
      process.stdout.write(buf.subarray(0, cyrillic + 1));
      process.stdout.write(buf.subarray(cyrillic + 1, emoji + 1));
      process.stdout.write(buf.subarray(emoji + 1));
      continue;
    }
    process.stdout.write(line);
  }
}

if (markerPath) writeFileSync(markerPath, "closed", "utf8");
