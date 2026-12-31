# Changelog

All notable changes to **FFOccamMCP** (L0 core) are documented here.

Format based on [Keep a Changelog](https://keepachangelog.com/). Versioning: SemVer; `1.0.0-rc.1`…`1.0.0-rc.5` were release candidates; **`1.0.0` was first GA**; current public default is **`1.4.8`**.

Versions before 1.3.0 are in [CHANGELOG.archive.md](CHANGELOG.archive.md). Git history keeps both files.

## [Unreleased]

## [1.4.8] — 2026-12-31

This is the first published release after 1.4.6. Version 1.4.7 was tagged but never published, so its changes ship here.

### Changed

- **Quality notes:** `docs/quality.md` now covers Occam measurements on its own corpora, including misses and changes between releases.
- **Minimum Node.js 24.15:** Occam and its npm packages now require Node.js 24.15 or newer. Node.js 20 is out of support, and the updated dependencies need a newer runtime. Upgrade Node.js before updating Occam.
- **Updated dependencies:** the host uses MCP C# SDK 2.5. The workers use jsdom 31, undici 8, unpdf 3, and Playwright 1.66, which brings a newer Chromium. Worker HTTP requests stay on HTTP/1.1. PDF text extraction can space punctuation differently.
- **Cosign 3 release signatures:** release archives are signed with Cosign 3 in the Sigstore bundle format. The installer verifies these bundles with Cosign 3 or Cosign 2.4–2.x and asks for an upgrade on older versions. Bundles of earlier releases still verify.
- **Agent SDK dependencies:** `@ff-occam/agent-sdk` no longer depends on the unused `@modelcontextprotocol/sdk`.

- **Focused reads under a budget:** when a page is larger than the budget, Occam now ranks individual passages across the whole page. It can return single rows of a large table under their header, the relevant part of a long code block, and a term together with the description below it. Leftover budget is filled with nearby context. `completeness` is judged by the top-ranked passage. Pages that fit in the budget, browse queries, and oversized numbered procedures keep the previous selection.

- **Duplicate pages in crawl:** links-mode `occam_crawl` returns one copy when several URLs in the same call lead to the same document, including another format of that document. Dropped URLs are listed in the new `duplicates` field. `succeeded` still counts every successful fetch.

### Security

- **Archive extraction in `@ff-occam/mcp`:** the launcher unpacks the host archive with `tar` 8, which fixes path and symlink escapes present in `tar` 7.

### Fixed

- **Dockerfile:** the image builds again. The build stage receives the central package versions and `VERSION`, and the runtime image includes `profiles/`, `VERSION`, and the public MCP contract fingerprint.
- **Return values on multi-method pages:** when several methods on one page each have a `Return value` section, a focused question about what one of them returns now selects the section that belongs to that method. Identifiers such as `returnValue` and `returnCode` no longer count as the verb "return".
- **Agent SDK `research` on restricted profiles:** `research` requires only `occam_probe`, `occam_digest`, and `occam_map`. When playbook tools are unavailable, as on a locked `researcher` profile, it keeps the digest and reports the skipped stage in `warnings`.
- **Crawl titles:** `occam_crawl` now fills `pages[].title`, which was always empty.
- **Empty focused reads:** when a budgeted read with a focus query keeps almost nothing, as `top stories` could on a news front page, `occam`, `occam_transcode`, and `occam_digest` return the opening of the page within the budget. `occam` reports this in `hint` and marks the `focus_budget` step `degraded`. The other two set `completeness.incompleteReason` to `focus_fallback`. `occam read` prints the hint on stderr.

## [1.4.6] — 2026-12-29

### Fixed

- **Focused token budget:** a return question such as `What does Promise then return` keeps a later paragraph that names the method and states the return when the Return value sentence does not repeat that method name. A method name such as `then` stays a focus term even though it is an ordinary English stopword.

### Changed

- **Quality notes:** `docs/quality.md` records a 2026-12-29 UTC token-budget comparison on 18 documentation pages for this tree: Occam marker hits 17/17 at 128, 512, and 1500. The published `1.4.5` 16/17 table stays as a dated baseline.

## [1.4.5] — 2026-12-29

### Fixed

- **Focused token budget:** a `fit_markdown` + `focus_query` window keeps the answering definition, including the paragraph after an option label such as `--amend` or a directive `Syntax` table. A later mention of the same flag does not replace that definition. Dotted identifiers such as `path.basename` and `json.dumps` stay one term. A REPL, fenced example, or signature line does not outrank a later definition. A heading such as `## 5.2. The del statement` keeps the following definition, including after a child heading. When the budget cannot hold both a general introduction and a later paragraph that covers more of the query, the window keeps that later answer. If the answering paragraph exceeds the budget, the window keeps its opening. An oversized instruction still returns an honest omission unless a separate prose answer covers more of the query.
- **MCP client typed refusals:** `@ff-occam/mcp` returns the Occam JSON envelope when the host sets `isError` on `ok:false`. Probe `http_401` stays a typed refusal instead of a thrown `MCP tool failed`.
- **MCP client UTF-8:** `@ff-occam/mcp` reads host stdout as UTF-8, so a JSON-RPC line split inside a Cyrillic letter or emoji stays intact.
- **MCP handshake version:** the TypeScript client sends `clientInfo.version` from `@ff-occam/mcp` `package.json`.
- **Agent SDK status:** `probeAndTranscode`, `mapAndDigest`, `resolveAndExtract`, and `healAndSave` return the last stage's `ok` and keep the failure reason. `probeAndTranscode` passes `session_profile` to both probe and transcode.
- **Agent SDK profiles:** those recipes check `tools/list`, widen through `occam_client_capabilities` when the profile allows it, and name the missing tool when `OCCAM_PROFILE_LOCK=1`.
- **Agent SDK research:** a failure after a successful digest keeps probes, map, digest, and `combinedMarkdown`, and records a warning.
- **Token budget honesty:** when a sandwich cut falls back to a head cut, `compile.truncationStrategy` is `head_safe` and `omitted.regions` is `tail`.
- **TypeScript compile types:** `CompileInfo` includes `focus_window`, `focus_filtered`, `focus_filtered_and_budget`, and `omitted`.
- **Agent SDK tests:** `npm test` imports compiled `dist` and runs on Node.js 20. The test runner lists `*.test.js` files so Windows npm does not need to expand a glob.
- **CLI help:** `@ff-occam/mcp --help` lists 16 core tools and 6 reader tools.
- **Agent SDK peer range:** `@ff-occam/agent-sdk` accepts `@ff-occam/mcp` `>=1.4.4 <2`.

### Changed

- **Quality notes:** `docs/quality.md` records a 2026-12-28 UTC token-budget comparison on 18 documentation pages for this tree: Occam marker hits 16/17 at 128, 512, and 1500. The remaining miss is the exact MDN `Promise.then` marker `returns a new Promise`. The page also records the `heuristic-unicode-v1` error against tiktoken `o200k_base` and `cl100k_base`. The published `1.4.4` numbers stay as a dated baseline. The unit gate now fuzzes 10,000 UTF-16 cuts and checks the 128 / 256 / 1500 / 4096 budget matrix.

## [1.4.4] — 2026-12-28

### Fixed

- **Markdown structure:** headings inside fenced code blocks are ignored, explicit `{#id}` anchors are reserved before automatic slugs, and omitted-section counts use that same H1–H6 scan.
- **Sandwich budget:** after a Markdown-link boundary shift, a sandwich cut that still exceeds `max_tokens` drops the overflowing links and marks the hole.
- **Focus matcher:** `fit_markdown` uses the same whole-token rules as section ranking, including short terms such as `API`. Internal focus confidence follows the match tier and is not a probability.
- **Agent SDK:** `transcodeForContext` keeps explicit `fitMarkdown`, `playbookPolicy`, and `contentSelectors`. `probeAndTranscode` keeps an explicit `http` or `browser` policy. `TranscodeResult` includes `focus_window` and `omitted`.
- **Focus rank:** section matching keeps `+`, `#`, and `/` inside tokens such as `C++`, `C#`, and `HTTP/2`, and a query term matches only as a whole token. `C++` no longer selects a `C` heading, and `API` no longer selects `Capital`. Ranking also reads the whole section body, so a term past the old 2048-character window is not reported as `source_missing`.
- **Token cuts:** a `max_tokens` cut no longer splits a UTF-16 surrogate pair, and a leading `(` no longer throws while the cutter walks back for a URL parenthesis. Section ranking also drops unpaired UTF-16 halves before normalization, so a broken surrogate cannot abort the read.
- **Search relevance:** the URL scheme is not query evidence, so an `https://` hit no longer matches the token `HTTPS`. Dictionary and thesaurus pages are dropped unless the query asks for a definition. A dictionary-heavy head no longer discards a later page that already covers the query. A hit that matches only a superlative such as `highest` is dropped when the query names another subject. Search asks the provider for extra hits so that filter does not shrink the caller's result window.
- **Reader next steps:** default-profile search and server instructions tell the agent to pass the result URL to `occam`, or a handle/url to `occam_digest`. `occam` still does not accept search handles. Failure retries on a surface without `occam_transcode` name `occam`.
- **HTTP 403 on `occam`:** after an HTTP 403 the cascade browser retry is capped at 8 seconds, and a failed retry stays `http_403`.

## [1.4.3] — 2026-12-26

### Fixed

- **HTML parse:** worker `parse5` is pinned to 8.1.1, so a page with unpaired low surrogates cannot crash the extractor (`GHSA-wp8c-jm64-5g84`).
- **Windows bootstrap:** `get-ff-occam.ps1` hashes the tarball with .NET SHA-256, so `irm | iex` still verifies the download when `Get-FileHash` is unavailable.
- **Install selftest:** the clean-install catalog checks the INSTALL.md curl pin against the current public default tag.
- **Focused crawl precision:** when `focus_query` already matches a path or title, crawl does not fill the remaining page window with unmatched contents or sitemap pages. Chapter pages beside a hit, and pages reached from that hit, still stay. When the seed is a docs section and that section already has a hit, crawl stays on that path.
- **Search default:** when `OCCAM_SEARCH_PROVIDER` and `OCCAM_SEARCH_PROVIDERS` are unset, Occam uses a local SearXNG instance on `127.0.0.1:8888` if `/config` or JSON search answers. Otherwise the default stays DuckDuckGo + Mojeek + Bing. `OCCAM_SEARCH_PROVIDER=searxng` can use that local instance without `OCCAM_SEARCH_URL`. An empty successful SERP is `search_error`. An encyclopedia title that contains `Definition` is not treated as a dictionary page.
- **Search relevance:** a multi-word proper name must appear in a hit, so a dictionary page for one leftover word is dropped. Dictionary pages at the head of a SERP are `search_error` unless the query asks for a definition, and that name must also appear in a title. A founder question needs a founding signal. Bing reads each snippet from the same result block as its title. A retry for a single-name founder question keeps the founder role. The superlative `most` is a weak retry token, so a population question retries as `population country`. A leading subject of ten or more letters still covers a missing field word, but a short object such as `cell` must appear.
- **Search rate cap:** the default local search cap is 120 calls per provider per minute, so a longer run of queries is not cut off at 30 with a silent empty list.
- **Search 403 cooldown:** HTTP `403` from a search arm pauses that arm for 20 seconds (`OCCAM_SEARCH_403_COOLDOWN_S`). Consecutive calls to the same arm keep a 300 ms gap (`OCCAM_SEARCH_PROVIDER_GAP_MS`). A hard block is not retried with a rewritten query.
- **Crawl parallelism:** links-mode `occam_crawl` transcodes discovered pages in parallel, up to 4 HTTP pages at once. Pagination crawl stays serial. `OCCAM_CRAWL_PARALLEL=0` restores one-at-a-time fetches.
- **Search recall:** default fan-out is DuckDuckGo + Mojeek + Bing. Bing `ck/a` wrappers unwrap to the destination URL already present in the result HTML. When a SERP misses the query terms, Occam retries that arm once with a multi-word proper name, a hyphenated term, or the distinctive query tokens. Question verbs are dropped from that retry, and a long leading token can yield to a shorter subject so the retry is not stripped to one dictionary word. A hit whose title names a five-letter subject such as mutex is kept even when the snippet omits the surrounding modifiers. `bravehtml` stays an opt-in HTML arm: Brave currently challenges this host's HTTP client and browser, and Occam does not solve that captcha or switch clients to get around it. Brave `/go/v1/` cloaks are not followed; the destination is taken from the cite line already in the SERP HTML. Mojeek and Startpage challenge pages return `search_http_202` instead of an empty parse miss. The Brave JSON API remains `OCCAM_SEARCH_PROVIDER=brave` and still needs a key.
- **Search relevance:** a SERP whose titles and snippets miss the query terms is `search_error`, not a successful empty-looking hit list. A long query token must appear in the kept hits. A number such as `88` and a four-letter subject such as `fall` or `keys` must also appear. A leading subject of ten or more letters, such as `photosynthesis`, covers the SERP even when a later field word is absent. Dotted identifiers such as `urllib.request` stay one term. A retry that finds a proper name keeps leftover subject words, so `fall of the Roman Empire` is not retried as `Roman Empire` alone. `kilometres` counts as `kilometers`. DuckDuckGo does not retry lite after HTML `202`/`403`/`429`.
- **Crawl focus:** if the sitemap has no strong `focus_query` hit, or none of its URLs stay under the seed path, crawl also reads the seed page and prefers URLs under that path. When the seed URL has a path, pages under that path stay ahead of same-domain matches outside it. Index and contents hubs outrank alphabetically earlier directory pages, and a chapter hit keeps the rest of that chapter in the crawl window.
- **Map focus ties:** when two links have the same focus score, map and crawl keep discovery order instead of sorting by URL. A current homepage post is no longer dropped behind an older path, and a book contents page stays ahead of an appendix.
- **Data tables:** default markdown restores a large data table when Readability drops it. Navigation tables stay out.
- **`fit_markdown`:** a kept section also keeps its parent headings. A focused `max_tokens` window keeps those parents with the selected section.
- **HTTP 403:** after an HTTP 403, the browser retry is capped at 8 seconds and the refusal stays `http_403`. A daemon-returned timeout keeps the browser pool slot, so a later 403 does not wait for a cold Chromium restart. Browser navigation also follows that 8 second budget.
- **Browser extract:** virtual-scroll container selectors escape Tailwind class names, so a class such as `scroll-pt-[6rem]` no longer fails the whole browser extract.
- **Focus rank:** a heading that covers more focus terms outranks a general definitional introduction.
- **Focused discovery:** map and crawl scan sitemap path matches before ranking, merge seed-page links, and can follow a contents page or a strong hit's ranked outbound links.
- **Focused discovery recall:** a focused sitemap scan reads the fetched file instead of stopping at the first 4000 URLs and matches path stems such as `cache`/`Caching`. Focused crawl prefers those seed-path hits and follows one extra hop from a related page.
- **Focused crawl hops:** crawl expands seed-path hits before same-domain matches outside that path, and the extra hop prefers a related module page such as `urllib.request`. Hub reads take article links before site chrome.
- **Focused crawl recall:** a documentation title such as `URLError` is no longer treated as a soft 404. Sitemap and seed links merge by canonical URL, a seed title wins over an empty sitemap record, and unmatched sitemap URLs stay behind titled seed links.

## [1.4.2] — 2026-12-14

### Fixed

- **`occam_batch_results`:** a job that is still queued or running no longer returns those URLs as `extraction_failed`. Unfinished items are omitted. `next_cursor` stays on the first unfinished sequence so a later poll can read it. Poll `occam_batch_status` until the job is done before treating an empty page as the end.

## [1.4.1] — 2026-12-14

### Fixed

- **Windows bootstrap:** `irm | iex` of `get-ff-occam.ps1` reaches `cosign verify-blob` when the release manifest says `signaturePolicy=required-cosign-v1`. An empty `$PSScriptRoot` (normal for `Invoke-Expression`) was passed to `Join-Path` first, so `v1.4.0` stopped before the signature check.
- **`occam` on a new terminal:** macOS writes a PATH block to `~/.zshrc`. Linux writes the same block to `~/.bashrc` and `~/.profile`. Windows still prepends the User PATH.
- **macOS doctor:** bash 3.2 with `set -u` no longer aborts runtime setup when the worker-install argument list is empty.
- **Doctor SSRF check:** an IPv4-mapped loopback literal is rejected as a private address before DNS, so `occam doctor` does not warn that protection is degraded.

### Changed

- **Front door:** the README and quick start say why a read is bounded (HTTP first, a local browser when that attempt might be fixed, a token budget), state that release `1.4.1` requires `cosign`, point at playbooks, and split the expectation list.

## [1.4.0] — 2026-12-13

### Fixed

- **`occam read`:** calls the `occam` facade on the default profile. `--focus` maps to `task`; `--max-tokens` maps to `budget`. `--backend`, `--fit`, and `--no-fit` print one line that they need `OCCAM_PROFILE=researcher` or `full` and exit 2.
- **`occam smoke`:** verifies the default profile by calling `occam`, and reports `ok` / `failure.code` plus the tool-list size. The previous `occam_probe` check remains behind `--probe`.
- **CLI `--help`:** `occam snippet --help` and other subcommands treat `--help` / `-h` as help instead of an `OCCAM_HOME` path.
- **Public reference escalation:** the do-not-escalate rule lives in `BrowserEscalationPolicy`, so `occam` and `occam_transcode` keep the HTTP result for those pages.
- **Native AOT audit:** pin `Microsoft.DotNet.ILCompiler` 10.0.16, past GHSA-p3jp-9v83-76w9.
- **Cascade and router escalation:** `occam` and `occam_transcode` share one terminal-failure predicate. `http_404`, `http_410`, `private_url_blocked`, `invalid_arguments`, `dns_error`, and `response_too_large` no longer start the browser. The facade keeps the HTTP failure code when the browser fails generically.

### Added

- **Listing records, pagination discovery & self-verification ([ADR-0020](docs/adr/0020-crawl-pagination-records.md)):**
  - `occam_extract_knowledge` supports reserved `records` schemas (JSON via `JSON.parse` only, or CSS rows) with a closed transform vocabulary (`trim`, `parse_number`, `zero_to_null`, `divide:N`, `multiply:N`, `round:D`, `lower`, `upper`, `absolute_url`, `parse_date`, `to_string`), per-page dedupe, and single `recordSchema` with final units.
  - `occam_transcode` and `occam_extract_knowledge` emit `pagination: { nextUrl, source }` from the host-resolved winning playbook (respecting `playbook_policy=off`) or generic `link`/`a rel=next` fallback, surfacing `pagination_*` warnings.
  - Playbook `assertions` (`records_min`, `unit_from`, `range_from`, `total_from`, `empty_result`) cross-check extracted values against page JSON-LD/state and fail closed with `playbook_assertion_failed` when >10% of values fall outside the declared range.
  - `occam_crawl` gains `follow="pagination"`, `output="records"`, and server-side `filters` (`lt`/`lte`/`gt`/`gte`/`eq`/`contains` + per-field boolean `or_null`, default `false`), with serial ≥1000 ms same-host politeness, cross-page dedupe, partial success (`complete: false`, `stoppedAt`, v2 `resume_token`), and no markdown bloat.
  - Added `profiles/playbooks/seeds/kufar.by.seed.json` (`kufar.by` in `corpora/golden-hosts.json`).

- **Stack Exchange question adapter:** `/questions/{id}` permalinks on Stack Overflow (and
  sibling SE sites) fetch via the public API (`backend=stackexchange_question`) when HTML is
  Cloudflare-walled, without a CAPTCHA unlocker.
- **`OCCAM_EVIDENCE_MCP=1`:** registers `occam_verify` + canary tools (opt-in, like watch/crawl).
- **ADR-0019 Accepted:** `occam_crawl` promoted into core catalog + default `reader` (soft cap 32/call). `OCCAM_CRAWL_MCP` is redundant for enable/disable.
- **`OCCAM_CONNECT_ONLY`:** non-interactive opt-in to connect one (or comma-list) Tier-A host when
  several are detected — same consent model as `occam connect --only`. `OCCAM_CONNECT_ALL=1`
  wins if both are set. Does not reuse `OCCAM_HOST` (legacy snippet only).
- **Keyless search fan-out:** `OCCAM_SEARCH_PROVIDERS=keyless` expands to built-in HTML SERPs
  (`duckduckgo`, `mojeek`, `qwant`, `startpage`, `bing`). Default singular search remains DDG.
- **Policy (anti-roadmap closed):** no CAPTCHA unlocker / residential proxy in core; product
  default profile stays **`reader`** (runtime `profile=` or boot `OCCAM_PROFILE=full` for authoring).
- **`OCCAM_CRAWL_MCP=1` → `occam_crawl`:** experimental same-domain map→transcode with
  `resume_token` + optional JSONL ([ADR-0018](docs/adr/0018-crawl-mcp.md)).
- **Runtime profile switch:** `occam_client_capabilities(profile=reader|researcher|auditor|full|…)`
  changes the live `tools/list` and sends `notifications/tools/list_changed` — no MCP restart
  (Hermes-friendly). Hard freeze: `OCCAM_PROFILE_LOCK=1`. Surfaced in server `instructions`,
  getting-started, choosing-a-tool, and Hermes wizard `configHint`.
  Advertise `tools.listChanged=true` only on negotiated `2026-07-28`+ (legacy dual-era stays false).

### Changed

- **Docs rewrite (phase 2):** the public front door is `occam` on the default reader profile. Tool tables, failure codes, public environment variables, and the API spec's schema sections are generated from source (`scripts/docs/generate.mjs`). Older changelog sections moved to `CHANGELOG.archive.md`. The current catalog is **16** core tools. The default `reader` profile exposes **6**. The six-profile matrix is only in the tools reference; the README, home, quick start, `llms.txt`, and the skill use one generated summary line. The **1.3.0** note below still says 18 core tools, which is the claim from that release.

- **HTTP daemon concurrency:** network fetch (redirects, body read, caps) runs concurrently with a bound of 8 in-flight fetches; DOM/Readability/Turndown stays serialized. CPU-section wait is reported as `timings.worker.cpu_queue` when `OCCAM_TIMINGS=1`. The daemon wait is the extract timeout plus a CPU-queue allowance of at most 15 s so CPU queue wait does not by itself become `timeout`. The HTTP daemon closes JSDOM windows after extract, and drains in-flight work then exits when RSS reaches `OCCAM_HTTP_DAEMON_RSS_MB` (default 768, above the measured live plateau) or after `OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS` (default 50); the host respawns it on the next call. After `OCCAM_HTTP_DAEMON_IDLE_TTL_MS` (default 120000) with no extract, a daemon whose RSS is above 256 MiB exits; the host starts a new daemon on the next call. Memory soak checks use a local fixture server and frozen pages. Per-origin keep-alive connections rise from 1 to 4 with pipelining 1; DNS pin cache, SSRF checks, and `allowPrivate` isolation are unchanged. Parallel `occam_digest` uses the HTTP daemon when it is available and keeps one-shot spawn as the fallback; same-host grouping stays serial.
- **Power pivot (A→B + evidence-2 + B2):** product north star is local acquisition power, not
  proof-of-read. Slim default **`reader` = 6 tools** (`client_capabilities`, `occam`, `search`,
  `digest`, `map`, `crawl`). `occam_transcode` / `probe` / `extract_knowledge` move to **`researcher`+**.
  Core catalog **16** tools (verify/canary remain env-gated). Receipts **default off**;
  enable with `OCCAM_EVIDENCE_MCP=1` or explicit `OCCAM_RECEIPTS=1`.
- **Default search fan-out:** when both `OCCAM_SEARCH_PROVIDER` and `OCCAM_SEARCH_PROVIDERS` are
  unset, Occam uses cautious **duckduckgo+mojeek** (`provider=fanout`). Explicit singular
  `OCCAM_SEARCH_PROVIDER=duckduckgo` keeps one arm; `OCCAM_SEARCH_PROVIDERS=keyless` still expands
  to all five HTML SERPs.
- **Profile switch re-list contract:** `occam_client_capabilities` sets `mustRelistTools` +
  `suggestedNext:"tools/list"` when the surface changes — agents must re-list before the next tool.
- **Heal discoverability:** when playbook heal is eligible but the live surface hides
  `occam_playbook_heal` (typical `reader`), failure `agentHints` point to
  `occam_client_capabilities(profile=full)` → `tools/list` → heal; locked surfaces get
  `heal_unavailable` instead of a dead heal suggestion.
- **Opt-in tools/list fix:** env-gated tools (crawl/watch/batch/evidence/…) are advertised when
  their flag is on — `SessionToolSurface` no longer profile-filters them away.
- **`OCCAM_PROFILE` is boot default only** — no longer pins the session. Exam + runtime switches
  respect **`OCCAM_PROFILE_LOCK`** instead (aligns with contract hosts that set `OCCAM_PROFILE=full`
  for fingerprint without locking agents out of switches). Product default remains **`reader`**;
  defaulting the product to `full` is rejected.
- **Browser-aggressive soft challenges:** `generic_challenge` / `js_challenge` recommend
  `try_browser` (not bare `stop`); turnstile/hcaptcha/datadome stay `stop`.
- **Focus/digest honesty (Wave 4):** `focus.nextStep` / `completeness.nextStep` on weak/miss/
  incomplete/partial; `agentHints.suggestedNext` + decisions (`raise_max_tokens`, `refine_focus`,
  `disable_fit_markdown`); digest always warns that `combined` is a per-URL merge, not LLM synthesis.
- **HTTP worker connection pooling with DNS pinning preserved (E1):** `http-extract` and
  `source-adapter` now share a long-lived `undici.Agent` keep-alive pool (`keepAliveTimeout` 30 s,
  `connections` 1 per origin so same-host 3xx redirects also reuse the TCP+TLS socket) backed by a
  host-aware, TTL-bounded (30 s) DNS pin cache isolated between default (SSRF-enforced) and
  `OCCAM_ALLOW_PRIVATE_URLS=1` modes; one-shot `extract.mjs` tears down the pool on exit.

### Fixed

- **Fastly Client Challenge false positive (`ok: true` with hidden `#loading-error` text):**
  detects Fastly Client Challenge on raw HTML vendor markers (`/_fs-ch-` AND
  `<title>Client Challenge</title>`, case-insensitive) across `http-extract` (fail-fast before
  JSDOM/Readability → `captcha_or_challenge`, `js_challenge`, `try_browser`), `HtmlProbeClassifier`
  (`pageClass=challenge` / `js_challenge`), and `browser-extract` (post-wait DOM check only, so the
  challenge script can execute under `http_then_browser` escalation). Shared scrubbed golden
  fixture: `benchmarks/l0-gate/fixtures/golden/challenge-fastly.html`.
- **Windows HTTP daemon 3 s first-call penalty:** the ~3 s cold-start delay on the first transcode
  was Windows-specific — `HttpDaemonHost.TryEnsureRunning` ran a 2 s `HttpClient` health probe
  against the closed loopback port (Windows TCP SYN retry does not fail fast with `ECONNREFUSED`)
  followed by a 1 s SYN retry when polling before Node bound `server.listen`. Replaced with a
  60 ms disposable-socket port probe, an explicit `OCCAM_HTTP_DAEMON_READY` stdout handshake, and
  `EADDRINUSE` external-daemon reuse so slow-accepting existing daemons are reused without a spawn
  loop.
- **Probe bare `"captcha"` false positive on script config & `low_visible_text` guard:**
  `ChallengeKindClassifier.DetectHint` and `HtmlProbeClassifier` now treat bare `"captcha"` as a
  challenge signal only when it appears in visible text (`<script>`/`<style>` stripped, `<noscript>`
  preserved) or when visible text is below `SpaShellDetector.StubVisibleTextMax` (500 chars), so
  content-rich SSR pages that ship a reCAPTCHA sitekey in inline `<script>` config (e.g.
  `kufar.by`) are no longer misclassified as `pageClass=challenge` (`generic_challenge`).
  `low_visible_text` is emitted only when `visibleRatio < 0.03 && !contentIsSelfSufficient`.
  Transcode markdown detection (`ChallengePageDetector`) is unchanged.
- **Node runtime version selection & honest worker failure (minimum Node 20.18.1):**
  `NodeRuntime.ResolveExecutable` now probes `node --version` once per process for well-known
  and `PATH` candidates, skipping binaries `< 20.18.1` (matching `undici` 7.30.1 `engines.node`)
  so systems with `/usr/bin/node` 18 and `/usr/local/bin/node` 20+ select the working binary
  automatically; explicit `OCCAM_NODE_BIN` / `runtime/node-bin` overrides are kept with a
  one-time stderr warning when `< 20.18.1`. The HTTP worker maps only real DNS errors
  (`ENOTFOUND`, `EAI_AGAIN`, `ENODATA`, `ESERVFAIL`, …) to `dns_resolution_failed` and reports
  runtime load errors (such as `ReferenceError: File is not defined` on Node 18) as
  `workers_unavailable` naming `process.versions.node`; `http-daemon.mjs` exits on startup with
  a clear stderr error when Node `< 20.18.1`. `install-preflight.mjs` checks `>= 20.18.1`.
- **`occam --version` / `-V` (#51):** print the installed version (same source as `occam status`)
  and exit 0. `--json` returns `{ "version": "…" }`.
- **`occam contract` fingerprint (#52):** the check spawns the host with `OCCAM_PROFILE=full`
  unless the variable is already set. The fingerprint file is the 18-tool catalog; the product
  default profile is `reader` (11), which made published 1.3.0 report
  `schemaFingerprint mismatch` (`7f4f…` expected vs `eb0d…` actual). Workaround on 1.3.0:
  `OCCAM_PROFILE=full occam contract`. CI gate: `public-mcp-contract-profile.selftest` plus
  gate-fast `check-public-mcp-contract.mjs` with profile unset.
- **Install prerequisites (#50):** README, `INSTALL.md`, and the install docs name **Cosign**
  (with Node.js 20+) before the bootstrap one-liner. Fail-closed `required-cosign-v1` is
  unchanged. Tag-pinned bootstrap URLs (#53) were already correct on `main`.
- **NuGet audit:** `System.Security.Cryptography.Pkcs` 10.0.0 → 10.0.14 (GHSA-2fmv-rv2c-59x7,
  GHSA-846f-f764-76mx). Restore treated those advisories as errors and blocked CI.
- **Clean-install regression catalog:** README assertion accepts the current door wording
  (`Use the release tarball`) while `docs/getting-started.md` keeps the longer imperative.
- **Workers `undici`:** lockfile → 7.30.1 (past GHSA high range 7.0.0–7.30.0) so gate-fast
  `npm audit --audit-level=high` passes.
- **Cascade unit test:** `HttpTimeoutOmitsStepAndSetsPartial` waits on cancel instead of a short
  `Task.Delay` race that flaked on ubuntu CI.
- **Windows clean-install doctor parse:** `occam-doctor.ps1` no longer uses U+2014 em dashes
  (Windows PowerShell 5.1 + UTF-8-without-BOM → `MissingEndCurlyBrace`). Bootstrap sanitizes
  published 1.3.0 trees; post-install prefers `pwsh` when available.

### Changed

- **Product door by skills:** root `README.md`, `docs/index.md` (site home), and `docs/why-occam.md`
  explain Occam as four skills (budgeted read, playbook authoring, evidence, opt-in exam surface)
  instead of a flat tool/capability list. Honest profile notes (`reader` vs `full`), cascade vs
  transcode roles, and exam-as-submitted-record. Site hero meta version aligned to **1.3.0**.
- **README downloads badge restored:** GitHub Releases total
  (`shields.io/github/downloads/.../total`) next to the release badge.
- **Doc rescue (Phase 1–6 + polish):** root `README.md` rewritten as a product door. `docs/rc2/**`
  remains MkDocs-excluded (archive README added). Handbook collapsed to a single nav entry;
  `llms.txt` / `docs/index.md` / `documentation-map.md` demote engineering piles. All **18 core** +
  **opt-in** tool cards under `docs/tools/` rewritten from code (Status verified @ 2026-09-29).
  MkDocs Capabilities nav leads with why-occam + tools index; `CAPABILITIES.md` / handbook ch.18 /
  ADR-0016/0017 / research hypothesis corrected for reader=11 / full=18; deep hubs TRUST/CASCADE/
  SEARCH marked non-canon. Truth baseline + template in local `docs-internal/` (gitignored).
- **Roadmap truth:** `docs/roadmap.md` tracks **1.3.0** / **18** core tools; active track is
  zero-config install ship (tool freeze unlock).
- **Bootstrap T4:** canonical install one-liners and doctor/gate hints pin
  `get-ff-occam.*` to tag `v1.3.0` (not mutable `main`). Override with `OCCAM_GET_URL`.
  Helper: `publicDefaultBootstrapScriptUrl()` in `bootstrap-release-contract.mjs`.
- **`@ff-occam/mcp` package description:** no longer claims “zero-config via npx”; points to
  guarded `get-ff-occam` and correct tool count (18).
- **Connect multi-host honesty:** `docs/connect/after-install.md` (+ index) documents
  Installed≠Ready when several Tier-A hosts are detected; Windows pipe / `OCCAM_CONNECT_ALL` /
  `OCCAM_CONNECT_ONLY` / `--only`. PowerShell bootstrap passes resolved `$script:SetupMode` into
  post-install UX.

## [1.3.0] — 2026-09-18

GitHub Release **v1.3.0** (Cosign `required-cosign-v1`). Experimental npm
**1.3.0** downloads this host (`HOST_RELEASE_VERSION`).

### Added

- **Exam in MCP runtime (opt-in):** `OCCAM_EXAM_MCP=1` exposes `occam_exam_submit`, grades a
  harness submission, caches by `{clientInfo, modelHint, sessionId}` (TTL 24h), applies the
  tier→profile surface when `OCCAM_PROFILE` is not pinned, and sends
  `notifications/tools/list_changed`. Flag off = unchanged fixed-profile host. CLI `occam exam`
  unchanged.
- **Canary MCP E2E selftest:** `node scripts/lib/canary-mcp-e2e.selftest.mjs` →
  `CANARY_MCP_E2E_OK` (tools/list → issue → HTTP fetch → READ_VERIFIED + HALLUCINATED).
- **Idempotent `occam update`:** compares install `VERSION` to GitHub latest; equal →
  `Already up to date (vX.Y.Z)` (exit 0, no download); older → bootstrap upgrade via
  staged `get-ff-occam` (atomic replace); newer-than-latest → exit 1; `--force` reinstalls.
  Selftest: `UPDATE_APPLY_SELFTEST_OK`.
- **Clean-install regression (IF-01/IF-02):** catalog `corpora/install-failures.jsonl`;
  selftest `CLEAN_INSTALL_REGRESSION_OK`; workflow `.github/workflows/clean-install.yml`
  (Ubuntu 24.04 no-Node expect-fail; OS matrix bootstrap **without** `setup-dotnet` →
  smoke → read). Bootstrap missing-Node message now tells friends to install Node 20+
  and that **no .NET SDK** is required. `AGENTS.md` redirects “install Occam” to
  `INSTALL.md`.

### Changed

- **Tool surface frozen at 18 core tools.** New MCP tools require an ADR and will not be
  added until install is zero-config. Opt-in env-gated tools remain the expansion path.
  See [docs/MCP_MAP.md](docs/MCP_MAP.md).
- **`hermes-smoke` / `occam smoke`:** expect **18** core tools under `OCCAM_PROFILE=full`;
  count includes cascade `occam` (not only `occam_*`).
- **`occam update`:** no longer read-only; performs an upgrade when needed (was only an
  upgrade hint).
- **Install docs forbid source builds for agents:** skill `install.md` / `SKILL.md`,
  `AGENTS.md`, README Install, `docs/getting-started.md`, and bootstrap download errors
  now say: release tarball only; never `dotnet build`/`publish`/`run` as an install
  fallback; if the tarball is missing — STOP and tell the user.

### Fixed

- **Workers npm repair:** doctor no longer treats an empty/corrupt `workers/node_modules`
  directory as installed. Shared `scripts/lib/ensure-workers-deps.mjs` resolve-checks HTTP
  markers (`@mozilla/readability`, `jsdom`, `turndown`, `undici`), prefers `npm ci` when
  `workers/package-lock.json` is present, and prints `WORKERS_DEPS_OK`. New operator verb
  `occam install-workers [--force] [--with-browser]`. Env: `OCCAM_WORKERS_FORCE_INSTALL=1`.
  Selftest: `node scripts/lib/install-workers.selftest.mjs` → `INSTALL_WORKERS_SELFTEST_OK`.
