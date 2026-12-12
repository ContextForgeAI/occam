# Security and privacy

Occam is a local fetcher with a hard stop. The stops are the product.

## What it will not do

- It does not impersonate a browser TLS fingerprint to slip past a site.
- It does not solve CAPTCHAs, Turnstile, hCaptcha, or DataDome. Those come back as `ok:false` with `failure.code` `captcha_or_challenge`.
- It does not log in, click through a paywall, or rent a residential proxy.
- It does not invent page text when the fetch fails.
- It does not fetch private or link-local addresses unless `OCCAM_ALLOW_PRIVATE_URLS=1`.

A typed refusal is the success case for a page Occam cannot honestly read.

## What a signature is

The install can check a release archive with SHA-256 always, and with Cosign when the manifest requires it. That is about the bytes you installed. A receipt, if you enable one, is about the bytes a read returned, signed by a key on this machine. Neither one proves that a website told the truth.

## Sessions

Session profiles are cookie jars you provide. They are files under `OCCAM_SESSIONS_ROOT`. Occam does not collect them. Do not point a profile at a secret you would not put in the agent transcript. Traces from browser actions redact typed text. They are still local process output.

## Remote listeners

Stdio does not open a port. `--mcp-http` and `--mcp-server` bind loopback unless you change that and configure TLS and JWT ([configuration](configuration.md#remote-mcp-tls-jwt)). Do not expose an unlocked listener on a network.
