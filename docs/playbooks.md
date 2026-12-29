# Playbooks and recipes

Recipes you can run on the default profile are below. Saving a site recipe is a later step, on the `full` profile.

## Read one page

```text
occam({ "url": "https://example.com" })
```

`task` focuses the extract. `budget` is a token cap (minimum 128). Omit both for a plain read. If you pass both and `task` selects almost nothing, `markdown` is the opening of the page and `hint` says so ([focus fallback](concepts.md#focus-fallback)).

## Find, then read

```text
occam_search({ "query": "occam mcp" })
occam_digest({ "urls": "[\"https://example.com\"]" })
```

Search returns handles. On the default profile, pass the result URL into `occam` or a handle/url into `occam_digest`. `occam` does not accept search handles. Digest merges per URL. `combined` is not a cross-page summary written by a model.

## Links on a site

```text
occam_map({ "url": "https://nginx.org", "max_links": 8 })
```

`source` defaults to `homepage`. Sitemap is the right source when you know the site publishes one. `https://example.com` is a single page: mapping it returns `thin_extract`, and `source: "sitemap"` returns `sitemap_not_found`.

## Walk further

```text
occam_crawl({ "url": "https://example.com", "max_pages": 4 })
```

Crawl stays on the same site and can resume. It is a reader tool. It is not behind an extra flag. Each page has a `title` when one is known, and repeated copies of a document move to `duplicates` ([details](concepts.md#crawl-pages)).

When a host recipe exposes listing records, crawl can return flat rows instead of markdown. Prices in that response are already in the stated unit.

```text
occam_crawl({ "url": "https://www.kufar.by/l/videokarty", "follow": "pagination", "output": "records", "max_pages": 2, "filters": "{\"price\":{\"lte\":2000}}" })
```

Use `resume_token` to continue. Do not convert those prices again.

## When the extract is wrong

Stop if the code is a hard challenge (`stop` or `skip_url`). Do not invent a bypass.

<!-- advanced:researcher -->

If you will visit the site again and the profile can author recipes, switch to `full`, call `tools/list`, then `occam_playbook_heal`, `occam_playbook_lint`, and `occam_playbook_save`. A saved recipe with `knowledge_schema` is what `occam_extract_knowledge` requires. That tool is on `researcher`, not on `reader`.

`occam` turns playbook resolution off for the rest of the call when the lookup misses. `occam_transcode` keeps `playbook_policy=auto` unless you set `off`.
<!-- /advanced:researcher -->
