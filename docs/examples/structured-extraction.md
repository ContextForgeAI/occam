# Example: Structured extraction

```json
{ "name": "occam_playbook_resolve", "arguments": { "url": "https://example.com/item" } }
```

If resolve shows a knowledge schema:

```json
{
  "name": "occam_extract_knowledge",
  "arguments": {
    "url": "https://example.com/item"
  }
}
```

If there is no schema, use [`occam_transcode`](read-one-page.md) for prose instead.

## Expected

```json
{
  "ok": true,
  "facts": [{ "name": "title", "value": "…", "selector": "…" }],
  "meta": { "koId": "…" },
  "confidence": 0.82,
  "receipt": { "confidence": 0.82, "elapsedMs": 1240 }
}
```

- `facts[]` aligned to the playbook schema — values are as-extracted, unsigned.
- **`receipt` is extraction telemetry**, not Receipt v1. Do not pass it to [`occam_verify`](../tools/occam_verify.md). For signed integrity on the same page, use `occam_transcode` or `occam_claim_check`.

## Multi-page listing with `occam_crawl`

For paginated listings backed by a `records` schema and `pagination` block:

```json
{
  "name": "occam_crawl",
  "arguments": {
    "url": "https://classifieds.example/l/electronics?query=gpu",
    "follow": "pagination",
    "output": "records",
    "max_pages": 5,
    "filters": "{\"price\":{\"lte\":1000,\"or_null\":true}}"
  }
}
```

Returns flat deduplicated `records[]` (with `recordSchema` declaring final units, `complete`, `declaredTotal`, and no markdown bloat). `price: null` means no numeric price; `or_null: true` retains those records alongside numeric matches ≤ 1000.

## Next

- [Guide: structured extraction](../guides/structured-extraction.md)
- [Receipts — telemetry vs Receipt v1](../receipts.md#not-receipt-v1-extract_knowledge-receipt)
- [Dataset export](dataset-export.md)
