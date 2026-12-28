# Quality and performance

Compare Occam on a named corpus, a named tool, and a named profile. Do not treat one percentage as a success rate for the web.

On 2026-12-26, Windows, WRB pin `52025c304f6cdd242eb6d3fef2f0cb3700838fbd`, Occam `occam_transcode` / `occam_search` / `occam_crawl` with `OCCAM_PROFILE=full` was compared with DonSeTch 5.8.1 on the same pin. Search used the unset default: a local SearXNG JSON instance on `127.0.0.1:8888` answered on that host. Without that instance the default remains DuckDuckGo + Mojeek + Bing.

| Arm | Occam | DonSeTch 5.8.1 |
|---|---|---|
| Fetch retrieval | 41/48, tier 1 100%, tier 2 100%, tier 3 46.2%, false positives 0 | 42/48, tier 1 100%, tier 2 100%, tier 3 53.8%, false positives 0 |
| Fetch speed, successful reads | median 1485 ms, p90 4109 ms | median 1364 ms, p90 2055 ms |
| Search | recall 87.3%, precision 94.5%, coverage 100% | recall 49.1%, precision 100%, coverage 100% |
| Crawl | coverage 52.0%, precision 52.7%, 89 pages | coverage 28.5%, precision 80.0%, 60 pages |

Fetch misses on that Occam run were honest refusals: Crunchbase, Leboncoin, Indeed, Etsy, and Target. Live sites move. A later `occam` read of `https://www.etsy.com/` returned `http_403` after the capped browser retry. That is not a second scorecard. Crawl coverage stays below 100% where the WRB known URLs no longer match the live MDN and RFC paths. Occam does not rewrite those URLs.

An earlier WRB note from 2026-12-12 remains a dated baseline: Occam HTTP-path median latency was on par with DonSeTch, and p90 was about 1.7× slower. That run also used `occam_transcode` with `OCCAM_PROFILE=full`. In the same 2026-12-12 run, default-profile `occam` matched `occam_transcode`: retrieval 111/111, false positives 0, median latency ratio 0.98.

Retrieval here means the run returned usable text for the URL. It is not a global success rate, and a smaller token count is not a quality score.
