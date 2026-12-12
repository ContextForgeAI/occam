---
name: occam
description: >-
  Live web extraction via FF-Occam MCP. Default call is occam with a URL.
  On ok:false the page is unknown — never substitute model memory.
license: AGPL-3.0-or-later
metadata:
  version: "1.3.0"
  homepage: https://www.npmjs.com/package/ff-occam
  mcp_package: "ff-occam"
---

# FF-Occam skill

Use this skill when the task needs the live text of a public URL. The default profile's call is `occam`.

<!-- gen:profile-counts -->
Boot default is reader: 6 tools. The full catalog is 16 tools.
`minimal`: `occam` (1).
`basic`: `occam`, `occam_digest`, `occam_search` (3).
`reader`: `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl` (6).
`researcher`: `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`, `occam_transcode`, `occam_probe`, `occam_extract_knowledge`, `occam_claim_check` (10).
`auditor`: `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`, `occam_transcode`, `occam_probe`, `occam_extract_knowledge`, `occam_claim_check`, `occam_attest`, `occam_dataset_export`, `occam_playbook_lint` (13).
`full`: `occam_client_capabilities`, `occam`, `occam_transcode`, `occam_probe`, `occam_digest`, `occam_playbook_resolve`, `occam_map`, `occam_playbook_heal`, `occam_playbook_save`, `occam_extract_knowledge`, `occam_search`, `occam_claim_check`, `occam_attest`, `occam_playbook_lint`, `occam_dataset_export`, `occam_crawl` (16).
Opt-in tools are outside those counts: 7 flags register 11 tools (`OCCAM_ATLAS_MCP`, `OCCAM_BATCH_MCP`, `OCCAM_BROWSER_ACTIONS_MCP`, `OCCAM_CONSENSUS_MCP`, `OCCAM_EVIDENCE_MCP`, `OCCAM_EXAM_MCP`, `OCCAM_WATCH_MCP`).
Source: `src/FFOccamMcp.Core/Transport/OccamToolProfile.cs`, `OccamMcpServerRegistration.OccamToolNames`, `OccamOptInTools.cs`.
<!-- /gen:profile-counts -->

## When to activate

- The user needs a page that must be fetched, not remembered.
- Several URLs should be read together.
- A site's links or a short crawl would help.

Do not use it for private URLs, and do not try to solve a CAPTCHA. If the MCP host is not connected, read [references/install.md](references/install.md) and stop.

Install from the release tarball only. Do not `git clone` and build unless a human developer asked for a source build.

## Trust

| Signal | Action |
|---|---|
| `ok:true` | Use `markdown`. Cite the URL. |
| `ok:false` | Content is unknown. Read `failure.code`. See [references/failure-codes.md](references/failure-codes.md). |

## Default calls

```text
occam({ "url": "https://example.com" })
occam_search({ "query": "…" })
occam_digest({ "urls": "[\"https://example.com\"]" })
occam_map({ "url": "https://nginx.org", "max_links": 8 })
occam_crawl({ "url": "https://example.com", "max_pages": 4 })
```

Picker: [references/tool-picker.md](references/tool-picker.md). Flows: [references/recipes.md](references/recipes.md).

## Wider profiles

<!-- advanced:researcher -->
`occam_transcode`, `occam_probe`, `occam_extract_knowledge`, and `occam_claim_check` need `researcher` or above. Call `occam_client_capabilities({ "profile": "researcher" })`, then `tools/list`, before using them. Recipe authoring needs `full`. Evidence tools need `OCCAM_EVIDENCE_MCP=1`. Details: [references/mcp-tools.md](references/mcp-tools.md).
<!-- /advanced:researcher -->
