# Install

Use the release tarball. Node.js 20+ and, when the manifest requires it, the `cosign` CLI.

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.ps1 | iex
```

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.sh | bash
```

Then `occam connect`. Verify with `occam doctor` and a call to `occam`. Do not use `occam smoke` as the default-profile check: it calls `occam_probe`.

`npx ff-occam@1.3.0` is experimental and does not install the `occam` command.

Canonical write-up: the repository `INSTALL.md`.
