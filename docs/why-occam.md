# Why Occam

Occam is the local reader that either shows the page it just fetched or says, in a typed code, that it did not.

<!-- gen:profile-summary -->
Default profile: 6 tools — `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`. Full catalog: 16. Widen with `occam_client_capabilities(profile=…)` or `OCCAM_PROFILE`.
<!-- /gen:profile-summary -->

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
