# Guide: Structured extraction

## What is this?

Pull typed fields (`facts[]`) when a playbook defines a knowledge schema.

## When should I use it?

You need fields (price, version, author) — not just prose Markdown.

## Minimal flow

```text
occam_playbook_resolve(url)
→ if schema present → occam_extract_knowledge(url)
→ else → occam_transcode(url) for prose
```

```json
{ "name": "occam_extract_knowledge", "arguments": { "url": "https://example.com/product" } }
```

## Expected result

- `facts[]` plus metadata such as `meta.koId` when the schema applies.
- When the matched schema class defines `records`: flat `records[]` with final typed values, `recordCount`, `recordKey`, `recordsDeduped`, `recordSchema` (`unit`, `final: true`), optional `pagination: { nextUrl, source }`, `declaredTotal`, and `empty: true` on confirmed empty listings.
- `confidence` — heuristic extraction confidence, not a correctness guarantee.
- **`receipt` — extraction telemetry only** (`confidence`, `elapsedMs`). This is **not** Occam Receipt v1: no `contentHash`, no signature, **`occam_verify` does not accept it**. For signed integrity, use [`occam_transcode`](../tools/occam_transcode.md) or [`occam_claim_check`](../tools/occam_claim_check.md) on the same URL.

## Multi-page listings

For paginated catalogs or classifieds, use `occam_crawl(url=..., follow="pagination", output="records", filters=...)` to follow `nextUrl` serially, deduplicate across pages, and filter records server-side without pulling page markdown into context. See [ADR-0020](../adr/0020-crawl-pagination-records.md).

## What can go wrong?

No schema → use transcode. `playbook_assertion_failed` → extracted values failed self-verification (e.g., `price_out_of_declared_range` or `unit_mismatch`) and are **untrusted**; do not use them. Bad selectors → playbook heal/lint/save (authoring path only).

## Next

- [Example: structured extraction](../examples/structured-extraction.md)
- [`occam_extract_knowledge`](../tools/occam_extract_knowledge.md)
- [Receipts — not Receipt v1](../receipts.md#not-receipt-v1-extract_knowledge-receipt)
