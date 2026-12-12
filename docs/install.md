# Install

Install Occam from the published tarball, then connect your AI app. The long agent contract is [INSTALL.md](../INSTALL.md).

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

## Before you run it

- Node.js 20 or newer, on `PATH`.
- The `cosign` CLI, when the release manifest declares `signaturePolicy=required-cosign-v1`. The bootstrap then checks the Cosign bundle and fails closed if `cosign` is missing. SHA-256 is always checked. A later check of the host binary can skip Cosign and print a warning. Signature checks do not make page text true.
- No .NET SDK.

Published RIDs are `win-x64`, `linux-x64`, and `osx-arm64`. Other architectures are rejected before download.

## One command

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.ps1 | iex
```

Linux x64 / macOS Apple Silicon:

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.sh | bash
```

The script downloads `ff-occam-<version>-<rid>.tar.gz`, checks the manifest, extracts to `~/.local/share/ff-occam`, runs doctor, and runs `occam connect`.

## npm

`npx ff-occam@1.3.0` and `npm install -g ff-occam@1.3.0` are experimental. The command name is `ff-occam`, not `occam`. That package does not run `occam connect` or `occam doctor`.

## What you should see

The installer reports Ready only after the host check. The default profile is reader. Do not treat a tools list of every core tool as the success check for that profile.

Next: [quick start](quick-start.md).
