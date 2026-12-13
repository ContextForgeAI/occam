# Install

Use the release tarball. Node.js 20+ and, when the manifest requires it, the `cosign` CLI.

DO NOT build from source. Do not run `dotnet publish`. If the release tarball is missing, stop and tell the user.

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.2/scripts/get-ff-occam.ps1 | iex
```

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.2/scripts/get-ff-occam.sh | bash
```

Then `occam connect`. Verify with `occam doctor` and `occam smoke`. Smoke calls `occam` on the default profile.

`npx ff-occam@1.4.2` is experimental and does not install the `occam` command.

Canonical write-up: the repository `INSTALL.md`.
