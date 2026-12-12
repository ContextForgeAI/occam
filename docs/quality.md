# Quality and performance

Compare Occam on a named corpus, a named tool, and a named profile. Do not treat one percentage as a success rate for the web.

On the WRB corpus (48 URLs, 3 interleaved reps, Windows, 2026-12-12) Occam's HTTP-path median latency is on par with DonSeTch; p90 is ~1.7× slower. That run used `occam_transcode` with `OCCAM_PROFILE=full`.

In the same run, the default-profile `occam` call matched `occam_transcode`: retrieval 111/111, false positives 0, median latency ratio 0.98.

Retrieval here means the run returned usable text for the URL. It is not a global success rate, and a smaller token count is not a quality score.
