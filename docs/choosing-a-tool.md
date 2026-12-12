# Choosing a tool

Name the task, then call one tool that is on the default profile. Parameters are in the [tools reference](tools-reference.md).

| You need | Call |
|---|---|
| One page | `occam` with `url` |
| Several pages | `occam_digest` |
| Find pages on the web | `occam_search` |
| Find links on a site | `occam_map` |
| Walk a site | `occam_crawl` |
| Tell Occam your context window, or change profile | `occam_client_capabilities` |

Once per session, `occam_client_capabilities` with `context_tokens` lets later `occam` and `occam_digest` calls size themselves when you omit a budget. `occam` itself takes `budget` on that call. It does not use the ambient client budget.

`ok:false` means the content is unknown. A small `ok:true` page can be a real short page (`quality.verdict` `short_quality` on the transcode path). `thin_extract` is a bad extract.

## Enable researcher or full

<!-- advanced:researcher -->

The default profile hides the tools in this section. Switch without restarting the host:

```text
occam_client_capabilities({ "profile": "researcher" })
```

Then call `tools/list` before the next Occam tool. `OCCAM_PROFILE_LOCK=1` freezes the surface. Boot `OCCAM_PROFILE=full` starts on the full catalog and still allows a later switch unless the lock is set.

| You need | Profile | Call |
|---|---|---|
| Every extract knob (focus, tables, conditional re-read, backend) | researcher | `occam_transcode` |
| A cheap check before a read | researcher | `occam_probe` |
| Typed fields from a saved recipe | researcher | `occam_extract_knowledge` |
| Which block matches a claim string | researcher | `occam_claim_check` |
| A heuristic citation label | auditor | `occam_attest` |
| A signed row bundle | auditor | `occam_dataset_export` |
| Lint a recipe | auditor | `occam_playbook_lint` |
| Look up, draft, or save a recipe | full | `occam_playbook_resolve`, `occam_playbook_heal`, `occam_playbook_save` |

`occam_transcode` is the advanced reader. Its default `backend_policy` is `http_then_browser`. That path is not the same ladder as `occam`. See [concepts](concepts.md#escalation).

Evidence, watch, batch, cross-check, the failure atlas, browser actions, and the exam tool are flags, not profiles. They are described on [receipts](receipts.md#experimental).
<!-- /advanced:researcher -->
