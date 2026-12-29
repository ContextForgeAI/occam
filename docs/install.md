# Install

Install Occam from the published tarball, then connect your AI app. The long agent contract is [INSTALL.md](https://github.com/ContextForgeAI/occam/blob/main/INSTALL.md).

<!-- gen:profile-summary -->
Default profile: 6 tools — `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`. Full catalog: 16. Widen with `occam_client_capabilities(profile=…)` or `OCCAM_PROFILE`.
<!-- /gen:profile-summary -->

The line above is the reader profile (6 tools). The full catalog is 16, and the six-profile list lives in the [tools reference](tools-reference.md).

## Before you run it

- Node.js 24.15 or newer, on `PATH`.
- The `cosign` CLI, when the release manifest declares `signaturePolicy=required-cosign-v1`. The bootstrap then checks the Cosign bundle and fails closed if `cosign` is missing. Use Cosign 3. Releases after `1.4.6` need Cosign 2.4 or newer. SHA-256 is always checked. A later check of the host binary can skip Cosign and print a warning. Signature checks do not make page text true.
  - Windows: `winget install --id Sigstore.Cosign -e`
  - macOS: `brew install cosign`
  - Linux: `brew install cosign`, or the binary steps on the [Cosign install page](https://docs.sigstore.dev/cosign/system_config/installation/)
- No .NET SDK.

Published RIDs are `win-x64`, `linux-x64`, and `osx-arm64`. Other architectures are rejected before download.

## One command

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.6/scripts/get-ff-occam.ps1 | iex
```

Linux x64 / macOS Apple Silicon:

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.6/scripts/get-ff-occam.sh | bash
```

The script downloads `ff-occam-<version>-<rid>.tar.gz`, checks the manifest, extracts to `~/.local/share/ff-occam`, runs doctor, and runs `occam connect`.

## npm

`npx ff-occam@1.4.6` and `npm install -g ff-occam@1.4.6` are experimental. The command name is `ff-occam`, not `occam`. That package does not run `occam connect` or `occam doctor`.

## What you should see

The installer reports Ready only after the host check. The default profile is reader. Do not treat a tools list of every core tool as the success check for that profile.

Next: [quick start](quick-start.md).
