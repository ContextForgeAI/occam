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

## Token budget on 18 documentation pages

On 2026-12-28 UTC, Windows, this 1.4.5 tree after the focused-budget retention work, default profile `occam` (`occam read`), corpus `corpora/token-budget-docs.jsonl`. Until the GitHub Release is tagged, the published install default remains `1.4.4`. Each page was read in full, then again with a task and budgets 128, 512, and 1500. The baseline arm is a prefix of that same full Markdown whose `o200k_base` count is at most the same budget. A hit means the labeled answer marker is present. A marker hit is not a complete answer.

18/18 full reads returned `ok:true`. 17 pages carried the labeled marker. The ConfigMap page did not contain `minAvailable`, and the no-answer task did not invent that marker.

| Budget | Occam marker hits | Prefix marker hits | Occam only | Prefix only | Both miss |
|---|---|---|---|---|---|
| 128 | 16/17 | 5/17 | 11 | 0 | 1 |
| 512 | 16/17 | 10/17 | 6 | 0 | 1 |
| 1500 | 16/17 | 14/17 | 3 | 1 | 0 |

This tree kept the ConfigMap `1 MiB` limit, the Russian and Chinese MDN `map` openings, `proxy_pass`, `--amend`, Node `path.basename`, Python `json.dumps`, and the Python `del` definition. The remaining Occam marker miss is MDN `Promise.then` at 128, 512, and 1500. The live opening says the method returns another `Promise`. Later windows also keep a Markdown-linked Returns a new Promise sentence and, at 1500, a sentence that writes Promise in backticks. The corpus marker is the exact string `returns a new Promise`. The full-page hit comes from a later sentence that writes then() returns a new promise object. At 1500 the prefix kept that later sentence and Occam did not. This sample is documentation pages with answers near the top more often than not. It is not a web-wide score.

The public budget stayed inside `heuristic-unicode-v1` on every focused read in this run. Eight focused reads still exceeded the same number under `o200k_base`: Node `path.basename` at 128 (133), Python `del` at 512 (527) and 1500 (1681), `json.dumps` at 128 (157) and 1500 (1561), nginx `proxy_pass` at 128 (130), MDN 204 at 128 (131), and Chinese MDN `map` at 1500 (1636).

The earlier 2026-12-28 published `1.4.4` run on the same corpus scored 6/17, 8/17, and 9/17. That older table is a dated baseline, not this tree.

## Token estimator versus tiktoken

Same 2026-12-28 UTC run, full Markdown only, 18 pages. Estimator: `heuristic-unicode-v1`. Tokenizers: tiktoken `o200k_base` and `cl100k_base`. Mean error is estimator minus tokenizer count. Positive means the heuristic counted more tokens than the tokenizer.

| Pages | n | Mean o200k | Mean heuristic | Mean error vs o200k | Mean error vs cl100k |
|---|---|---|---|---|---|
| English code | 4 | 3533.3 | 3515.5 | -17.8 | 23.0 |
| English howto | 4 | 7716.0 | 7892.8 | 176.8 | 304.3 |
| English late section | 1 | 8465 | 7311 | -1154 | -1132 |
| English table | 2 | 11775.0 | 11946.5 | 171.5 | 289.5 |
| English short | 1 | 902 | 866 | -36 | -38 |
| Russian code | 3 | 2086.3 | 2794.0 | 707.7 | 201.7 |
| Russian short | 1 | 634 | 893 | 259 | 34 |
| Chinese MDN | 1 | 3660 | 3335 | -325 | -669 |

The heuristic over-counted every Russian page in this sample versus `o200k_base`, and under-counted the Python tutorial page and the Chinese MDN page. Counts from one tokenizer are not a model bill.

The unit gate also runs 10,000 UTF-16 cuts in both directions and checks `head_safe`, `sandwich`, and `focus_window` at 128, 256, 1500, and 4096, including the whole-response envelope total.
