# Quality and performance

Compare Occam on a named corpus, a named tool, and a named profile. Do not treat one percentage as a success rate for the web.

On the WRB corpus (48 URLs, 3 interleaved reps, Windows, 2026-12-12) Occam's HTTP-path median latency is on par with DonSeTch; p90 is ~1.7× slower. That run used `occam_transcode` with `OCCAM_PROFILE=full`. The p90 gap is a real loss on that corpus. These numbers will be refreshed after the 2026-12-13 rerun.

A separate close run dated 2026-12-13 (`artifacts/perf/close-2026-12-13`) measured `occam` against `occam_transcode`: retrieval 111/111, false positives 0, latency ratio 0.98. That artifact is not in this commit. The sentence is the owner's measurement and has not been re-run for this page.

Retrieval here means the run returned usable text for the URL. It is not a global success rate, and a smaller token count is not a quality score.
