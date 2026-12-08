# ADR-0019 — Promote `occam_crawl` into default reader

- **Status:** Accepted
- **Date:** 2026-12-08
- **Depends on:** [ADR-0018](0018-crawl-mcp.md), WRB fetch Phase A ≥40/48

## Context

DonSeTch ships crawl in its default surface. Occam’s `occam_crawl` was env-gated
(`OCCAM_CRAWL_MCP=1`) and capped (32 pages/call, caller-held `resume_token`).
The power pivot (A→B + evidence-2) slimmed default `reader` first; promoting crawl
was deferred until acquisition metrics landed.

## Decision

1. Phase A WRB fetch **≥40/48** on pin `52025c30…` with 0% false positives — **met**
   (2026-12-08: Occam 40/48 vs DonSeTch 41/48).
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
- WRB crawl arm maps to real `occam_crawl` (not `occam_map` discovery proxy).
- Operators who previously set `OCCAM_CRAWL_MCP=1` need no change; the flag is a no-op.
