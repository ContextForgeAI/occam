# Redirects to apply in phase 3

Not applied in phase 2. Old files stay where they are. The MkDocs nav already points at the new pages. When phase 3 moves or deletes a file, add a redirect from the old site path to the target below.

Site root: `https://contextforgeai.github.io/occam/`.

| Old path | New path |
|---|---|
| `getting-started/` | `quick-start/` |
| `what-is-occam/` | `` (home) |
| `trust-and-safety/` | `security/` |
| `quality-baseline/` | `quality/` |
| `recipes/` | `playbooks/` |
| `tools/` | `tools-reference/` |
| `tools/occam/` | `tools-reference/` |
| `tools/occam_transcode/` | `tools-reference/#occam_transcode` |
| `guides/read-a-page/` | `quick-start/` |
| `connect/` | `quick-start/` |
| `mcp-hosts/` | `quick-start/` |
| `experimental/` | `receipts/#experimental` |
| `how-occam-works/` | `concepts/` |
| `acquisition/` | `concepts/` |
| `materialization/` | `concepts/` |
| `handbook/` | `concepts/` |
| `faq/` | `troubleshooting/` |
| `documentation-map/` | `` (home) |
| `reference/mcp-api/` | repository `MCP_API_SPEC.md` |
| `developers/contributing/` | `AGENTS.md` |
| `rc2/` | remove from the site; do not redirect into the public guide |
| `research/` | remove from the site |
| `testing/` | remove from the site |
| `maintenance/` | remove from the site |
| `development/` | remove from the site |

GitHub release v1.3.0 keeps the README and docs that were tagged. Do not rewrite that tag. The badge and raw links on the tag keep pointing at the old text until a later release. In-repo links that still use old anchors were given matching heading ids on the rewritten pages (`tools-reference`, `configuration`, `concepts`, `receipts`, `quick-start`).

Phase 3 also moves `docs/rc2/`, `docs/research/`, `docs/testing/`, `docs/development/`, `docs/maintenance/`, and `docs-audit/` to gitignored `docs-internal/` in the same commit that updates the inbound links. `corpora/*.PROMPT.md` moves only in the commit that updates `AGENTS.md` sections 8 and 9. Fixture markdown under `benchmarks/**/fixtures/` is test data and stays put.
