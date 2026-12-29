# Troubleshooting

## The installer stops before download

The RID is not `win-x64`, `linux-x64`, or `osx-arm64`, or `cosign` is not on `PATH` while the manifest requires it. Install Cosign, or install on a published RID. Do not build from source to get past this.

Windows: `winget install --id Sigstore.Cosign -e`. macOS: `brew install cosign`. Linux: `brew install cosign`, or the binaries on the [Cosign install page](https://docs.sigstore.dev/cosign/system_config/installation/).

If the installer says your Cosign cannot verify the release's Sigstore bundle, upgrade to Cosign 3 and run the installer again. `cosign version` shows the installed version. Windows: `winget upgrade --id Sigstore.Cosign -e`. Homebrew: `brew upgrade cosign`.

## `occam` is not a command

The experimental npm package `ff-occam@1.4.6` does not install the operator CLI. Use the tarball bootstrap in [install](install.md). A global `npm install` of `ff-occam` followed by `occam connect` is the wrong pair.

## Connect did nothing

More than one AI app was detected, so `occam connect` waits. Re-run with `--only cursor` or `--only claude-code`, or set `OCCAM_CONNECT_ALL=1`. `--detect-only` shows what it found.

## The tool list is shorter than an old screenshot

That is the reader profile. `occam_transcode` and `occam_probe` are not on it. Call `occam`, or run `occam read` from the shell. `occam smoke` checks that same default call.

## Search says to call a missing tool

On the default profile the next read is `occam` with the result URL, or `occam_digest` with a handle or URL. `occam` does not accept `S1` or `H…`. `occam_transcode` is on `researcher` and `full`.

## `ok:false`

Read `failure.code` in [failure codes](failure-codes.md). `workers_unavailable` means run `occam doctor` and confirm `OCCAM_HOME` points at the install. `captcha_or_challenge` is a stop for Turnstile (`skip_url`), hCaptcha, and DataDome. Occam does not solve them. `http_401` and `http_403` mean the page is unknown. Do not fill it in from memory.

## The browser never starts

`occam doctor` reports the browser. The first browser extract can spend the provision grace (up to 240 s) downloading Chromium. Later calls use the 60 s default unless `OCCAM_BROWSER_TIMEOUT_MS` is set.

## A page comes back huge

HTTP bodies over the cap fail as `response_too_large` (default cap 8 MiB, `OCCAM_MAX_RESPONSE_BYTES`). That is a refusal, not a partial page you should cite.
