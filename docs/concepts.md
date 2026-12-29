# Concepts

## Trust model {#trust-model}

`ok:true` means this process fetched the URL and produced Markdown you can read. `ok:false` means the page content is unknown. Do not replace it with model memory.

`thin_extract` is a failed extract (chrome, shell, or almost empty). It is not a successful short page.

A receipt, when one is present, binds the returned bytes to a key on this machine. It does not prove the page is true, that the origin sent those bytes, or that a model understood them. Receipts are off unless evidence is enabled. See [receipts](receipts.md).

## Profiles

The boot default is `reader`. `occam_client_capabilities(profile=…)` changes the live tool list when `OCCAM_PROFILE_LOCK` is not set. Unknown `OCCAM_PROFILE` values also boot as `reader`. Passing an unknown id to the in-process profile lookup falls through to the full catalog. That is a different path from the environment variable.

Opt-in tools ignore the profile. If their flag is on, they are listed.

## Backends and limits

<!-- gen:limits -->
HTTP extract timeout: 35 s (`HttpExtractBackend.DefaultHttpTimeoutMs`).
Browser extract timeout: 60 s by default (`OCCAM_BROWSER_TIMEOUT_MS`, clamp 15 s–180 s). A cold browser download may wait up to 240 s.
Cascade step ceilings: HTTP 35 s, browser 120 s, total 150 s. The browser ceiling is not the worker default. The worker default of 60 s is what usually stops the browser step.
CPU-queue allowance added to the host's HTTP daemon wait: 15 s.
In-flight HTTP fetches: 8. Connections per origin: 4.
HTTP daemon recycle: RSS default 768 MB (non-numeric or below 32 falls back to 512 MB) or after 50 runs. Idle self-exit in the worker only when RSS is above 256 MiB (`IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024`). Idle TTL default 120000 ms.
<!-- /gen:limits -->

`occam_transcode` accepts `http`, `browser`, and `http_then_browser` (also spelled `http-then-browser`). Empty policy on that tool is `http_then_browser`.

## Escalation {#escalation}

`occam` and `occam_transcode` with `http_then_browser` try HTTP first. Both ask `BrowserEscalationPolicy.ShouldKeepHttpResult` before a browser starts. That keeps the HTTP result for a terminal failure and for a public reference page. Terminal means status 404 or 410, or the code `http_404`, `http_410`, `private_url_blocked`, `invalid_arguments`, `dns_error`, or `response_too_large`. A public reference page is a Wikipedia article under `/wiki/`, an RFC on `rfc-editor.org`, or a tier-A docs URL whose path contains `/docs/`.

`occam` (`CascadeService`) does not pass the `http_then_browser` policy object. When HTTP produced no body and `ShouldKeepHttpResult` is true, the browser step is skipped. Otherwise it runs a separate browser extract. A browser-policy attempt can follow with an HTTP retry that carries cookies from that browser. If the browser fails with a generic code, `ChooseFailureCode` keeps the HTTP code. After an HTTP `http_403`, the browser retry is capped at 8 seconds and the refusal stays `http_403` when the browser does not recover the page. The failure message is `cascade produced no usable extract.` `mode=advanced` does not change the extract. It adds a hint. The browser step ceiling is 120 s. The browser worker default of 60 s usually fires first.

`occam_transcode` (`OccamRouter.TranscodeHttpThenBrowserAsync`) uses the same `ShouldKeepHttpResult` check, including public reference pages. If both attempts fail, the router keeps the more informative failure. After an HTTP `http_403`, the browser retry is capped at 8 seconds and the refusal stays `http_403` when the browser does not recover the page. A daemon that returns that timeout keeps its pool slot, so the next refusal does not pay a cold Chromium restart.

Default markdown keeps a large data table when Readability drops it. A `wikitable`, or a table with at least 8 rows and 3 columns, is restored into the markdown. Navigation tables stay out. `json_tables` remains a separate structured opt-in.

`fit_markdown` keeps the parent headings of a retained section. When a read has both a focus query and a token budget and the page is larger than that budget, Occam selects passages across the whole page. See [focused reads](#focused-reads).

Links-mode `occam_crawl` transcodes discovered pages in parallel: up to 4 HTTP pages at once, or the browser pool cap. `OCCAM_CRAWL_PARALLEL=0` restores one-at-a-time fetches. Pagination crawl stays serial.

Focused map and crawl scan the fetched sitemap for path matches before ranking, including stem matches such as `cache` and `Caching`. Direct path or title matches rank first. When two links have the same focus score, map and crawl keep discovery order, so a current homepage post stays ahead of an older URL and a book contents page stays ahead of an appendix. A focused crawl merges seed-page links with the sitemap by canonical URL, keeps a non-empty seed title over an empty sitemap record, then ranks other titled seed links ahead of unmatched sitemap URLs. When the query already has a path or title hit, crawl does not fill the remaining window with unmatched contents or sitemap pages. Chapter pages beside a hit, and pages reached from that hit, still stay. When the seed is a docs section and that section already has a hit, crawl stays on that path instead of same-domain pages outside it that merely repeat the query. When the seed links do not name the query, discovery may open a contents or index page only when the seed or current page links to it. Index hubs outrank alphabetically earlier directory pages. When the seed URL has a path, a focused crawl keeps pages under that path ahead of same-domain matches outside it. When a strong hit exists under the seed path, crawl may add outbound links from that page's article body and follow one further hop from a related module page. A chapter hit keeps the other pages of that chapter in the crawl window. A documentation title such as `URLError` is kept.

The ladder stays on this machine: HTTP, then a local browser when the policy escalates, then a typed `ok:false`. There is no third-party scrape rung.

Default `occam_search` uses a local SearXNG JSON instance on `127.0.0.1:8888` when it answers. Otherwise the fan-out is DuckDuckGo + Mojeek + Bing. An empty hit list is `search_error`. A SERP whose titles and snippets miss the query is `search_error`. A dictionary page for one leftover word does not cover a multi-word question. Dictionary and thesaurus hits are dropped unless the query asks for a definition. A dictionary-heavy head does not discard a later page that already covers the query. A hit that matches only a superlative such as `highest` does not cover a question whose subject is another word. The URL scheme is not query evidence, so an `https://` result does not match the token `HTTPS` by itself. An encyclopedia title that merely contains `Definition` is not a dictionary page. A multi-word proper name has to appear in a title. A founder question needs a founding signal, not only the company homepage. A leading subject of ten or more letters covers the SERP even when a later field word is absent, unless a shorter object such as `cell` is missing. One retry uses a hyphenated term, a proper name plus leftover subject words, a founder role with a single name, or the distinctive query tokens. Bing snippets stay with the result block they belong to. HTTP `403` pauses that arm for 20 seconds. Same-arm calls keep a 300 ms gap. A hard block is not retried.

## Playbooks

A playbook is a local recipe for a site: selectors and, on wider profiles, a field schema. The default reader still applies an automatic recipe when one matches. Authoring tools are on the `full` profile. See [playbooks](playbooks.md).

## Crawl titles and duplicates {#crawl-pages}

`occam_crawl` gives each successfully read page a `title` when it can find one. The title comes from the top-level heading of the full extract, so it survives pruning, or from the HTML `<title>` when there is no such heading. When three or more pages in one links-mode call share a heading, usually the site name, and their HTML titles differ, those pages use the HTML titles. Plain-text files often have no title.

Links-mode crawl returns one copy of each document. Two pages count as the same document when they redirect to the same URL, have identical text, or have nearly identical text in different formats, such as an HTML page and its `.txt` version. Comparison uses the full extract. Near copies stay separate when their titles disagree, when the text is short, or when the URLs differ only by numbers, as versioned documentation does.

The copy that comes first in the crawl order stays. Dropped copies are listed in `duplicates` with the URL of the page kept in their place. They still use up `max_pages`, and crawl does not fetch replacements. Duplicates are compared within one call only, so a resumed crawl can return a copy of a page from an earlier call. Pagination crawl never drops pages.

## Focused reads {#focused-reads}

When a read has both a focus query and a token budget and the page is larger than the budget, Occam splits the page into passages: paragraphs, list items, table rows, and code. It ranks them against the query and returns the best ones that fit, in page order.

- Each passage is scored together with its context: the headings above it, a term label such as `--amend`, a function signature, a `Syntax` table, the sentence that introduces a list or code block, and the table header. A row or paragraph can therefore match without repeating the query.
- Returned passages keep that context. Rows from one table share one header, and shortened code stays inside a fence.
- Identifiers such as `proxy_pass`, `path.basename`, and `readTimeout` match exactly first. Their parts and a few common synonyms count for less. `source maps` also finds `sourcemap`.
- The entry that defines an identifier outranks passing mentions. Questions about a default, a limit, or a quantity favor passages with figures. A "what is" question about the subject of the page favors its opening explanation.
- On a reference page where several methods each have a `Return value` section, a question such as `What does Array.push() return` keeps the section under the heading of that method and leaves out the others. Name the method in the query. Without a name that matches one of those headings, Occam ranks the sections like any other passage.
- If the best passage alone exceeds the budget, Occam returns its most relevant sentences. For a table row it shortens the longest cell and keeps the others.
- Leftover budget goes to nearby context and weaker matches.

Matching is lexical. A question phrased in words the page never uses can miss the answer, so name the option, method, or term when you know it. The result is a selection and can leave out related conditions elsewhere on the page.

Section-based selection still handles pages that fit in the budget, reads without a budget, browse queries such as `top stories`, queries with no matching terms, and a numbered procedure too large for the budget.

## Focus fallback {#focus-fallback}

Listing pages such as news front pages, blog indexes, and documentation contents rarely repeat the words used to ask for them. Focus selection can then leave a heading or one stray entry. When a read has both a focus query and a token budget, `occam`, `occam_transcode`, and `occam_digest` replace that result with the opening of the page, cut to the budget.

The size counted is the body text, without plain headings and omission markers. The available room is the smaller of the budget and the page size. The fallback applies when either condition holds:

- The query only asks to browse the page, for example `top stories`, `latest posts`, `list of modules`, or `summarize this page`, and the body is under half the room (at most 600 tokens).
- The selected text contains none of the query terms and the body is under a third of the room (at most 400 tokens). This second rule is skipped for queries in scripts such as Chinese, Japanese, Korean, and Thai.

Outside browse queries, a short answer that mentions a query term stays as selected, and so does the omission notice for a procedure too large for the budget. Reads with `section`, `content_selectors`, or a URL fragment that resolves to a section never fall back, and neither do reads without a budget. Crawl and batch do not use the fallback.

`occam` reports the fallback in `hint` and marks the `focus_budget` step `degraded`. `occam_transcode` and `occam_digest` set `completeness.incompleteReason` to `focus_fallback`. To get a focused answer, retry with words the page itself uses.
