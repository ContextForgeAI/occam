# Why Occam — advantages and knobs at a glance

**Audience:** humans *and* agents. Read this **before** treating Occam as “just another web fetch.”

**Status:** STABLE summary of shipped surfaces · deep links only — not a second API contract  
**Contract:** runtime `tools/list` + [MCP API](reference/mcp-api.md) win on schemas.

---

## Why not a generic fetch / model memory?

| Generic fetch / memory | Occam |
|------------------------|--------|
| Empty shell, HTML chrome, or invented text | Live acquire → compact Markdown **or** typed `ok:false` |
| Agent guesses missing pages from training | **`ok:false` = content unknown** — never substitute memory |
| Raw HTML burns the context window | Token budget + focus prune (**not** a LLM summarizer) |
| One opaque “read” | Ladder: HTTP → browser; search / map / digest; public API adapters where HTML is walled |
| Silent length = “bad page” | `thin_extract` ≠ `short_quality` success |

Default one-page call on slim **`reader`**: **`occam(url)`**. Full knobs: widen to `researcher` / `full` then `occam_transcode`.

---

## Skills (product)

Tools matter as finished abilities, not as a large catalog.

1. **Local web power under a budget** — honesty (`ok:false` = unknown; `thin_extract` ≠ `short_quality`) + token contract (`occam_client_capabilities` ~20% of context, or explicit `max_tokens` / focus) + acquisition ladder (HTTP → browser; Stack Exchange / npm / crates API adapters) + discovery (search / map) + many URLs (`occam_digest`). One-call facade: `occam`.  
2. **Learn a site recipe** — when default extract fails: heal → lint → save (`OCCAM_PROFILE=full`), then reuse via resolve / transcode / `occam_extract_knowledge`.  
3. **Optional evidence** — Receipt v1 + `occam_verify` / canary only when the host sets **`OCCAM_EVIDENCE_MCP=1`**. Integrity vs a local key is **not** proof that the model understood the page (unmeasured vs hallucination).  
4. **Size the tool surface** (opt-in) — `OCCAM_EXAM_MCP=1` grades a **submitted behaviour record** and may change `tools/list`.

Also: **local-first** defaults (SSRF / private URL blocks); Cosign on *releases* ≠ page truth. Opt-in batch / watch / crosscheck / atlas / browser actions / crawl stay behind env flags — [experimental](experimental.md).

---

## Knobs agents actually use

### Budget and focus (on `occam` / `occam_transcode` when exposed)

| Knob | Effect |
|------|--------|
| `occam_client_capabilities(context_tokens=…)` | Ambient output budget |
| `max_tokens` / `fit_markdown` + `focus_query` | Hard cap / BM25 prune |
| `toc` / `section` / `must_contain` | Structural / needle focus |

### Reach

| Surface | When |
|---------|------|
| `backend_policy` | Force `http` / `browser` / `http_then_browser` |
| `session_profile` | Operator cookies for login walls (no CAPTCHA solve) |
| `occam_search` | Default DDG+Mojeek fan-out; `OCCAM_SEARCH_PROVIDERS=keyless` → five HTML arms |
| Hard CAPTCHA | **Permanent non-goal** — stop + operator `session_profile` only |
| Crawl (opt-in) | `OCCAM_CRAWL_MCP=1` → `occam_crawl` ([ADR-0019](adr/0019-crawl-default-promote.md) for a future default promote) |

---

## Occam vs generic scrapers (honesty)

Occam competes on **local keyless acquisition**, **typed failures**, **token-aware compile**, and **playbooks** — not on “we proved the agent read the page.” It is **not** a residential unlocker and will **not** ship a CAPTCHA solver. Product default stays **`reader` = 5 tools**; widen mid-session with `occam_client_capabilities(profile=…)` or boot `OCCAM_PROFILE=full` for authoring.

---

## Tool map (one line each)

| Goal | Tool / flag |
|------|-------------|
| Size later reads | `occam_client_capabilities` |
| One page | `occam` (default reader) |
| Many URLs | `occam_digest` |
| Site links | `occam_map` |
| Open web URLs | `occam_search` |
| Full-knob read / probe / typed fields | `profile=researcher` → `occam_transcode` / `occam_probe` / `occam_extract_knowledge` |
| Site recipe | `occam_playbook_*` (`full`) |
| Evidence | `OCCAM_EVIDENCE_MCP=1` → `occam_verify` / canary |
| Opt-in extras | watch / batch / crosscheck / atlas / browser_interact / crawl / exam — [experimental](experimental.md) |

Default profile **`reader`** exposes **5** day-to-day tools; `full` exposes **15** core tools. Runtime `tools/list` is authoritative.

---

## Do not overclaim

- Receipts / canary = integrity or sentinel checks vs a key — **not** that the model read or understood the page.  
- Attest / claim_check = heuristic retrieval aids — **not** general NLI truth.  
- Exam MCP = grade of a submitted record — **not** the host running tasks for the agent.  
- Crosscheck = comparison — **not** consensus proof.  
- Cosign = release authenticity — **not** page-content truth.  
- No CAPTCHA unlocker.

---

## Paste this to an agent (git / docs)

```text
Read docs/why-occam.md (or https://contextforgeai.github.io/occam/why-occam/) then llms.txt.
Do not treat Occam as generic fetch. Prefer local power + honesty failures + token knobs.
Default reader: occam(url) / occam_digest / occam_search / occam_map.
On ok:false never invent page text. Evidence tools need OCCAM_EVIDENCE_MCP=1 — optional, not a trust moat.
```

Deep links: [choosing a tool](choosing-a-tool.md) · [configuration](configuration.md) · [tools index](tools/index.md) · [experimental](experimental.md)
