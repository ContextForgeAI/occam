# Recipes

## One page

```text
occam({ "url": "https://example.com" })
```

## Search then read

```text
occam_search({ "query": "occam mcp" })
occam({ "url": "https://example.com" })
```

Pass the URL from the search result. The default `occam` tool does not take a search handle.

## Several pages

```text
occam_digest({ "urls": "[\"https://example.com\"]" })
```

`combined` is a per-URL merge, not a model-written synthesis.
