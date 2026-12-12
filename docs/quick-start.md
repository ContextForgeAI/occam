# Quick start

Install first ([install.md](install.md)), then connect, verify, and call `occam`.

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

## Connect

`occam connect` writes an MCP registration for a detected host.

| App | What works today |
|---|---|
| Cursor, Claude Code, Claude Desktop, Codex CLI, Gemini CLI, Hermes Agent, OpenClaw | Detected. One host connects without a prompt. |
| Several of those at once | The command asks. Set `OCCAM_CONNECT_ALL=1`, or `occam connect --only cursor` (also `claude-code`, `claude-desktop`, `codex`, `gemini`, `hermes`, `openclaw`). |
| VS Code / Copilot, Cline, Roo Code, Windsurf, Zed, OpenCode | `occam connect --only <id>` exists. It is not validated end to end. |
| Goose, Junie | Manual. `occam snippet` prints JSON. Passing `--help` to `snippet` is treated as a path, not as help. |

`occam connect --detect-only` lists hosts and does not edit configs. `occam connect --json` prints a machine-readable report.

## Verify

Run `occam doctor`.

Do not use `occam smoke` as the default-profile check. Smoke calls `occam_probe`, and that tool is not on the reader profile. `occam read` calls `occam_transcode`, which is also outside the default profile.

## First call

In the MCP client:

```text
occam({ "url": "https://example.com" })
```

A useful answer has `ok:true` and `markdown`. `ok:false` means you do not know the page. Read `failure.code` in [failure codes](failure-codes.md).

## Choose how you use AI {#choose-how-you-use-ai}

The same `occam` call is the first read in Cursor, Claude Code, and any other host that connected above.

## Path D — local Ollama (experimental) {#path-d-local-ollama-model-experimental}

`occam chat` starts an experimental local chat against Ollama plus Occam's web tools. It is optional. The first read is still `occam`.
