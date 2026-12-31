# ADR-0019 — Promote `occam_crawl` into default reader

- **Status:** Accepted
- **Date:** 2026-12-08
- **Depends on:** [ADR-0018](0018-crawl-mcp.md)

## Context

Reading a section of a site is an everyday agent task. Occam’s `occam_crawl` was env-gated
(`OCCAM_CRAWL_MCP=1`) and capped (32 pages/call, caller-held `resume_token`).
The power pivot (A→B + evidence-2) slimmed default `reader` first; promoting crawl
was deferred until acquisition metrics landed.

## Decision

1. Phase A acquisition check on a fixed live-URL set with 0% false positives — **met**
   (2026-12-08).
2. Move `occam_crawl` into the **core catalog** (`OccamToolNames`) and into default
   **`reader`** exposure (soft caps unchanged: 32 pages/call, caller `resume_token`).
3. `OCCAM_CRAWL_MCP` is **redundant** for registration (ignored for enable/disable).
   Soft caps stay code-enforced; raising caps remains a future product change, not
   this flag.
4. Keep honesty: crawl does not unlock CAPTCHAs; walls stay typed failures.

## Non-goals

- Server-side durable crawl job store
- CAPTCHA / residential unlocker
- Raising the 32-page soft cap via env in this change

## Consequences

- Default `reader` tool count is **6**; full core catalog is **16**.
- Operators who previously set `OCCAM_CRAWL_MCP=1` need no change; the flag is a no-op.
