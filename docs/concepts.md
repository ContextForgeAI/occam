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

This section matches the code after `fix/cascade-escalation`. Both paths share `BrowserEscalationPolicy`.

`occam` and `occam_transcode` with `http_then_browser` try HTTP first. Neither starts a browser when the HTTP result is terminal: status 404 or 410, or code `http_404`, `http_410`, `private_url_blocked`, `invalid_arguments`, `dns_error`, or `response_too_large`.

`occam` (`CascadeService`) applies that check, then calls the browser policy as a separate extract when the HTTP attempt has no body. It does not pass the `http_then_browser` policy object. The failure message is `cascade produced no usable extract.` The code comes from `BrowserEscalationPolicy.ChooseFailureCode`: a generic browser failure keeps the HTTP code. `mode=advanced` does not change the extract. It adds a hint. The browser step ceiling is 120 s. The browser worker default of 60 s usually fires first. That browser policy call can retry HTTP with cookies.

`occam_transcode` (`OccamRouter.TranscodeHttpThenBrowserAsync`) uses the same terminal check. It also returns the HTTP result without a browser when the URL is a public reference page. `occam` does not check public-reference pages. If both attempts fail, the router keeps the more informative failure.

## Playbooks

A playbook is a local recipe for a site: selectors and, on wider profiles, a field schema. The default reader still applies an automatic recipe when one matches. Authoring tools are on the `full` profile. See [playbooks](playbooks.md).
