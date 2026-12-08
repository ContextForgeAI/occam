# ADR-0019 — Promote `occam_crawl` into default reader (deferred)

- **Status:** Proposed / deferred (pivot B2)
- **Date:** 2026-12-08
- **Depends on:** [ADR-0018](0018-crawl-mcp.md), WRB fetch Phase A ≥40/48

## Context

DonSeTch ships crawl in its default four-tool surface. Occam’s `occam_crawl` remains
env-gated (`OCCAM_CRAWL_MCP=1`) and capped (32 pages/call, caller-held `resume_token`).
The power pivot (A→B + evidence-2) slims default `reader` to capabilities + `occam` +
`search` + `digest` + `map` first. Promoting crawl into that default is a separate
product decision once acquisition metrics land.

## Decision (when unblocked)

1. Require Phase A WRB fetch **≥40/48** on pin `52025c30…` with 0% false positives.
2. Move `occam_crawl` from env-only registration into the **core catalog**
   (`OccamToolNames`) **or** into `reader` exposure while keeping a soft cap.
3. Update public MCP contract fingerprint, `docs/handbook/18-exposure.md`, skill,
   and `OCCAM_CRAWL_MCP` docs (flag becomes redundant or means “raise caps”).
4. Keep honesty: crawl does not unlock CAPTCHAs; walls stay typed failures.

## Non-goals

- Server-side durable crawl job store
- CAPTCHA / residential unlocker
- Replacing `occam_map` discovery semantics without a migration note

## Consequences

- Default tool count rises by one; agent schemas grow.
- WRB crawl arm can stop proxying through `occam_map` only (adapter update).
- Until this ADR is Accepted, `OCCAM_CRAWL_MCP=1` remains the only enable path.
