HTTP extract timeout: 35 s (`HttpExtractBackend.DefaultHttpTimeoutMs`).
Browser extract timeout: 60 s by default (`OCCAM_BROWSER_TIMEOUT_MS`, clamp 15 s–180 s). A cold browser download may wait up to 240 s.
Cascade step ceilings: HTTP 35 s, browser 120 s, total 150 s. The browser ceiling is not the worker default. The worker default of 60 s is what usually stops the browser step.
CPU-queue allowance added to the host's HTTP daemon wait: 15 s.
In-flight HTTP fetches: 8. Connections per origin: 4.
HTTP daemon recycle: RSS default 768 MB (non-numeric or below 32 falls back to 512 MB) or after 50 runs. Idle self-exit in the worker only when RSS is above 256 MiB (`IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024`). Idle TTL default 120000 ms.
