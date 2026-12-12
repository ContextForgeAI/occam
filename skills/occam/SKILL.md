---
name: occam
description: >-
  Live web extraction via FF-Occam MCP. Default call is occam with a URL.
  On ok:false the page is unknown — never substitute model memory.
license: AGPL-3.0-or-later
metadata:
  version: "1.4.0"
  homepage: https://www.npmjs.com/package/ff-occam
  mcp_package: "ff-occam"
---

# FF-Occam skill

Use this skill when the task needs the live text of a public URL. The default profile's call is `occam`.

<!-- gen:profile-summary -->
Default profile: 6 tools — `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`. Full catalog: 16. Widen with `occam_client_capabilities(profile=…)` or `OCCAM_PROFILE`.
<!-- /gen:profile-summary -->

## When to activate

- The user needs a page that must be fetched, not remembered.
- Several URLs should be read together.
- A site's links or a short crawl would help.

Do not use it for private URLs, and do not try to solve a CAPTCHA. If the MCP host is not connected, read [references/install.md](references/install.md) and stop.

Install from the release tarball only. Source builds are **not** supported for agents. Do not `git clone` and build unless a human developer asked for a source build.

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
