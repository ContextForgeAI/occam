# Occam

Occam is a local MCP server that returns the live text of a URL as compact Markdown, or a typed `ok:false` when it does not know the page.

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

[![Release](https://img.shields.io/github/v/release/ContextForgeAI/occam?label=release)](https://github.com/ContextForgeAI/occam/releases/latest)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue.svg)](LICENSE)
[![Docs](https://img.shields.io/badge/docs-contextforgeai.github.io%2Foccam-0ea5e9)](https://contextforgeai.github.io/occam/)

## Install

Use the release tarball. Node.js 20+ is required. No .NET SDK. When the release manifest says `signaturePolicy=required-cosign-v1`, the `cosign` CLI must be on `PATH` before you start. That checks the archive signature. It does not mean the page text is true.

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.ps1 | iex
```

Linux x64 / macOS Apple Silicon:

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.sh | bash
```

`npx ff-occam@1.3.0` is experimental. It starts the MCP host only. It does not install the `occam` command. Full rules: [INSTALL.md](INSTALL.md).

## Connect

After install, the bootstrap runs `occam connect`. On its own:

```text
occam connect
```

It detects Cursor, Claude Code, Claude Desktop, Codex CLI, Gemini CLI, Hermes Agent, and OpenClaw. One host is wired automatically. Several hosts wait for a confirmation unless `OCCAM_CONNECT_ALL=1` or `occam connect --only cursor`. VS Code, Cline, Roo, Windsurf, Zed, and OpenCode need `--only` and are not validated end to end. Goose and Junie are manual.

`occam snippet` prints MCP JSON for the current `OCCAM_HOME`. It does not take `--help` as a help flag.

## Verify

`occam doctor` checks the runtime and workers.

`occam smoke` calls `occam_probe`. That tool is not on the default profile, so smoke is not the default-profile check.

## First call

Call `occam` with a URL. That tool is on the default profile.

```text
occam({ "url": "https://example.com" })
```

`ok:true` includes `markdown`. `ok:false` means the page text is unknown. Read `failure.code`. Do not fill the page in from memory.

## Expectations

Occam does not solve CAPTCHAs and does not impersonate a browser TLS stack. A challenge comes back as `ok:false` with `failure.code` `captcha_or_challenge`. A thin extract is a failed extract, not proof that the page was short. Receipts are off unless you turn evidence on. Latency on one dated corpus is in [Quality and performance](docs/quality.md).

## Next

| You want | Open |
|---|---|
| The short path | [docs/index.md](docs/index.md) · [quick start](docs/quick-start.md) |
| Which tool | [choosing a tool](docs/choosing-a-tool.md) |
| Parameters | [tools reference](docs/tools-reference.md) |
| Agents | [llms.txt](llms.txt) |
| Contract | [MCP_API_SPEC.md](MCP_API_SPEC.md) |
| Contributors | [AGENTS.md](AGENTS.md) |
