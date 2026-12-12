# Receipts

A receipt is an optional signature over bytes this install returned. It is integrity relative to a local key. It is not a statement that the page is true, and it is not proof that a model read the page.

## When a receipt exists

Receipts are off by default. `OCCAM_EVIDENCE_MCP=1` turns them on unless `OCCAM_RECEIPTS` says otherwise. `OCCAM_RECEIPTS=off` disables emission on the read path. It is not a promise that every signer in the process is idle.

## `OCCAM_RECEIPTS` is not a master switch {#occam_receipts-is-not-a-master-switch}

Playbook save can still sign a recipe when you are on the `full` profile and you save. Read-path receipts follow the flag above.

## Not Receipt v1 (`extract_knowledge` receipt) {#not-receipt-v1-extract_knowledge-receipt}

`occam_extract_knowledge` is a researcher tool. A field extract is not the same object as Receipt v1 on a transcode. Do not treat a facts array as a signed page transcript.

## Verify with the CLI {#verify-with-the-cli}

The host verb `occam verify` checks a receipt file offline. Exit `0` means the signature matches the local key and the supplied bytes. Exit `1` means it does not. Exit `2` means the command could not run the check. Offline verify does not fetch the URL again.

`occam_verify` the MCP tool is not on the default profile. It is registered only with `OCCAM_EVIDENCE_MCP=1`.

## Experimental {#experimental}

These tools are flags, not profiles. Leave them off unless you are doing that job.

| Flag | Tools |
|---|---|
| `OCCAM_EVIDENCE_MCP=1` | `occam_verify`, `occam_canary_issue`, `occam_canary_verify` |
| `OCCAM_WATCH_MCP=1` | `occam_watch` |
| `OCCAM_BATCH_MCP=1` | `occam_batch_submit`, `occam_batch_status`, `occam_batch_results` |
| `OCCAM_CONSENSUS_MCP=1` | `occam_crosscheck` |
| `OCCAM_ATLAS_MCP=1` | `occam_failure_atlas` |
| `OCCAM_BROWSER_ACTIONS_MCP=1` | `occam_browser_interact` |
| `OCCAM_EXAM_MCP=1` | `occam_exam_submit` |

Canary checks whether a sentinel string came back from a page this process served. It does not measure understanding. The exam tool grades a behavior record you submit. It does not run the tasks for the agent. `occam_crosscheck` compares vantages in this process only. `occam_attest` is a heuristic label. `grounded` is true only when that label is `supported`.
