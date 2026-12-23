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

`occam` (`CascadeService`) does not pass the `http_then_browser` policy object. When HTTP produced no body and `ShouldKeepHttpResult` is true, the browser step is skipped. Otherwise it runs a separate browser extract. A browser-policy attempt can follow with an HTTP retry that carries cookies from that browser. If the browser fails with a generic code, `ChooseFailureCode` keeps the HTTP code. The failure message is `cascade produced no usable extract.` `mode=advanced` does not change the extract. It adds a hint. The browser step ceiling is 120 s. The browser worker default of 60 s usually fires first.

`occam_transcode` (`OccamRouter.TranscodeHttpThenBrowserAsync`) uses the same `ShouldKeepHttpResult` check, including public reference pages. If both attempts fail, the router keeps the more informative failure. After an HTTP `http_403`, the browser retry is capped at 8 seconds and the refusal stays `http_403` when the browser does not recover the page.

Default markdown keeps a large data table when Readability drops it. A `wikitable`, or a table with at least 8 rows and 3 columns, is restored into the markdown. Navigation tables stay out. `json_tables` remains a separate structured opt-in.

`fit_markdown` keeps the parent headings of a retained section. A later `max_tokens` focus window keeps those parent headings with the selected section. If another heading covers more of the focus terms, a general definitional introduction does not outrank that heading.

Focused map and crawl scan sitemap URLs for path matches before ranking, instead of ranking only the first sitemap prefix. A focused crawl also merges links from the seed page. When the seed page has no strong hit, discovery may open a contents page such as `print.html` or `toc.html`. When a strong hit exists, crawl may add outbound links from that page and keep the hit-page rank.

The ladder stays on this machine: HTTP, then a local browser when the policy escalates, then a typed `ok:false`. There is no third-party scrape rung.

## Playbooks

A playbook is a local recipe for a site: selectors and, on wider profiles, a field schema. The default reader still applies an automatic recipe when one matches. Authoring tools are on the `full` profile. See [playbooks](playbooks.md).
