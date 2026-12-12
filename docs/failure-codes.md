# Failure codes

`ok:false` means the page content is unknown. Use the code to decide the next action. Do not write the missing article yourself.

Common reader cases:

| You see | Do |
|---|---|
| `timeout`, `network_error`, `dns_error` | Retry once. |
| `http_404`, `http_410` | The URL is gone. Fix the URL. |
| `captcha_or_challenge` | The page is a challenge. Occam does not solve it. On `occam` the failure is only `code` and `message`. |
| `thin_extract` | The extract is bad. It is not a short good page. |
| `requires_login` | Occam will not log in. A session profile is an operator-supplied cookie file. |
| `private_url_blocked` | Local and private addresses are refused. |
| `tool_not_on_surface` | That tool is not on this profile. Stay with `occam`, or switch profile and call `tools/list`. |

`occam` and `occam_transcode` keep the HTTP result when `ShouldKeepHttpResult` is true. That covers a terminal failure (`http_404`, `http_410`, `private_url_blocked`, `invalid_arguments`, `dns_error`, `response_too_large`, or status 404 or 410) and a public reference page. See [Escalation](concepts.md#escalation).

## Codes {#codes}

<!-- gen:failures -->
Named codes below come from `FailureCodeStrings.FormatTranscodeMessage`, plus probe-only codes and `tool_not_on_surface`.
HTTP statuses are not a fixed list: `FromHttpStatus` emits `http_401`, `http_403`, `http_404`, `http_410`, `http_{status}` for other 4xx/5xx, and `http_error` otherwise.
`Normalize` folds DNS, TLS, socket, and raw JS error names into the codes above before they reach the agent. Those aliases are not separate codes.

| Code | What to do |
|---|---|
| `action_failed` | A browser action failed. Read the trace. Do not invent the page. |
| `captcha_or_challenge` | The page is a challenge. Occam does not solve it. occam returns only failure.code and failure.message. recommendedAction (stop, skip_url, try_browser, retry_later) is on the probe challenge object. |
| `content_selectors_miss` | The recipe's selectors matched nothing. |
| `dns_error` | Check the host name. Retry if DNS is flaky. |
| `extraction_failed` | The worker returned nothing usable. Content is unknown. |
| `invalid_arguments` | Fix the arguments. The page was not read. |
| `invalid_policy` | backend_policy must be http, browser, or http_then_browser. |
| `invalid_session_profile` | The session id is not valid. |
| `knowledge_schema_empty` | The matched class declares no fields. |
| `knowledge_schema_missing` | This tool needs a recipe with knowledge_schema. It is not on the default profile. |
| `network_error` | Retry. The host was not reached. |
| `page_class_unmatched` | No page class matched and there is no default schema. |
| `playbook_assertion_failed` | Extracted values failed the recipe's own check. Do not use them. |
| `playbook_not_found` | No saved recipe for this host. Read with occam anyway. |
| `private_url_blocked` | Private and local URLs are blocked unless OCCAM_ALLOW_PRIVATE_URLS=1. |
| `render_error` | The body is an error shell. Content is unknown. |
| `requires_login` | A session profile may help. Occam does not log in for you. |
| `response_too_large` | The HTTP body exceeded OCCAM_MAX_RESPONSE_BYTES. |
| `response_truncated` | The body was cut. Do not cite it as the full page. |
| `robots_disallowed` | robots.txt disallowed the fetch because OCCAM_RESPECT_ROBOTS=1. |
| `session_profile_not_found` | The named session file is missing. |
| `stale_handle` | The search handle expired. Pass the raw URL. |
| `thin_extract` | The extract is chrome or almost empty. This is not a short good page. Do not quote it as the article. |
| `timeout` | Retry once. If it repeats, the host or the site is too slow for this call. |
| `tls_error` | The certificate failed. Occam does not impersonate a browser TLS stack to get past this. |
| `unknown_handle` | Pass result.handle from this process, or the raw URL. |
| `workers_unavailable` | Run occam doctor. Do not invent the page. |
| `invalid_url` | The URL is not valid. |
| `unsupported_content_type` | Probe only accepts HTML or PDF. |
| `tool_not_on_surface` | That tool is not on the current profile. Call occam_client_capabilities(profile=…) and tools/list, or stay with occam. |

Challenge kinds from `ChallengeKindClassifier`. `healEligible` is false for every one of these. Turnstile's action in code is `skip_url`.

| Kind | recommendedAction |
|---|---|
| `rate_limit` | `retry_later` |
| `turnstile` | `skip_url` |
| `hcaptcha` | `stop` |
| `datadome` | `stop` |
| `js_challenge` | `try_browser` |
| `generic_challenge` | `try_browser` |
<!-- /gen:failures -->

Probe uses `invalid_url` and `unsupported_content_type` as well. Access advice (`continue`, `use_session`, `retry_or_inspect`) is a different field from challenge `recommendedAction`.
