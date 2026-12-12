# Occam

Occam reads a live URL into compact Markdown for an agent, or it refuses with a typed `ok:false`.

<!-- gen:profile-summary -->
Default profile: 6 tools — `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`. Full catalog: 16. Widen with `occam_client_capabilities(profile=…)` or `OCCAM_PROFILE`.
<!-- /gen:profile-summary -->

The first call on a fresh install is `occam` with a URL. `npx ff-occam@1.3.0` is an experimental host-only launcher. The guarded install is the release tarball:

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.ps1 | iex
```

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.3.0/scripts/get-ff-occam.sh | bash
```

## Start here

| Step | Page |
|---|---|
| Install | [install.md](install.md) |
| Connect, verify, first call | [quick-start.md](quick-start.md) |
| Pick a tool for the task | [choosing-a-tool.md](choosing-a-tool.md) |
| Why this shape | [why-occam.md](why-occam.md) |

## Use

| Topic | Page |
|---|---|
| Parameters, generated from code | [tools-reference.md](tools-reference.md) |
| Trust, backends, profiles | [concepts.md](concepts.md) |
| Search, digest, map, crawl, recipes | [playbooks.md](playbooks.md) |
| What a failure code means | [failure-codes.md](failure-codes.md) |
| When a call goes wrong | [troubleshooting.md](troubleshooting.md) |
| Settings, generated from code | [configuration.md](configuration.md) |
| stdio, Streamable HTTP, WebSocket | [transports.md](transports.md) |
| Receipts and experimental tools | [receipts.md](receipts.md) |
| What Occam will not do | [security.md](security.md) |
| Dated comparison | [quality.md](quality.md) |

Older chapters remain on disk until the next docs pass. They are not the front door. Per-tool chapters: [tools/index.md](tools/index.md).
