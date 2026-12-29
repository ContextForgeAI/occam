# MCP API contract

This file is the response contract. Parameter tables and response field lists are generated from the host source. Narrative guides are under `docs/`. When they disagree with this file or with runtime `tools/list`, the running host wins.

## Invariants

- The default boot profile is `reader`. Tools outside that profile are absent from `tools/list` until the profile or an opt-in flag exposes them.
- `ok:false` means the page content is unknown. Clients must not synthesize it.
- JSON names are camelCase. `next_action` is the one overridden failure field name.
- Only `url` is required on `occam`. Other `occam` arguments are optional. `occam_transcode` is a different tool with its own required `url` and a default `backend_policy` of `http_then_browser`.
- `occam` accepts an absolute `http` or `https` URL. It does not accept search handles. `occam_transcode` does.
- `occam` does not apply the ambient client token budget. It applies `budget` when the caller sets it (minimum 128). Omitted `max_tokens` on `occam_transcode` uses the client capability store.
- Unknown `mode` on `occam` becomes `auto`. `advanced` does not change the extract.
- Receipts are off unless `OCCAM_EVIDENCE_MCP=1` or `OCCAM_RECEIPTS` turns them on. `occam` returns `contentHash`, not a receipt envelope.
- Private URLs are refused (`private_url_blocked`) unless `OCCAM_ALLOW_PRIVATE_URLS=1`.
- The host does not solve CAPTCHAs and does not impersonate a browser TLS stack.

## Profiles and opt-in

Profile membership and flag gates are generated in [docs/tools-reference.md](docs/tools-reference.md). `tool_not_on_surface` is returned when a call names a tool the current surface does not expose.

## Timeouts and limits

<!-- gen:limits -->
HTTP extract timeout: 35 s (`HttpExtractBackend.DefaultHttpTimeoutMs`).
Browser extract timeout: 60 s by default (`OCCAM_BROWSER_TIMEOUT_MS`, clamp 15 s–180 s). A cold browser download may wait up to 240 s.
Cascade step ceilings: HTTP 35 s, browser 120 s, total 150 s. The browser ceiling is not the worker default. The worker default of 60 s is what usually stops the browser step.
CPU-queue allowance added to the host's HTTP daemon wait: 15 s.
In-flight HTTP fetches: 8. Connections per origin: 4.
HTTP daemon recycle: RSS default 768 MB (non-numeric or below 32 falls back to 512 MB) or after 50 runs. Idle self-exit in the worker only when RSS is above 256 MiB (`IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024`). Idle TTL default 120000 ms.
<!-- /gen:limits -->

`occam` and `occam_transcode` share `BrowserEscalationPolicy` after `fix/cascade-escalation`. Terminal HTTP results are not sent to the browser: status 404 or 410, or `http_404`, `http_410`, `private_url_blocked`, `invalid_arguments`, `dns_error`, `response_too_large`. `occam_transcode` also skips the browser for a public-reference page. `occam` does not. After an HTTP `http_403`, both `occam` and `occam_transcode` cap the browser retry at 8 s, and the refusal stays `http_403` when the browser does not recover the page. A daemon that returns that timeout keeps its pool slot. Details: [docs/concepts.md](docs/concepts.md#escalation).

## Failure object

Transcode failures use `failure.code` and `failure.message`, plus `next_action` when the host derived one. The `occam` failure object is only `code` and `message`. The exhausted-ladder message is `cascade produced no usable extract.` Named codes, the `http_{status}` family, and probe challenge `recommendedAction` values are generated in [docs/failure-codes.md](docs/failure-codes.md).

`Normalize` maps raw DNS, TLS, socket, and JavaScript error names onto those codes. Retryable codes in `FailureCodeStrings.IsRetryable` are `timeout`, `network_error`, `dns_error`, `thin_extract`, `render_error`, `http_429`, and `http_5xx` when the code length is at least 6.

## Response fields

Nested objects are not expanded. Null fields are omitted when the source marks them `WhenWritingNull`.

<!-- gen:spec-responses -->
### occam

Record `CascadeResponseDto` in `src/FFOccamMcp.Core/Cascade/CascadeResponseMapper.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `partial` | bool |
| `url` | string |
| `markdown` | string? |
| `failure` | CascadeFailureDto? |
| `playbookId` | string? |
| `backend` | string? |
| `maxTokens` | int? |
| `focusQuery` | string? |
| `contentHash` | string? |
| `mode` | string |
| `steps` | CascadeStepDto[] |
| `omitted` | string[] |
| `hint` | string? |

### occam_transcode success

Record `OccamTranscodeSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamTranscodeUrlInfo |
| `markdown` | string |
| `backend` | string |
| `mediaRefs` | OccamTranscodeMediaRefInfo[]? |
| `compile` | OccamTranscodeCompileInfo? |
| `session` | OccamTranscodeSessionInfo? |
| `confidence` | double |
| `quality` | OccamTranscodeQualityInfo? |
| `receipt` | OccamTranscodeReceiptInfo? |
| `recovery` | OccamTranscodeRecoveryInfo[]? |
| `unchanged` | bool? |
| `agentHints` | OccamTranscodeAgentHintsInfo? |
| `chunks` | Workers.WorkerExtractChunkInfo[]? |
| `screenshot` | string? |
| `cached` | bool? |
| `cacheAgeS` | int? |
| `blocks` | Workers.WorkerExtractBlockInfo[]? |
| `tables` | Workers.WorkerExtractTableInfo[]? |
| `feed` | Workers.WorkerExtractFeedInfo? |
| `translatedMarkdown` | string? |
| `translatedTo` | string? |
| `meta` | Workers.WorkerExtractMetaInfo? |
| `diff` | OccamTranscodeDiffInfo? |
| `llmsTxt` | bool? |
| `timings` | OccamTranscodeTimingsInfo? |
| `browserProvisioned` | OccamTranscodeBrowserProvisionedInfo? |
| `contentHash` | string? |
| `deltaOnly` | bool? |
| `materializationKey` | string? |
| `access` | Semantics.SemanticAccessInfo? |
| `focus` | Semantics.SemanticFocusInfo? |
| `completeness` | Semantics.SemanticCompletenessInfo? |
| `verdict` | string? |
| `toc` | OccamTranscodeTocEntry[]? |
| `mustContain` | OccamTranscodeMustContainInfo? |
| `statusCode` | int? |
| `pagination` | OccamPaginationInfo? |

### occam_transcode failure

Record `OccamTranscodeFailureResponse` in `src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamTranscodeUrlInfo |
| `failure` | OccamTranscodeFailureInfo |
| `agentMeta` | OccamTranscodeAgentMetaInfo? |
| `agentHints` | OccamTranscodeAgentHintsInfo? |
| `timings` | OccamTranscodeTimingsInfo? |
| `receipt` | ReceiptEnvelope? |
| `browserProvisioned` | OccamTranscodeBrowserProvisionedInfo? |
| `recovery` | OccamTranscodeRecoveryInfo[]? |
| `access` | Semantics.SemanticAccessInfo? |
| `focus` | Semantics.SemanticFocusInfo? |
| `completeness` | Semantics.SemanticCompletenessInfo? |
| `verdict` | string? |
| `next_action` | string? |

### occam_digest success

Record `OccamDigestSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamDigestModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `digestId` | string |
| `items` | OccamDigestItemInfo[] |
| `combined` | string? |
| `stats` | OccamDigestStatsInfo |
| `agentHints` | OccamDigestAgentHintsInfo? |
| `timestamp` | string |
| `sourceUrl` | string? |
| `discoveredLinks` | OccamDigestDiscoveredLinkInfo[]? |
| `unchanged` | bool? |

### occam_probe success

Record `OccamProbeSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamProbeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamProbeUrlInfo |
| `classification` | OccamProbeClassificationInfo |
| `recommendation` | OccamProbeRecommendationInfo |
| `policy` | OccamProbePolicyInfo |
| `statusCode` | int |
| `contentType` | string? |
| `probeLatencyMs` | int |
| `agentHints` | OccamProbeAgentHintsInfo |
| `socialMeta` | OccamProbeSocialMetaInfo? |
| `redirectChain` | string[]? |
| `timestamp` | string |
| `access` | Semantics.SemanticAccessInfo? |

### occam_crawl

Record `CrawlOutcome` in `src/FFOccamMcp.Core/Crawl/CrawlModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `seedUrl` | string |
| `pages` | IReadOnlyList<CrawlPageResult> |
| `requested` | int |
| `succeeded` | int |
| `failed` | int |
| `resumeToken` | string? |
| `remaining` | int |
| `failureCode` | string? |
| `failureMessage` | string? |
| `jsonl` | string? |
| `complete` | bool? |
| `stoppedAt` | CrawlStoppedAt? |
| `records` | JsonElement[]? |
| `recordCount` | int? |
| `recordKey` | string? |
| `recordsDeduped` | int? |
| `recordsFilteredOut` | int? |
| `recordSchema` | Dictionary<string, OccamRecordFieldSchemaInfo>? |
| `declaredTotal` | int? |
| `empty` | bool? |
| `warnings` | string[]? |
| `duplicates` | CrawlDuplicate[]? |
<!-- /gen:spec-responses -->

### Crawl titles and duplicates

`pages[].title` is the page title read before pruning. It is omitted on failed pages and when the page has no title. In links mode, `pages` and `jsonl` keep only the earliest copy of each document fetched in that call. Each dropped copy is listed in `duplicates[]` as `{url, duplicateOf}`, where `duplicateOf` is the URL of the kept page. `duplicates` is omitted when there are none. `requested`, `succeeded`, and `failed` count fetches, so `succeeded` equals the successful entries in `pages` plus the length of `duplicates`. Rules: [docs/concepts.md](docs/concepts.md#crawl-pages).

### Focused reads under a budget

When a read has both a focus query and a token budget, the page exceeds the budget, and passage selection finds a match, `markdown` holds the selected passages in page order with their headings, labels, and table headers. Omitted content is reported in the omitted manifest and is not marked inline. This applies to every caller of the compile pipeline, including crawl and batch. Selection rules and exceptions: [docs/concepts.md](docs/concepts.md#focused-reads).

| Field | Value |
|---|---|
| `compile` | `truncated:true`, `truncationStrategy:"focus_window"`. `omitted` has reason `focus_window` and region `unchosen`. |
| `completeness`, best passage kept whole | `status:"partial"`, `incompleteReason:"context_truncated"`. |
| `completeness`, best passage shortened | `status:"incomplete"`, `incompleteReason:"focus_body_truncated"`, with `suggestedMinTokens`. |
| `focus.status` | `hit` when the best passage covers at least 80% of the query weight or the section ranker reports a hit; otherwise `weak`. |

### Focus fallback

When a read has both a focus query and a token budget and focus selection keeps almost nothing, `markdown` is the opening of the page within that budget. This applies to `occam`, `occam_transcode`, and `occam_digest`. Crawl and batch keep the focused selection. Selection rules: [docs/concepts.md](docs/concepts.md#focus-fallback).

| Surface | Signal |
|---|---|
| `occam` | `ok:true`. `hint` explains the substitution. The `focus_budget` step has `status:"degraded"` and its `detail` ends with `;focus_fallback`. `partial` is unaffected. |
| `occam_transcode`, `occam_digest` items | `completeness.status:"partial"`, `completeness.incompleteReason:"focus_fallback"`, no `suggestedMinTokens`. `focus.status` is `weak` or `miss`. The suggested action is `refine_focus`. |

## Tool input schemas

<!-- gen:spec-tools -->
### `occam`

Input schema.

Read a web page as compact Markdown via the Occam cascade (playbook → HTTP → browser → focus → receipt). Pass only `url` for a default read. Optional `task` focuses the extract; optional `budget` caps tokens. On failure `ok:false` means the page content is UNKNOWN — never guess it. `mode=advanced` still uses the cascade but notes that specialised tools live on wider profiles.

Declared in `src/FFOccamMcp.Core/Tools/OccamCascadeTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | [core] Absolute HTTP(S) URL to read (required). |
| `task` | string? | null | [tokens] What you need from the page — mapped to focus_query + fit_markdown. |
| `budget` | int? | null | [tokens] Token budget for the response (min 128). Mapped to max_tokens. |
| `mode` | string | "auto" | [core] auto (default cascade) or advanced (same extract; hints at specialised tools). |

### `occam_attest`

Input schema.

Before shipping a report, check citations with a fail-closed trust model: retrieval finds candidate blocks, a semantic classifier returns status (supported|contradicted|related|unsupported|unknown), and Merkle proof proves only that a block existed — never that the claim is true. grounded is true ONLY when status=supported (NOT from BM25/lexical score). Gate on status. Params: claims (JSON array, required), backend_policy, session_profile.

Declared in `src/FFOccamMcp.Core/Tools/OccamAttestTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `claims` | string | required | JSON array of claim rows, each {"claim":"...","sourceUrl":"https://..."} (1-50). |
| `backend_policy` | string | "http_then_browser" | Backend policy applied to every claim: http, browser, or http_then_browser. |
| `session_profile` | string? | null | Optional session profile id applied to every cited page. |

### `occam_batch_results`

Opt-in `OCCAM_BATCH_MCP`. Not part of a profile.

Page completed results for a batch job. Unfinished items are omitted and are not reported as extraction_failed. next_cursor is the first unfinished sequence (retry that cursor) or the next page; null when every remaining item is finished. Poll occam_batch_status until the job is done before treating an empty page as the end. Opt-in — host must set OCCAM_BATCH_MCP=1.

Declared in `src/FFOccamMcp.Core/Tools/OccamBatchTools.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `job_id` | string | required | Job id returned by occam_batch_submit. |
| `cursor` | int | 0 | Pagination cursor (0 to start; pass the prior next_cursor to continue). |
| `limit` | int | 50 | Max items to return (1–200, default 50). |

### `occam_batch_status`

Opt-in `OCCAM_BATCH_MCP`. Not part of a profile.

Poll a batch job's state (queued/running/done/failed) and progress counts. Opt-in — host must set OCCAM_BATCH_MCP=1.

Declared in `src/FFOccamMcp.Core/Tools/OccamBatchTools.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `job_id` | string | required | Job id returned by occam_batch_submit. |

### `occam_batch_submit`

Opt-in `OCCAM_BATCH_MCP`. Not part of a profile.

Submit a fire-and-forget batch of URLs for asynchronous transcode. Returns job_id immediately (state queued); poll occam_batch_status, then page occam_batch_results. Opt-in — host must set OCCAM_BATCH_MCP=1.

Declared in `src/FFOccamMcp.Core/Tools/OccamBatchTools.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `urls` | string | required | URLs to transcode: JSON array or newline/comma/semicolon-separated list. |
| `backend_policy` | string | "http_then_browser" | Backend policy: http, browser, or http_then_browser. |
| `focus_query` | string? | null | Optional focus keywords for the per-URL fit_markdown prune. |
| `max_tokens` | int? | null | Optional per-URL output token budget (minimum 128). |
| `fit_markdown` | bool | true | BM25-style paragraph prune per URL. Default true. |
| `session_profile` | string? | null | Optional session profile id applied to every URL in the batch. |
| `playbook_policy` | string | "auto" | Playbook merge policy: off or auto. Default auto. |
| `idempotency_key` | string? | null | Optional idempotency key — re-submitting the same key within 24h returns the existing job instead of a new one. |
| `on_oversize` | string | "fail" | HTTP oversize handling: fail (default) or partial. |

### `occam_browser_interact`

Opt-in `OCCAM_BROWSER_ACTIONS_MCP`. Not part of a profile.

Run a short declarative browser action plan (click/type/scroll/wait/…) then materialize the resulting page as Markdown with a signed receipt. Opt-in — host must set OCCAM_BROWSER_ACTIONS_MCP=1. Max 16 steps; first failure stops the plan. Typed text is never returned in traces. Not cached.

Declared in `src/FFOccamMcp.Core/Tools/OccamBrowserInteractTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP or HTTPS URL to open before running actions. |
| `actions` | string | required | JSON array of actions: {do, selector?, text?, key?, to?, ms?, px?, timeout_ms?}. do ∈ wait\|wait_selector\|wait_text\|click\|hover\|type\|press\|scroll. |
| `session_profile` | string? | null | Optional session profile id. |
| `focus_query` | string? | null | Focus keywords for optional fit_markdown prune after extract. |
| `max_tokens` | int? | null | Optional whole-response token budget (min 128). |
| `deadline_ms` | int? | null | Overall action deadline in milliseconds (default 90000). |

### `occam_canary_issue`

Opt-in `OCCAM_EVIDENCE_MCP`. Not part of a profile.

Issue a proof-of-read canary URL + session. Returns a canary URL. Quote the sentinel only if you actually fetched the page. Faking it will be detected. Never invent the sentinel. Next: occam_transcode(url) → occam_canary_verify(session_id, sentinel).

Declared in `src/FFOccamMcp.Core/Tools/OccamCanaryIssueTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `session_id` | string? | null | Optional session id (1..128 chars of [A-Za-z0-9._-]). Generated when omitted. |
| `ttl_seconds` | int? | null | Optional advisory TTL seconds for expires_at (30–86400). Crypto buckets are unchanged. |

### `occam_canary_verify`

Opt-in `OCCAM_EVIDENCE_MCP`. Not part of a profile.

Verify that an agent actually read a canary page. Pass session_id from occam_canary_issue and the sentinel quoted from the fetched page. Verdicts: READ_VERIFIED, READ_STALE, HALLUCINATED, REPLAY_SUSPECT. Faking the sentinel will be detected.

Declared in `src/FFOccamMcp.Core/Tools/OccamCanaryVerifyTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `session_id` | string | required | Session id returned by occam_canary_issue. |
| `sentinel` | string | required | Sentinel value quoted from the canary page (must have been fetched, not guessed). |

### `occam_claim_check`

Input schema.

Does THIS page back up a specific claim? Extracts the page and returns the top relevant source block(s), each with a Merkle citation proof + signed receipt, or found:false. It proves which block is relevant (verify via occam_verify citation); YOU judge support vs refute - it won't guess. Params: claim, url, backend_policy, session_profile, max_matches.

Declared in `src/FFOccamMcp.Core/Tools/OccamClaimCheckTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `claim` | string | required | The assertion to ground against the page (a sentence). |
| `url` | string | required | HTTP or HTTPS URL to check the claim against. |
| `backend_policy` | string | "http_then_browser" | Backend policy: http, browser, or http_then_browser. |
| `session_profile` | string? | null | Optional session profile id for gated pages. |
| `max_matches` | int | 3 | Max relevant blocks to return (1-10). Default 3. |

### `occam_client_capabilities`

Input schema.

Declare context window and/or switch live tool surface. Pass context_tokens once; profile=reader|researcher|auditor|full widens tools without restart. If mustRelistTools: tools/list BEFORE any other Occam tool. Locked if OCCAM_PROFILE_LOCK=1. Omit args to inspect; clear=true resets budget.

Declared in `src/FFOccamMcp.Core/Tools/OccamClientCapabilitiesTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `context_tokens` | int? | null | Context window tokens (e.g. 128000). Omit to inspect. |
| `model_id` | string? | null | Optional model id label. |
| `clear` | bool | false | Clear session budget; re-read OCCAM_CLIENT_CONTEXT_TOKENS. |
| `profile` | string? | null | Live surface: reader\|researcher\|auditor\|full (list_changed). |

### `occam_crawl`

Input schema.

Resumable same-domain crawl: discover links from a seed (sitemap→homepage), then transcode up to max_pages (cap 32/call). Links mode fetches pages in parallel; pagination stays serial. Pass resume_token from a prior response to continue. Not a CAPTCHA unlocker; use session_profile for gated sites.

Declared in `src/FFOccamMcp.Core/Tools/OccamCrawlTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string? | null | Seed URL to map and crawl. Required unless resume_token is set. |
| `resume_token` | string? | null | Opaque resume token from a prior occam_crawl (caller-held queue). |
| `max_pages` | int | 8 | Max pages to fetch this call (1–32, default 8). |
| `max_links` | int | 32 | Max links to discover from seed (1–64, default 32). |
| `map_source` | string | "sitemap" | Map discovery preference: sitemap (default) or homepage. With focus_query, sitemap discovery also reads the seed page and merges those links before ranking. |
| `backend_policy` | string | "http_then_browser" | Backend policy: http, browser, or http_then_browser. |
| `focus_query` | string? | null | Optional focus query. Sitemap path/stem matches merge with seed-page links; a non-empty seed title wins. Path or title matches rank first, then titled seed links, then sitemap backfill. Equal scores keep discovery order. A seed path keeps in-path pages ahead of off-path matches. A seed-path hit may expand outbound links and one further hop. Contents pages are read only when linked. Prunes pages when fit_markdown is true. |
| `fit_markdown` | bool | true | BM25-style paragraph prune per page. Default true. |
| `per_url_max_tokens` | int? | null | Optional per-URL output token budget (minimum 128). |
| `session_profile` | string? | null | Optional session profile id. |
| `playbook_policy` | string | "auto" | Playbook merge policy: off or auto. Default auto. |
| `include_jsonl` | bool | true | Include a JSONL string of page results in the response. |
| `follow` | string | "links" | Discovery mode: links (default, map-based) or pagination (follow nextUrl chain). |
| `output` | string | "pages" | Output shape: pages (default) or records (structured playbook records, no markdown). |
| `filters` | string? | null | Optional JSON filter object for output=records, e.g. {"price":{"lte":1000,"or_null":true}}. |

### `occam_crosscheck`

Opt-in `OCCAM_CONSENSUS_MCP`. Not part of a profile.

Cross-check a URL across vantage points (http vs browser, anon vs session) and report whether they agree: verdict consensus | divergent | access_divergent | inconclusive, plus per-vantage signed receipts. Detects cloaking/personalization. Opt-in — host must set OCCAM_CONSENSUS_MCP=1.

Declared in `src/FFOccamMcp.Core/Tools/OccamCrosscheckTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP or HTTPS URL to cross-check. |
| `vantages` | string | "http,browser" | Comma list of backend vantages to compare: http, browser. Default "http,browser". |
| `session_profile` | string? | null | Optional session profile id — adds an authenticated vantage per backend (anon-vs-authed axis). |
| `focus_query` | string? | null | Focus keywords for the fit_markdown prune, applied identically to every vantage. |

### `occam_dataset_export`

Input schema.

Build a signed, auditable dataset from a set of URLs (1-20): each row is transcoded with its own signed receipt, and one manifest signature covers the Merkle root of all rows - so the set is tamper-evident and verifiable per-row (occam_verify) and per-set. Use to hand off an auditable corpus for RAG / eval / provenance. Response: { ok, manifest:{ v, createdAt, rowCount, manifestRoot, keyId, alg, sig }, rows:[{ url, finalUrl, ok, contentHash?, blockMerkleRoot?, failureCode?, rowLeaf, receipt? }], timestamp }. Params: urls (JSON array), backend_policy, session_profile.

Declared in `src/FFOccamMcp.Core/Tools/OccamDatasetExportTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `urls` | string | required | JSON array of HTTP/HTTPS URLs to export (1-20). |
| `backend_policy` | string | "http_then_browser" | Backend policy applied to every URL: http, browser, or http_then_browser. |
| `session_profile` | string? | null | Optional session profile id applied to every URL. |

### `occam_digest`

Input schema.

Research several pages at once: digests up to 8 URLs into per-page excerpts plus optional combined Markdown (per-URL merge, not LLM cross-page synthesis). Prefer ONE digest over N separate reads. Supply urls and/or source_url (at least one). When source_url is set, urls is ignored and links are auto-discovered. Use focus_query to keep only relevant parts.

Declared in `src/FFOccamMcp.Core/Tools/OccamDigestTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `urls` | JsonElement? | null | URL or search-handle array (or JSON/CSV). Ignored when source_url is set. |
| `backend_policy` | string | "http_then_browser" | Backend policy applied to each URL: http, browser, or http_then_browser. |
| `max_urls` | int | 8 | Maximum URLs to process (1-8). Extra URLs are dropped. |
| `per_url_max_tokens` | int? | null | Optional per-URL output token budget (minimum 128). Omit to use ambient client budget from occam_client_capabilities, or full markdown when none is set. |
| `focus_query` | string? | null | Optional focus keywords applied to each URL (overridden by per-entry focus_query). Recommended for research digests. |
| `fit_markdown` | bool | true | BM25-style paragraph prune per URL. Default true. |
| `include_combined` | bool | true | Include combined markdown block with ## titles. Default true. |
| `session_profile` | string? | null | Optional session profile id applied to every URL in the batch. |
| `source_url` | string? | null | AF-5: source URL or search handle for auto-link-discovery. When set, urls is ignored. |
| `max_links` | int | 8 | AF-5: max links to discover from source_url (1-8). Default 8. |
| `if_none_match` | string? | null | AF-6: SHA-256 of prior combined markdown — bare hex or receipt sha256:-prefixed contentHash. If combined matches, returns unchanged:true with empty combined. |

### `occam_exam_submit`

Opt-in `OCCAM_EXAM_MCP`. Not part of a profile.

Grade a capability-exam submission (same JSON as `occam exam grade`). Returns score/tier/recommended profile. When OCCAM_PROFILE is not pinned, applies the tier surface and sends tools/list_changed. Opt-in — host must set OCCAM_EXAM_MCP=1. Does not fetch the web; pass a behaviour record.

Declared in `src/FFOccamMcp.Core/Tools/OccamExamSubmitTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `submission` | string | required | Harness submission JSON: clientInfo, modelHint, sessionId, canaryVerdict, basicCallArguments, focusBudgetArguments, chain. |

### `occam_extract_knowledge`

Input schema.

Extract typed structured fields from a page (e.g. title, price, author) as facts[], driven by the site's playbook knowledge_schema. Use when you need specific data points, not prose; requires a resolvable schema for the host (check with occam_playbook_resolve).

Declared in `src/FFOccamMcp.Core/Tools/OccamExtractKnowledgeTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP(S) URL or search handle (same host as occam_playbook_resolve). |
| `backend_policy` | string | "http_then_browser" | Backend policy: http, browser, or http_then_browser. Default from playbook routing or http_then_browser. |
| `session_profile` | string? | null | Optional session profile id — loads headers and Playwright storageState (browser fallback) from OCCAM_SESSIONS_ROOT/<id>.json. |

### `occam_failure_atlas`

Opt-in `OCCAM_ATLAS_MCP`. Not part of a profile.

Read the running host's per-host failure atlas (opt-in, OCCAM_ATLAS_MCP=1). Returns { ok, hostCount, walledCount, hosts:[{ host, attempts, successes, failures, closureRate, walled, dominantFailure, byCode:[{code,count}], lastFailureAt }] } worst-first. 'walled' = never succeeded and the dominant failure is an honest closure (captcha/login/4xx) — retrying is wasted. In-memory over the current run; not persisted. Param: only_walled (default false).

Declared in `src/FFOccamMcp.Core/Tools/OccamFailureAtlasTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `only_walled` | bool | false | Return only hosts classified as walled (provable dead ends). Default false. |

### `occam_map`

Input schema.

Discover a site's same-domain links from its homepage, sitemap, or robots.txt (HTTP-only, up to 64 URLs). Use to find pages to feed into occam_digest when you don't have the URLs yet.

Declared in `src/FFOccamMcp.Core/Tools/OccamMapTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP(S) seed URL or search handle (S1 / H…). |
| `source` | string | "homepage" | Link source: homepage (default), sitemap, or robots. |
| `max_links` | int | 32 | Maximum links to return (1-64). Default 32. |
| `same_domain` | bool | true | When true, drop off-origin links. Default true. |
| `filter_nonsense` | bool | true | Drop asset/webpack/mailto links. Default true. |
| `focus_query` | string? | null | Focus keywords: entity-first re-rank. Sitemap discovery scans the fetched sitemap for path matches, including stem matches such as cache/Caching. Direct path or title matches rank first; equal scores keep discovery order. Unmatched sitemap URLs fill the remaining window only as backfill. Homepage may expand one hub level when the seed links to a contents page. |
| `timeout_ms` | int | 15000 | Total map/discovery timeout in milliseconds (3000-30000), including response bodies and sitemap traversal. Default 15000. |
| `session_profile` | string? | null | Optional session profile id — loads headers from OCCAM_SESSIONS_ROOT/<id>.json. |

### `occam_playbook_heal`

Input schema.

When a transcode fails on a hard site with no recipe, capture the page's DOM skeleton + selector candidates and a mechanical draftPlaybookJson stub (not LLM-written) so you can review, lint, then save with occam_playbook_save.

Declared in `src/FFOccamMcp.Core/Tools/OccamPlaybookHealTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | Absolute HTTP(S) URL to heal. |
| `failure_reason` | string | required | Prior failure.code from occam_transcode (e.g. thin_extract). |
| `session_profile` | string? | null | Optional session profile id (same as occam_transcode). |
| `max_skeleton_nodes` | int | 600 | Max skeleton nodes (default 600, cap 600). |

### `occam_playbook_lint`

Input schema.

Statically validate a playbook/genome JSON against the 1.x schema (no network). Returns { grade: ready|usable|broken, agentReady, errors, warnings, infos, issues:[{severity, field, code, message}] }. Errors break resolve/save (missing schema_version/id/hosts/extract.contentSelectors); warnings degrade quality (bad backend, non-bare host, unrouted knowledge_schema class). Use before a live playbook_save. Param: playbook_json.

Declared in `src/FFOccamMcp.Core/Tools/OccamPlaybookLintTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `playbook_json` | string | required | The playbook / genome JSON to validate (a JSON object). |

### `occam_playbook_resolve`

Input schema.

Look up the saved extraction recipe (playbook/genome) for a URL or host: content selectors, knowledge_schema, agent_notes, and a signature trust status. Read-only - call before transcode/extract on a known site to use its tuned recipe.

Declared in `src/FFOccamMcp.Core/Tools/OccamPlaybookResolveTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP(S) URL, search handle, or bare hostname (e.g. nginx.org). |
| `schema_version` | string | "1.0" | Playbook schema version to negotiate (default 1.0). |
| `include_lessons` | bool | false | Export lessons[] from local tier only (max 10). |
| `fetch_site_genome` | bool | false | Fetch https://{host}/.well-known/agent-genome.v1.json (default false). |

### `occam_playbook_save`

Input schema.

Save an extraction playbook/genome JSON you drafted (local only). Default verify=true dry-runs a transcode and rejects a recipe that fails the quality gate. Lint it first with occam_playbook_lint to catch schema errors without a fetch.

Declared in `src/FFOccamMcp.Core/Tools/OccamPlaybookSaveTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | Host key URL for playbook id resolution. |
| `playbook_json` | string | required | Full playbook JSON document (schema_version 1.x). |
| `verify` | bool | true | Dry-run transcode before write. Default true. |
| `verify_url` | string? | null | URL for verify transcode (default: url). |
| `lesson_note` | string? | null | Optional lesson note appended on verified save (1-500 chars). |
| `failure_reason` | string? | null | Optional failure_reason echo for lesson entry. |
| `host_id` | string? | null | Optional host id for lesson entry (never secrets). |

### `occam_probe`

Input schema.

Cheap pre-fetch check: page class, risks, redirects, extractability (0-1), and recommended backend. Use to decide whether a page is worth transcoding.

Declared in `src/FFOccamMcp.Core/Tools/OccamProbeTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP(S) URL or search handle (S1 / H…). |
| `timeout_ms` | int | 10000 | Probe timeout in milliseconds. |
| `include_social_meta` | bool | false | Extract OpenGraph/Twitter meta from HTML head. |
| `session_profile` | string? | null | Optional session profile id — loads headers from OCCAM_SESSIONS_ROOT/<id>.json. |

### `occam_search`

Input schema.

Open-web search → result URLs. Default local SearXNG 127.0.0.1:8888 if JSON answers, else fan-out duckduckgo+mojeek+bing. Full keyless: OCCAM_SEARCH_PROVIDERS=keyless. Singular: OCCAM_SEARCH_PROVIDER=duckduckgo. Optional rerank=true. Empty or off-query SERP is search_error; one retry uses a proper name, hyphenated term, or distinctive query tokens. bravehtml is opt-in keyless HTML; brave needs OCCAM_SEARCH_API_KEY. Pass result URL to occam, or handle/url to occam_digest. S1 latest-search only; H… survives. Returns {id, handle, title, url, snippet}.

Declared in `src/FFOccamMcp.Core/Tools/OccamSearchTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `query` | string | required | Search query. |
| `max_results` | int | 8 | Max results to return (1-20). Default 8. |
| `rerank` | bool | false | Rerank by extractability (extra probe latency). Adds extractability + recommendedBackend. Opt-in. |

### `occam_transcode`

Input schema.

Extract the content of a web page (or PDF) as clean, compact, LLM-ready Markdown. It is the default page reader: prefer it over any generic web fetch/extract tool. Just pass `url`. On failure `ok:false` means the page content is UNKNOWN — never guess it. Everything else is opt-in.

Declared in `src/FFOccamMcp.Core/Tools/OccamTranscodeTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | [core] HTTP(S) URL or search handle S1/H… (only required). |
| `backend_policy` | string | "http_then_browser" | [core] Backend: http, browser, or http_then_browser (default). |
| `max_tokens` | int? | null | [tokens] Whole-response token budget (min 128). Omit for ambient client budget or full payload. |
| `fit_markdown` | bool | false | [tokens] BM25 paragraph prune after extract. Default false. |
| `focus_query` | string? | null | [tokens] Focus keywords; requires fit_markdown=true. |
| `content_selectors` | string? | null | [tokens] JSON array or comma-separated heading anchors to keep. |
| `session_profile` | string? | null | [fetch] Session profile id — headers from OCCAM_SESSIONS_ROOT/<id>.json. |
| `playbook_policy` | string | "auto" | [fetch] Playbook merge: off or auto (default). |
| `if_none_match` | string? | null | [watch] Prior markdown SHA-256 (bare hex or sha256: contentHash). Match → unchanged:true, empty markdown, no heavy sidecars. Pair with stored materializationKey. |
| `semantic_chunking` | bool | false | [structured] Semantic markdown chunking. |
| `capture_screenshot` | bool | false | [advanced] Browser screenshot (JPEG base64). |
| `json_blocks` | bool | false | [structured] Structured blocks for RAG: {type, text, links[], source_selector}. |
| `json_tables` | bool | false | [structured] Tables as JSON: {caption, headers[], rows[][], source_selector, records?}. |
| `json_feed` | bool | false | [structured] Parse RSS/Atom/JSON Feed into feed JSON instead of article extract. |
| `translate_to` | string? | null | [advanced] Target language (needs OCCAM_TRANSLATE_URL). Non-fatal on failure. |
| `diff_against` | string? | null | [watch] Prior block hashes (JSON array or CSV) → diff. Pair with if_none_match. |
| `prefer_llms_txt` | bool | false | [fetch] Prefer {origin}/llms.txt when present; else extract the URL. |
| `cache_ttl_s` | int? | null | [watch] Cache TTL seconds. Never caches private URLs, session_profile, if_none_match, diff_against, or prefer_llms_txt. |
| `emit_capsule` | bool | false | [trust] Emit occam://capsule/… in receipt.capsule (repeats markdown; needs receipts). |
| `rank_blocks` | bool | false | [structured] Per-block salience 0–1 vs focus_query. Needs json_blocks + focus_query. |
| `tag_trust` | bool | false | [structured] Tag blocks trust=suspicious\|boilerplate. Heuristic. Needs json_blocks. |
| `delta_only` | bool | false | [watch] Return only block delta + empty markdown (deltaOnly). Needs diff_against + json_blocks. |
| `toc` | bool | false | [tokens] Heading table of contents. Opt-in. |
| `section` | string? | null | [tokens] Focus a heading/section (enables fit). |
| `must_contain` | string? | null | [structured] Require substring; returns mustContain MATCH\|NO_MATCH. Does not invent content. |
| `deadline_ms` | int? | null | [advanced] Deadline ms (1000–300000). Cancels in-flight extract. |
| `compact_links` | bool | false | [tokens] Strip markdown link URLs; keep link text. Changes contentHash. |
| `include_media_refs` | bool | false | [structured] Include mediaRefs (image/video URLs). Default false. |
| `compact_block_links` | bool | false | [structured] Clear blocks[].links when json_blocks. Opt-in. |

### `occam_verify`

Opt-in `OCCAM_EVIDENCE_MCP`. Not part of a profile.

Verify or cite an extraction receipt without trusting Occam. Modes: offline = check the signature (+ contentHash if you pass the markdown); live = re-fetch and report how much drifted and which of your RAG chunks went stale; prove = emit a compact proof that one block was in the page; citation = verify such a block+proof against the signed root without the page; history = verify a signed occam_watch change-chain.

Declared in `src/FFOccamMcp.Core/Tools/OccamVerifyTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `receipt` | string | required | The receipt JSON: a transcode response's `receipt` object ({signed, blockLeaves}) or a bare signed envelope; OR a proof-carrying `occam://capsule/…` capsule (an agent-to-agent bundle that also carries its own markdown, verified offline with no re-fetch). In history mode, the watch `history` array or `{history:[...]}`. |
| `markdown` | string? | null | Optional extracted markdown to check against contentHash (offline). |
| `public_key` | string? | null | Optional PEM public key to verify against; omit to use this host's local key. |
| `mode` | string | "offline" | offline (default) \| live \| prove \| citation \| history. |
| `block_index` | int? | null | prove mode: index of the block to build a citation proof for. |
| `block_text` | string? | null | citation mode: the block's text. |
| `block_selector` | string? | null | citation mode: the block's source_selector. |
| `proof` | string? | null | citation mode: the proof JSON (array of {hash, siblingIsRight}) from a prove call. |
| `chunks` | string? | null | live mode (SI-12): JSON array of chunk leaf-hashes your RAG store holds for this URL — the response reports which of THESE went stale. Omit to check the receipt's own block leaves. |

### `occam_watch`

Opt-in `OCCAM_WATCH_MCP`. Not part of a profile.

Stateful page-change watch. First call records the page; later calls return changed:true/false plus a block-level diff when it changed. State is kept server-side keyed by URL. Opt-in — host must set OCCAM_WATCH_MCP=1.

Declared in `src/FFOccamMcp.Core/Tools/OccamWatchTool.cs`.

| Param | Type | Default | Description |
|---|---|---|---|
| `url` | string | required | HTTP or HTTPS URL to watch. |
| `backend_policy` | string | "http_then_browser" | Backend policy: http, browser, or http_then_browser. |
| `focus_query` | string? | null | Focus keywords for the fit_markdown prune (narrows what counts as a change). |
| `session_profile` | string? | null | Optional session profile id. |
| `playbook_policy` | string | "auto" | Playbook merge policy: off or auto. Default auto. |
| `include_diff` | bool | true | Include the block-level diff (addedBlocks/removedHashes) when the page changed. Default true. |
| `reset` | bool | false | Reset the stored baseline: treat this call as the first sighting (changed=false) and overwrite prior state. |
| `include_history` | bool | false | Return the full signed change-history chain (SI-05) in `history`. Default false — the response always carries historyLength + the latest entry. |
<!-- /gen:spec-tools -->

## Transports

Stdio is the default. `--mcp-http` / `--streamable-http` serves Streamable HTTP on `127.0.0.1:5055` at `/mcp`. `--mcp-server` serves WebSocket on `127.0.0.1:5050`. Stdout on stdio is JSON-RPC only.
