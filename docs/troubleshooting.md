# Troubleshooting

## The installer stops before download

The RID is not `win-x64`, `linux-x64`, or `osx-arm64`, or `cosign` is not on `PATH` while the manifest requires it. Install Cosign, or install on a published RID. Do not build from source to get past this.

## `occam` is not a command

The experimental npm package `ff-occam@1.3.0` does not install the operator CLI. Use the tarball bootstrap in [install](install.md). A global `npm install` of `ff-occam` followed by `occam connect` is the wrong pair.

## Connect did nothing

More than one AI app was detected, so `occam connect` waits. Re-run with `--only cursor` or `--only claude-code`, or set `OCCAM_CONNECT_ALL=1`. `--detect-only` shows what it found.

## The tool list is shorter than an old screenshot

That is the reader profile. `occam_transcode` and `occam_probe` are not on it. Call `occam`. `occam smoke` and `occam read` call tools outside that profile, so they are the wrong success test here.

## `ok:false`

Read `failure.code` in [failure codes](failure-codes.md). `workers_unavailable` means run `occam doctor` and confirm `OCCAM_HOME` points at the install. `captcha_or_challenge` is a stop for Turnstile (`skip_url`), hCaptcha, and DataDome. Occam does not solve them.

## The browser never starts

`occam doctor` reports the browser. The first browser extract can spend the provision grace (up to 240 s) downloading Chromium. Later calls use the 60 s default unless `OCCAM_BROWSER_TIMEOUT_MS` is set.

## A page comes back huge

HTTP bodies over the cap fail as `response_too_large` (default cap 8 MiB, `OCCAM_MAX_RESPONSE_BYTES`). That is a refusal, not a partial page you should cite.
