# Pivot WRB baseline — 2026-12-08

Pinned WRB `52025c304f6cdd242eb6d3fef2f0cb3700838fbd`.

## Fresh fetch-only re-score (post Phase A)

Same pin, same machine, parallel arms:

| | Occam (pivot tree) | DonSeTch **5.7.10** |
|--|--:|--:|
| Artifact | `artifacts/wrb/52025c304f6c/results/occam-pivot.json` | `…/external_cli-pivot.json` |
| Timestamp | 2026-12-08T23:03:13 | 2026-12-08T23:03:22 |
| Host | `OCCAM_FORCE_DOTNET_RUN=1` @ `f723b1d` + uncommitted SO adapter | native CLI, archive flag removed (5.x live default) |

| Metric | Occam | DonSeTch | Better |
|--------|------:|---------:|--------|
| Retrieval | **40/48 (83.3%)** | **41/48 (85.4%)** | DonSeTch (−1) |
| Tier 1 | 100% (19/19) | 100% | tie |
| Tier 2 | **100% (16/16)** | 100% | tie |
| Tier 3 | 38.5% (5/13) | 46.2% (6/13) | DonSeTch |
| False positives | 0% | 0% | tie |
| Success p50 | 2156 ms | 1112 ms | DonSeTch |
| Success p90 | 4359 ms | 1807 ms | DonSeTch |

Phase A target **≥40/48** met. SO ×4 now true_positive via `stackexchange_question`.

### Sole acquisition gap (Occam miss / DonSeTch OK)

- `https://www.leboncoin.fr/` (DataDome) — DonSeTch OK ~1858 ms; Occam true_negative ~10.5 s. Prior README note: system Chrome/Edge often flips this; re-check `OCCAM_BROWSER_CHANNEL`.

### Shared honest misses (both TN)

- Crunchbase ×3 (PerimeterX)
- Indeed jobs
- Reuters AI category
- Etsy listing
- Target AirPods product

### Occam Tier-3 successes this run

Kayak, gov.uk/benefits, Bitdefender, Discord safety, HN item?id=1.

## Phase 0 reference (pre-pivot, 2026-09-07)

| Metric | Occam | DonSeTch 3.6.7 |
|--------|------:|---------------:|
| Retrieval | 36/48 (75%) | 42/48 (87.5%) |
| Tier 2 | 75% | 100% |

Delta vs September: Occam **+4** (SO); competitor arm on 5.7.10 scored **41** (was 42) — Leboncoin still competitor-only among current gaps.

## LebonCoin micro (2026-12-08 post-score)

One-shot `backend=browser`:

| Channel | Result |
|---------|--------|
| `OCCAM_BROWSER_CHANNEL=chrome` | `extraction_failed` |
| `OCCAM_BROWSER_CHANNEL=msedge` | `ok:true`, probe «leboncoin» present |

Do not claim Chrome always clears DataDome. WRB fetch without forcing `msedge` may stay 40/48. Documented in `scripts/bench/README.md`.

## B2 status

[ADR-0019](../../adr/0019-crawl-default-promote.md) **Accepted**: `occam_crawl` in core + default `reader` (6 tools). WRB crawl arm maps to real `occam_crawl` (not `occam_map` proxy). Full crawl WRB arm not re-scored in this note.

## HTTP-path latency note (2026-12-12)

On the WRB corpus (48 URLs, 3 interleaved reps, Windows, 2026-12-12) Occam's HTTP-path median latency is on par with DonSeTch; p90 is ~1.7× slower.

## Notes

- Search/crawl WRB arms not measured in the fetch scorecard above.
- Adapter fix for DonSeTch 5.x: dropped obsolete `--archive off` from `scripts/bench/wrb/external_cli.py` (flag errors → 0/48).
- Compare: `node scripts/bench/compare-wrb.mjs artifacts/wrb/52025c304f6c/results/occam-pivot.json artifacts/wrb/52025c304f6c/results/external_cli-pivot.json`
