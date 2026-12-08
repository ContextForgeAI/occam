# Chapter 18 — Exposure: entrypoints and profile-scoped tools

**Status:** STABLE · **Prerequisites:** [Chapter 3](03-standing-up-an-install.md)  
**Verified counts:** 2026-12-08 against `OccamToolNames` / `OccamToolProfile` (ADR-0019 crawl promote)

---

## Mental model

**Product capability ≠ MCP tool count.** Product default is `OCCAM_PROFILE=reader` (**6** tools).
"**16** tools" is the `OCCAM_PROFILE=full` stdio `tools/list` with opt-in flags off — one MCP exposure
slice of a larger product surface (CLI, install, transports), not the whole product.

Runtime `tools/list` always wins for what a given host exposes.

---

## Explanation

### MCP tool counts (authoritative)

| Bucket | Count |
|--------|------:|
| Core MCP tools (`OccamToolNames`) | **16** |
| Opt-in MCP tools (env-gated) | **8** (evidence×3, batch×3, watch, crosscheck, atlas, browser_interact, exam_submit — count depends which flags) |

**Sixteen core MCP tools:** `occam_client_capabilities`, `occam`, `occam_transcode`, `occam_probe`,
`occam_digest`, `occam_playbook_resolve`, `occam_map`, `occam_playbook_heal`, `occam_playbook_save`,
`occam_extract_knowledge`, `occam_search`, `occam_claim_check`, `occam_attest`,
`occam_playbook_lint`, `occam_dataset_export`, `occam_crawl`.

Evidence (`occam_verify` / canary) is **not** in the core catalog — enable with `OCCAM_EVIDENCE_MCP=1`.

### Profiles change exposure, not semantics

| Profile | Tools exposed |
|---------|--------------:|
| `minimal` | 1 |
| `basic` | 3 |
| `reader` (**default**) | **6** |
| `researcher` | **10** |
| `auditor` | **13** |
| `full` | **16** |
| invalid value | → `reader` + stderr warning |

Source: `Transport/OccamToolProfile.cs`. Profiles filter **tools/list**, not handler behavior.
Remaining opt-in tools (evidence, watch, batch, …) ignore profiles when their env gate is on.

Slim `reader` is capabilities + `occam` + `search` + `digest` + `map` + `crawl`.

### Transports

| Mode | How to start | Canonical launcher |
|------|--------------|-------------------|
| stdio (default) | `launch-mcp-host.mjs` | **Yes** — forwards no args |
| WebSocket | `--mcp-server` | No — not via launcher |
| Remote WSS+JWT | `--remote` | No |
| BatchServer HTTP | `--batch-server` | No |
| Streamable HTTP | `--mcp-http` / `--streamable-http` | No |

Local WS has no session semaphore; each socket builds a DI container that may kill the shared browser
pool. BatchServer has no auth (loopback only). Streamable HTTP is loopback-first.

### Operator surface is first-class

Install, doctor, connect, session, refresh, and host-binary offline verbs (`keys export`, `verify`)
are product entrypoints — not "advanced extras."

### npm is public experimental

`ff-occam` wraps `@ff-occam/mcp` at the same version. Experimental — not the guarded GA install path
([INSTALL.md](../install.md)).

---

## CHECK

- [ ] `OccamToolNames` length matches the table above
- [ ] Default `reader` exposes crawl and omits heal/save/verify
- [ ] Contract fingerprint uses `OCCAM_PROFILE=full`
