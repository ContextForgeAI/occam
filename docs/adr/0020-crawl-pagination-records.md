# ADR-0020: Pagination-Driven Crawl and Structured Listing Records

- **Status:** Accepted
- **Date:** 2026-12-10
- **Supersedes / Extends:** ADR-0018 (Resumable Crawl MVP), ADR-0019 (Reader Default)

## Context

Multi-page classifieds and catalog listings (such as Next.js SSR listings with cursor pagination and embedded JSON state) fail under ordinary link-map crawling:

1. Sitemaps and homepage link maps do not enumerate search-result pagination chains (`?cursor=<token>`).
2. Returning full page markdown for N listing pages wastes context tokens and forces the LLM to re-parse prices and units from prose, risking ×100 / ÷100 minor-unit errors.
3. Filtering large result sets inside the model context is expensive and error-prone.

## Decision

Extend the existing `occam_extract_knowledge`, `occam_transcode`, and `occam_crawl` tools without adding new MCP tools:

1. **Structured `records` + closed transform vocabulary (WP1–WP3):** Playbook `knowledge_schema.<class>.records` extracts flat JSON objects from either a JSON element (`JSON.parse` only, never `eval`) or CSS rows, applies a closed list of deterministic transforms (`parse_number`, `zero_to_null`, `divide:N`, `multiply:N`, `round:D`, `trim`, `lower`, `upper`, `absolute_url`, `parse_date`, `to_string`), deduplicates by `key`, and returns a single `recordSchema` with final units. Source paths and transform lists are never echoed in agent-facing responses.
2. **Pagination discovery (WP4):** Workers detect `nextUrl` from the host-resolved winning playbook's `pagination.next` block (or generic `link`/`a rel=next` fallback when no playbook block is active), enforcing same-origin, http(s)-only, and loop guards. `occam_transcode` and `occam_extract_knowledge` emit `pagination: { nextUrl, source }` only when a next page is found.
3. **Playbook self-verification (WP9):** Optional `assertions` (`records_min`, `unit_from`, `range_from`, `total_from`, `empty_result`) cross-check extracted records against page JSON-LD / state. More than 10% out-of-range values fail closed with `playbook_assertion_failed`.
4. **Pagination crawl mode (WP5):** `occam_crawl` gains additive parameters `follow` (`links` | `pagination`), `output` (`pages` | `records`), and `filters` (JSON object with `lt`/`lte`/`gt`/`gte`/`eq`/`contains` and per-field boolean `or_null`, default `false`). Pagination mode runs serially with ≥1000 ms same-host politeness delay, deduplicates across pages, supports partial success with `stoppedAt` + v2 `resume_token`, and omits markdown when `output=records`.

## Non-Goals

- Durable crawl job store, SQLite persistence, or `occam_query_db` (still out of scope per ADR-0019).
- Browser-driven pagination clicks or XHR/fetch interception.
- Automatic currency conversion or speculative price inference (`price: null` means no numeric price, not a guessed reason).
