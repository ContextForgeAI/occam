/**
 * Deterministic MCP tool extraction from [McpServerTool] / [Description] in Tools/*.cs.
 * No network. Const defaults and Name = SomeConst are resolved from C# string/int consts.
 */
import { readdirSync, readFileSync } from "node:fs";
import { join } from "node:path";

function walkCs(dir, out = []) {
  for (const entry of readdirSync(dir, { withFileTypes: true })) {
    const full = join(dir, entry.name);
    if (entry.isDirectory()) {
      if (entry.name === "obj" || entry.name === "bin") continue;
      walkCs(full, out);
    } else if (entry.name.endsWith(".cs")) out.push(full);
  }
  return out;
}

function readConcatString(text, start) {
  let i = start;
  let value = "";
  if (text[i] !== '"') throw new Error(`expected string at ${i}`);
  while (text[i] === '"') {
    i += 1;
    while (i < text.length) {
      const ch = text[i];
      if (ch === "\\") {
        value += text[i + 1] ?? "";
        i += 2;
        continue;
      }
      if (ch === '"') {
        i += 1;
        break;
      }
      value += ch;
      i += 1;
    }
    const rest = text.slice(i);
    const plus = rest.match(/^\s*\+\s*/);
    if (!plus || text[i + plus[0].length] !== '"') break;
    i += plus[0].length;
  }
  return { value, index: i };
}

function matchingParen(text, openIndex) {
  let depth = 0;
  for (let i = openIndex; i < text.length; i += 1) {
    const ch = text[i];
    if (ch === "(") depth += 1;
    else if (ch === ")") {
      depth -= 1;
      if (depth === 0) return i;
    }
  }
  throw new Error("unbalanced paren");
}

function loadConsts(files) {
  const strings = new Map();
  const ints = new Map();
  const reStr = /const\s+string\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*"([^"]*)"/g;
  const reInt = /const\s+int\s+([A-Za-z_][A-Za-z0-9_]*)\s*=\s*([0-9_]+)/g;
  for (const file of files) {
    const text = readFileSync(file, "utf8");
    for (const match of text.matchAll(reStr)) strings.set(match[1], match[2]);
    for (const match of text.matchAll(reInt)) ints.set(match[1], match[2].replace(/_/g, ""));
  }
  return { strings, ints };
}

function parseStringArray(block) {
  return [...block.matchAll(/"([^"]+)"/g)].map((match) => match[1]);
}

export function parseProfiles(repoRoot) {
  const text = readFileSync(
    join(repoRoot, "src/FFOccamMcp.Core/Transport/OccamToolProfile.cs"),
    "utf8",
  );
  const array = (name) => {
    const match = text.match(new RegExp(`readonly string\\[] ${name}\\s*=\\s*\\[(.*?)\\];`, "s"));
    if (!match) throw new Error(`missing ${name}`);
    return parseStringArray(match[1]);
  };
  const minimal = array("MinimalTools");
  const basic = array("BasicTools");
  const reader = array("ReaderTools");
  const researcherExtra = array("ResearcherExtra");
  const auditorExtra = array("AuditorExtra");
  const registry = readFileSync(
    join(repoRoot, "src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs"),
    "utf8",
  );
  const fullMatch = registry.match(/OccamToolNames\s*=\s*\[(.*?)\];/s);
  if (!fullMatch) throw new Error("missing OccamToolNames");
  const full = parseStringArray(fullMatch[1]);
  return {
    minimal,
    basic,
    reader,
    researcher: [...reader, ...researcherExtra],
    auditor: [...reader, ...researcherExtra, ...auditorExtra],
    full,
  };
}

export function parseOptIn(repoRoot) {
  const text = readFileSync(
    join(repoRoot, "src/FFOccamMcp.Core/Transport/OccamOptInTools.cs"),
    "utf8",
  );
  const body = text.match(/IsEnabled\(string toolName\)[\s\S]*?toolName switch\s*\{([\s\S]*?)\n\s*_ =>/)?.[1];
  if (!body) throw new Error("missing OccamOptInTools.IsEnabled");
  /** @type {Map<string, string>} */
  const flagByTool = new Map();
  const arms = body.split(/,\s*(?="occam)/);
  for (const arm of arms) {
    const tools = [...arm.matchAll(/"(occam(?:_[a-z0-9_]+)?)"/g)].map((match) => match[1]);
    const flag = arm.match(/"((?:OCCAM|WT)_[A-Z0-9_]+)"/)?.[1]
      ?? (arm.includes("EvidenceEnabled") ? "OCCAM_EVIDENCE_MCP" : null);
    if (!flag) continue;
    for (const tool of tools) flagByTool.set(tool, flag);
  }
  return flagByTool;
}

function resolveDefault(raw, consts) {
  if (raw == null) return { text: "required", required: true };
  const trimmed = raw.trim();
  if (trimmed === "null") return { text: "null", required: false };
  if (trimmed === "default") return { text: "default", required: false };
  if (/^[0-9_]+$/.test(trimmed)) return { text: trimmed.replaceAll("_", ""), required: false };
  const id = trimmed.split(".").pop();
  if (consts.ints.has(id)) return { text: consts.ints.get(id), required: false };
  if (consts.strings.has(id)) return { text: JSON.stringify(consts.strings.get(id)), required: false };
  return { text: trimmed, required: false };
}

function parseParam(chunk, consts) {
  const descParts = [];
  let rest = chunk.trim();
  while (rest.startsWith("[")) {
    const end = matchingBracket(rest, 0);
    const attr = rest.slice(0, end + 1);
    rest = rest.slice(end + 1).trim();
    const descAt = attr.indexOf("Description(");
    if (descAt >= 0) {
      const quote = attr.indexOf('"', descAt);
      if (quote >= 0) descParts.push(readConcatString(attr, quote).value);
    }
  }
  rest = rest.replace(/\/\/.*$/, "").trim().replace(/,$/, "").trim();
  if (!rest) return null;
  let defRaw = null;
  const eq = rest.lastIndexOf("=");
  if (eq >= 0) {
    defRaw = rest.slice(eq + 1).trim();
    rest = rest.slice(0, eq).trim();
  }
  const nameMatch = rest.match(/([A-Za-z_][A-Za-z0-9_]*)\s*$/);
  if (!nameMatch) return null;
  const name = nameMatch[1];
  const type = rest.slice(0, nameMatch.index).trim();
  if (
    type === "CancellationToken"
    || type.includes("McpServer")
    || type.includes("IProgress")
    || name === "cancellationToken"
  ) {
    return null;
  }
  const def = resolveDefault(defRaw, consts);
  return {
    name,
    type: type || "unknown",
    default: def.text,
    required: def.required,
    description: descParts.join(" ").replace(/\s+/g, " ").trim(),
  };
}

function matchingBracket(text, openIndex) {
  let depth = 0;
  for (let i = openIndex; i < text.length; i += 1) {
    if (text[i] === "[") depth += 1;
    else if (text[i] === "]") {
      depth -= 1;
      if (depth === 0) return i;
    }
  }
  throw new Error("unbalanced bracket");
}

function splitTopLevel(list) {
  const parts = [];
  let depth = 0;
  let angle = 0;
  let start = 0;
  let quote = false;
  for (let i = 0; i < list.length; i += 1) {
    const ch = list[i];
    if (quote) {
      if (ch === "\\") i += 1;
      else if (ch === '"') quote = false;
      continue;
    }
    if (ch === '"') quote = true;
    else if (ch === "<") angle += 1;
    else if (ch === ">") angle = Math.max(0, angle - 1);
    else if (ch === "(" || ch === "[") depth += 1;
    else if (ch === ")" || ch === "]") depth -= 1;
    else if (ch === "," && depth === 0 && angle === 0) {
      parts.push(list.slice(start, i));
      start = i + 1;
    }
  }
  parts.push(list.slice(start));
  return parts;
}

function parseToolAttribute(text, bracketIndex, consts) {
  const attrEnd = matchingBracket(text, bracketIndex);
  const attr = text.slice(bracketIndex, attrEnd + 1);
  let name = null;
  const nameLit = attr.match(/Name\s*=\s*"([^"]+)"/);
  if (nameLit) name = nameLit[1];
  else {
    const nameId = attr.match(/Name\s*=\s*([A-Za-z_][A-Za-z0-9_.]*)/);
    if (nameId) {
      const id = nameId[1].split(".").pop();
      name = consts.strings.get(id) ?? null;
    }
  }
  let description = "";
  const descAt = attr.indexOf("Description(");
  if (descAt >= 0) {
    const quote = attr.indexOf('"', descAt);
    if (quote >= 0) description = readConcatString(attr, quote).value.replace(/\s+/g, " ").trim();
  }
  const after = text.slice(attrEnd + 1);
  const method = after.match(/^\s*(?:\[[^\]]*\]\s*)*public\s+(?:async\s+)?(?:Task<string>|string)\s+[A-Za-z0-9_]+\s*\(/);
  if (!method || !name) return null;
  const paren = attrEnd + 1 + method[0].length - 1;
  const close = matchingParen(text, paren);
  const params = splitTopLevel(text.slice(paren + 1, close))
    .map((chunk) => parseParam(chunk, consts))
    .filter(Boolean);
  return { name, description, params };
}

export function parseTools(repoRoot) {
  const core = join(repoRoot, "src/FFOccamMcp.Core");
  const files = walkCs(core);
  const consts = loadConsts(files);
  const tools = [];
  for (const file of files) {
    if (!file.includes(`${join("Tools")}`)) continue;
    const text = readFileSync(file, "utf8");
    const re = /\[McpServerTool\b/g;
    let match;
    while ((match = re.exec(text))) {
      const tool = parseToolAttribute(text, match.index, consts);
      if (tool) {
        tool.file = file.slice(repoRoot.length + 1).replaceAll("\\", "/");
        tools.push(tool);
      }
    }
  }
  tools.sort((a, b) => a.name.localeCompare(b.name));
  return tools;
}
