# Occam

Occam is a local MCP server that fetches a URL and returns its text as compact Markdown, or a typed `ok:false` when it does not know the page. A raw fetch spends the context window on HTML chrome. Occam tries HTTP first, opens a local browser when that attempt failed for a reason a browser might fix, and can cap the Markdown with a token budget.

[![Release](https://img.shields.io/github/v/release/ContextForgeAI/occam?label=release)](https://github.com/ContextForgeAI/occam/releases/latest)
[![License: AGPL-3.0](https://img.shields.io/badge/license-AGPL--3.0-blue.svg)](LICENSE)
[![Docs](https://img.shields.io/badge/docs-contextforgeai.github.io%2Foccam-0ea5e9)](https://contextforgeai.github.io/occam/)

<!-- gen:profile-summary -->
Default profile: 6 tools — `occam_client_capabilities`, `occam`, `occam_search`, `occam_digest`, `occam_map`, `occam_crawl`. Full catalog: 16. Widen with `occam_client_capabilities(profile=…)` or `OCCAM_PROFILE`.
<!-- /gen:profile-summary -->

A successful `occam` call looks like this:

```json
{
  "ok": true,
  "url": "https://example.com/",
  "markdown": "# Example Domain\n\nThis domain is for use in documentation examples."
}
```

## Install

Use the release tarball. You need Node.js 24.15 or newer and the `cosign` command. You do not need a .NET SDK. Release `1.4.8` declares `signaturePolicy=required-cosign-v1`: the installer checks the Cosign bundle and stops if `cosign` is missing. The signature checks the archive, not the page text.

Windows (PowerShell):

```powershell
irm https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.8/scripts/get-ff-occam.ps1 | iex
```

Linux x64 / macOS Apple Silicon:

```bash
curl -fsSL https://raw.githubusercontent.com/ContextForgeAI/occam/v1.4.8/scripts/get-ff-occam.sh | bash
```

`npx ff-occam@1.4.8` is experimental. It starts the MCP host only. It does not install the `occam` command. Full rules: [INSTALL.md](INSTALL.md).

## Connect

After install, the bootstrap runs `occam connect`. You can also run it yourself.

| Hosts | What happens |
|---|---|
| Cursor, Claude Code, Claude Desktop, Codex CLI, Gemini CLI, Hermes Agent, OpenClaw | Auto-detected. One host is connected for you. If several are present, Occam waits until you pick one, or you set `OCCAM_CONNECT_ALL=1`. |
| VS Code / Copilot, Cline, Roo Code, Windsurf, Zed, OpenCode | Need an explicit `occam connect --only` (`vscode`, `cline`, `roo`, `windsurf`, `zed`, `opencode`). These paths are not validated end to end. |
| Goose, Junie | Manual. `occam snippet` prints the JSON to paste. |

## Verify

Run `occam smoke`. It calls `occam` on the default profile and reports whether that call returned `ok`, plus the size of the tool list.

## First call

From an agent, pass only the URL:

```text
occam({ "url": "https://example.com" })
```

From the shell, the same read is:

```text
occam read https://example.com
occam read https://example.com --max-tokens 1500
```

`--max-tokens` is sent as `budget` (minimum 128). `--focus` is sent as `task`.

## Expectations

- `ok:true` includes `markdown`.
- `ok:false` means the page text is unknown. Read `failure.code` and do not fill the page in from memory.
- Occam does not solve CAPTCHAs. A challenge comes back as `captcha_or_challenge`.
- `thin_extract` is a failed extract, not proof that the page was short.
- Receipts stay off until you turn evidence on. Dated measurements of budgeted reads are in [Quality and performance](docs/quality.md).

When a site has a local recipe, the read uses it. Those recipes are [playbooks](docs/playbooks.md). Saving one needs the `full` profile.

## Next

| You want | Open |
|---|---|
| The short path | [docs/index.md](docs/index.md) · [quick start](docs/quick-start.md) |
| Which tool | [choosing a tool](docs/choosing-a-tool.md) |
| A site recipe | [playbooks](docs/playbooks.md) |
| Parameters | [tools reference](docs/tools-reference.md) |
| Agents | [llms.txt](llms.txt) |
| Contract | [MCP_API_SPEC.md](MCP_API_SPEC.md) |
| Contributors | [AGENTS.md](AGENTS.md) |
