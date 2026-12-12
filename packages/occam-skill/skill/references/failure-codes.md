# Failure codes

`ok:false` means the page is unknown.

| Code | Action |
|---|---|
| `timeout`, `network_error`, `dns_error` | Retry once |
| `http_404`, `http_410` | Fix the URL |
| `captcha_or_challenge` | Stop. `occam` has no action field. Do not bypass the page |
| `thin_extract` | Bad extract. Do not quote it as the article |
| `tool_not_on_surface` | That tool is not on this profile |

The generated table is `docs/failure-codes.md` in the Occam repository.
