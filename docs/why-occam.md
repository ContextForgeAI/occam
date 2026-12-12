# Why Occam

Occam is the local reader that either shows the page it just fetched or says, in a typed code, that it did not.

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

## First call

```text
occam({ "url": "https://example.com" })
```

That call is on the default profile. One URL, no other arguments. Several URLs are one `occam_digest`, not a loop of reads.

## What you can count on

| Situation | What you get |
|---|---|
| The fetch worked | `ok:true` and `markdown` |
| The fetch did not | `ok:false` and `failure.code` |
| The page is a challenge | `failure.code` `captcha_or_challenge`. `occam` does not add an action field |
| You wanted a receipt | Nothing, until you enable evidence |

## What this is not

Occam will not pretend to be Chrome's TLS stack, and it will not clear a CAPTCHA. Those refusals are deliberate. The dated latency comparison, including where Occam is slower, is on [quality](quality.md).

## Wider tools

<!-- advanced:researcher -->
`occam_transcode` is the advanced reader. Enable `researcher` or `full` as described in [choosing a tool](choosing-a-tool.md#enable-researcher-or-full). It is not the default call.
<!-- /advanced:researcher -->
