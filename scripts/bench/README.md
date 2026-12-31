# FF-Occam benchmark harness

Maintainer scripts that measure Occam's own extraction quality, latency, and resource use.
**Purpose is quality discovery (find pages where Occam does the wrong thing), not marketing numbers.**
A "bad" run (many failures) is the *most* valuable — it's the bug list.

## Files

| File | Role |
|------|------|
| `token-budget-docs.mjs` | Small labeled docs corpus: full Occam read vs focused budget vs prefix cut. |
| `hallucination-bench.mjs` | Trap corpus: typed Occam refusals vs a naive raw fetch. |
| `performance-audit.mjs` | Warm HTTP-daemon latency matrix. |
| `leak-probe.mjs`, `proc-tree-sampler.ps1` | Memory and process leak probe for a long-running host. |
| `hn-rss-*.mjs` | Fetch and per-stage timing breakdowns for one RSS feed. |
| `tool-selection-ab.mjs`, `capture-proxy.mjs`, `replay-capture.mjs` | A/B checks of how a model picks Occam tools. |
| `build-corpus.mjs` | Build a content-focused corpus from a Tranco CSV (drops CDN/API/DNS infra domains). |
| `package.json` | Declares the only dep (`tiktoken`, o200k tokenizer). `npm install` here before first run. |

## Run

```bash
cd scripts/bench && npm install            # once — installs tiktoken
cd ../..                                    # back to repo root

# Small documentation budget comparison (needs OCCAM_HOME and tiktoken)
node scripts/bench/token-budget-docs.mjs

# Warm daemon latency
node scripts/bench/performance-audit.mjs

# Leak probe
node scripts/bench/leak-probe.mjs --iters=50 --policy=http
```

Each script documents its own flags in its header.

## Method notes (honesty rules)

- Tokens via **tiktoken o200k_base**, never `length/4`.
- Occam failure code is read from `failure.code` (nested), not a top-level field.
- Report misses and failures alongside successes.
- A smaller token count is not a quality score.
- `build-corpus.mjs` output is Tranco-sourced but infra-filtered; bare homepages, so it under-represents deep article pages — slice/interpret accordingly.

## Tranco list

Get a list id + CSV:
```bash
curl -sL "https://tranco-list.eu/api/lists/date/latest"     # -> {"list_id":"XNW4N",...}
curl -sL "https://tranco-list.eu/download/<list_id>/<N>" -o artifacts/bench-scratch/tranco-top<N>.csv
```
