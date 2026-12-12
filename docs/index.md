# Occam

Occam reads a live URL into compact Markdown for an agent, or it refuses with a typed `ok:false`.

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

The first call on a fresh install is `occam` with a URL. `npx ff-occam@1.3.0` is an experimental host-only launcher. The guarded install is the release tarball:

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.ps1 | iex
```

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.sh | bash
```

## Start here

| Step | Page |
|---|---|
| Install | [install.md](install.md) |
| Connect, verify, first call | [quick-start.md](quick-start.md) |
| Pick a tool for the task | [choosing-a-tool.md](choosing-a-tool.md) |
| Why this shape | [why-occam.md](why-occam.md) |

## Use

| Topic | Page |
|---|---|
| Parameters, generated from code | [tools-reference.md](tools-reference.md) |
| Trust, backends, profiles | [concepts.md](concepts.md) |
| Search, digest, map, crawl, recipes | [playbooks.md](playbooks.md) |
| What a failure code means | [failure-codes.md](failure-codes.md) |
| When a call goes wrong | [troubleshooting.md](troubleshooting.md) |
| Settings, generated from code | [configuration.md](configuration.md) |
| stdio, Streamable HTTP, WebSocket | [transports.md](transports.md) |
| Receipts and experimental tools | [receipts.md](receipts.md) |
| What Occam will not do | [security.md](security.md) |
| Dated comparison | [quality.md](quality.md) |

Older chapters remain on disk until the next docs pass. They are not the front door. Per-tool chapters: [tools/index.md](tools/index.md).
