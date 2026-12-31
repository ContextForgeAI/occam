# Quality and performance

Each result below names its corpus, tool, and profile. Do not treat one percentage as a success rate for the web. A smaller token count is not a quality score.

## Passage selection on 28 held-out documentation pages

On 2026-12-29 UTC, Windows, default profile `occam(url, task, budget)`. The 28 questions and their answer patterns were frozen before passage selection was implemented, and none of these pages was used to tune it. The set has 25 English and 3 Russian documentation pages, mostly about defaults, limits, and options. A hit means every answer pattern for the question matches the returned text.

"Before" is 1.4.6 with the focus fallback. "Prefix" is the start of Occam's full extract.

| Budget | Occam before | Occam after | Prefix |
|---|---|---|---|
| 128 | 6/28 | 17/28 | 0/28 |
| 512 | 14/28 | 25/28 | 2/28 |
| 1500 | 19/28 | 27/28 | 11/28 |

All fetches succeeded. One miss for both Occam columns at every budget is a Spring Boot properties page whose answer was absent from Occam's full extract. Pattern matching is imperfect: at 128 it rejected a correct `Default: 4.` from Occam after. The questions favor lookups of a single fact, and 28 pages cannot separate close scores.

The 20 pages used during development went from 4, 11, and 14 hits to 15, 19, and 20 in an offline replay. On the 17 labeled pages below, the same replay kept 16, 17, and 17 when matching ignores case and Markdown formatting. The miss is MDN `Promise.then` at 128, where the opening definition is cut before it states the return.

## Token budget on 18 documentation pages

This is a dated baseline from before passage selection. On 2026-12-29 UTC, Windows, the 1.4.6 tree after the focused-budget return-window work, default profile `occam` (`occam read`), corpus `corpora/token-budget-docs.jsonl`. Each page was read in full, then again with a task and budgets 128, 512, and 1500. The baseline arm is a prefix of that same full Markdown whose `o200k_base` count is at most the same budget. A hit means the labeled answer marker is present. A marker hit is not a complete answer.

18/18 full reads returned `ok:true`. 17 pages carried the labeled marker. The ConfigMap page did not contain `minAvailable`, and the no-answer task did not invent that marker.

| Budget | Occam marker hits | Prefix marker hits | Occam only | Prefix only | Both miss |
|---|---|---|---|---|---|
| 128 | 17/17 | 5/17 | 12 | 0 | 0 |
| 512 | 17/17 | 10/17 | 7 | 0 | 0 |
| 1500 | 17/17 | 14/17 | 3 | 0 | 0 |

That tree kept the ConfigMap `1 MiB` limit, the Russian and Chinese MDN `map` openings, `proxy_pass`, `--amend`, Node `path.basename`, Python `json.dumps`, the Python `del` definition, and MDN `Promise.then`. The `then` query asks what the method returns. The window kept the later Description sentence that names `then()` and states the return. At 128 that sentence was the whole focused read. Larger windows also kept the Markdown-linked Return value paragraph. This sample is documentation pages with answers near the top more often than not. It is not a web-wide score.

The public budget stayed inside `heuristic-unicode-v1` on every focused read in this run. Seven focused reads still exceeded the same number under `o200k_base`: Node `path.basename` at 128 (133), Python `del` at 512 (527) and 1500 (1681), `json.dumps` at 128 (157), nginx `proxy_pass` at 128 (130), MDN 204 at 128 (131), and Chinese MDN `map` at 1500 (1636).

The earlier 2026-12-28 published `1.4.5` run on the same corpus scored 16/17 at 128, 512, and 1500. The remaining miss on that tree was the exact MDN `Promise.then` marker. The published `1.4.4` run scored 6/17, 8/17, and 9/17.

## Token estimator versus tiktoken

Same 2026-12-29 UTC run, full Markdown only, 18 pages. Estimator: `heuristic-unicode-v1`. Tokenizers: tiktoken `o200k_base` and `cl100k_base`. Mean error is estimator minus tokenizer count. Positive means the heuristic counted more tokens than the tokenizer.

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
