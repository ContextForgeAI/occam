# Configuration

Set variables in the environment of the MCP host process. `OCCAM_HOME` is the install root. `OCCAM_PROFILE` is the boot profile (`reader` when unset).

## Tool surface profile (`OCCAM_PROFILE`) {#tool-surface-profile-occam_profile}

`reader` is the default. `researcher`, `auditor`, and `full` add tools. `minimal` and `basic` are narrower. `OCCAM_PROFILE_LOCK=1` freezes the list. Without the lock, `occam_client_capabilities(profile=…)` switches it live.

## Client context budget (`OCCAM_CLIENT_CONTEXT_TOKENS`) {#client-context-budget-occam_client_context_tokens}

When set, reads that omit `max_tokens` size themselves from this window. `occam` uses the `budget` argument on that call instead of this variable.

## Session profiles {#session-profiles}

`OCCAM_SESSIONS_ROOT` is the directory of session JSON files. Pass `session_profile` only on tools that declare it. The default `occam` call has no session parameter. Netscape `cookies.txt` is not read directly.

## Receipts {#receipts}

`OCCAM_RECEIPTS` follows `OCCAM_EVIDENCE_MCP` when it is unset. Receipts stay off on a default install. Details: [receipts](receipts.md).

## Remote MCP (TLS, JWT) {#remote-mcp-tls-jwt}

Streamable HTTP and WebSocket bind addresses are in [transports](transports.md). `OCCAM_TLS_CERT_PATH`, `OCCAM_TLS_CERT_PASSWORD`, and `OCCAM_JWT_*` apply when you expose a remote listener. They are not required for stdio.

## PDF OCR (optional scanned PDFs) {#pdf-ocr-optional-scanned-pdfs}

OCR is off until `OCCAM_PDF_OCR=1` and `OCCAM_PDF_OCR_BIN` points at a local binary.

## Limits and public variables

The table is generated from production reads. Internal names are in the contributor section of [AGENTS.md](https://github.com/ContextForgeAI/occam/blob/main/AGENTS.md).

<!-- gen:env-public -->
HTTP extract timeout: 35 s (`HttpExtractBackend.DefaultHttpTimeoutMs`).
Browser extract timeout: 60 s by default (`OCCAM_BROWSER_TIMEOUT_MS`, clamp 15 s–180 s). A cold browser download may wait up to 240 s.
Cascade step ceilings: HTTP 35 s, browser 120 s, total 150 s. The browser ceiling is not the worker default. The worker default of 60 s is what usually stops the browser step.
CPU-queue allowance added to the host's HTTP daemon wait: 15 s.
In-flight HTTP fetches: 8. Connections per origin: 4.
HTTP daemon recycle: RSS default 768 MB (non-numeric or below 32 falls back to 512 MB) or after 50 runs. Idle self-exit in the worker only when RSS is above 256 MiB (`IDLE_RECYCLE_RSS_BYTES = 256 * 1024 * 1024`). Idle TTL default 120000 ms.

| Name | Group | Effect | First reader |
|---|---|---|---|
| `OCCAM_ALLOW_PRIVATE_URLS` | runtime | When 1, private and local URLs are not refused. Default is to block them. | `src/FFOccamMcp.Core/Routing/PrivacyClassifier.cs:7` |
| `OCCAM_ATLAS_MCP` | profile | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:200` |
| `OCCAM_BANNER` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Telemetry/OccamLogger.cs:181` |
| `OCCAM_BATCH_DB_PATH` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Batch/BatchSettings.cs:29` |
| `OCCAM_BATCH_MAX_URLS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Batch/BatchSettings.cs:16` |
| `OCCAM_BATCH_MCP` | profile | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:173` |
| `OCCAM_BATCH_PARALLEL` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Batch/BatchSettings.cs:21` |
| `OCCAM_BATCH_PORT` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Batch/BatchSettings.cs:11` |
| `OCCAM_BROWSER_ACTIONS_MCP` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:212` |
| `OCCAM_BROWSER_AUTOINSTALL` | browser | Operator setting. Unset uses the code default at the reader. | `workers/browser-extract/lib/browser-provision.mjs:16` |
| `OCCAM_BROWSER_CHANNEL` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Cli/OccamCliVerbs.cs:75` |
| `OCCAM_BROWSER_DAEMON` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserExecutionProfile.cs:32` |
| `OCCAM_BROWSER_DAEMON_IDLE_TTL_MS` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserPoolSettings.cs:25` |
| `OCCAM_BROWSER_DAEMON_PORT` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserPoolSettings.cs:35` |
| `OCCAM_BROWSER_EXECUTABLE_PATH` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Cli/OccamCliVerbs.cs:69` |
| `OCCAM_BROWSER_MAX_PARALLEL` | browser | Browser extract parallelism. Default 2. Alias WT_BROWSER_MAX_PARALLEL. | `src/FFOccamMcp.Core/Workers/BrowserConcurrencyGate.cs:28` |
| `OCCAM_BROWSER_NODE_MAX_OLD_SPACE_MB` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/NodeLaunchArguments.cs:19` |
| `OCCAM_BROWSER_POOL_SIZE` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserPoolSettings.cs:23` |
| `OCCAM_BROWSER_PREFER_SYSTEM` | browser | Operator setting. Unset uses the code default at the reader. | `workers/browser-extract/lib/browser-launch-options.mjs:138` |
| `OCCAM_BROWSER_PROFILE` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserExecutionProfile.cs:18` |
| `OCCAM_BROWSER_TIMEOUT_MS` | browser | Per-page browser extract timeout. Default 60000, clamped to 15000–180000. | `src/FFOccamMcp.Core/Workers/BrowserExtractTimeouts.cs:23` |
| `OCCAM_CACHE_DIR` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Caching/TranscodeResponseCache.cs:39` |
| `OCCAM_CANARY_BUCKET_SECONDS` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:64` |
| `OCCAM_CANARY_FRESH_TOLERANCE` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:66` |
| `OCCAM_CANARY_ISSUE_LOG_CAPACITY` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:74` |
| `OCCAM_CANARY_ISSUE_LOG_HOURS` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:72` |
| `OCCAM_CANARY_MCP_PORT` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryMcpRuntime.cs:199` |
| `OCCAM_CANARY_RATE_LIMIT` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:76` |
| `OCCAM_CANARY_RATE_WINDOW_SECONDS` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:78` |
| `OCCAM_CANARY_SENTINEL_BYTES` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:70` |
| `OCCAM_CANARY_STALE_HORIZON` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Canary/CanaryOptions.cs:68` |
| `OCCAM_CHROME_PATH` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Cli/OccamCliVerbs.cs:72` |
| `OCCAM_CLIENT_CONTEXT_TOKENS` | runtime | Ambient context window. Later reads that omit max_tokens size themselves from it. | `src/FFOccamMcp.Core/Client/ClientCapabilityStore.cs:95` |
| `OCCAM_CLIENT_MODEL_ID` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Client/ClientCapabilityStore.cs:108` |
| `OCCAM_CONFIG` | runtime | Operator setting. Unset uses the code default at the reader. | `scripts/lib/operator/onboard-schema.mjs:16` |
| `OCCAM_CONNECT` | install | auto, off, or detect. CI ignores auto unless OCCAM_CONNECT_FORCE=1. | `scripts/lib/operator/connect/policy.mjs:33` |
| `OCCAM_CONNECT_ALL` | install | When 1, connect every detected host without a prompt. | `scripts/lib/operator/connect-onboarding.mjs:39` |
| `OCCAM_CONNECT_FORCE` | install | Operator setting. Unset uses the code default at the reader. | `scripts/lib/operator/connect/policy.mjs:24` |
| `OCCAM_CONNECT_ONLY` | install | Comma-separated host ids to connect. Ignored when OCCAM_CONNECT_ALL=1. | `scripts/lib/operator/connect-onboarding.mjs:49` |
| `OCCAM_CONSENSUS_MCP` | profile | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:193` |
| `OCCAM_CRAWL_MAX_PARALLEL` | runtime | Links-mode crawl parallelism. Unset uses 4 for HTTP, or the browser pool cap. | `src/FFOccamMcp.Core/Crawl/CrawlParallelism.cs:28` |
| `OCCAM_CRAWL_PARALLEL` | runtime | When 0, links-mode crawl fetches pages one at a time. Unset fetches up to 4 HTTP pages at once. | `src/FFOccamMcp.Core/Crawl/CrawlParallelism.cs:23` |
| `OCCAM_DIGEST_MAX_PARALLEL` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/DigestParallelism.cs:23` |
| `OCCAM_DIGEST_PARALLEL` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/DigestParallelism.cs:18` |
| `OCCAM_DOMAIN_TIERS_PATH` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Routing/DomainTierRegistry.cs:315` |
| `OCCAM_EVIDENCE_MCP` | evidence | Registers occam_verify, occam_canary_issue, and occam_canary_verify. Also turns receipts on when OCCAM_RECEIPTS is unset. | `src/FFOccamMcp.Core/Transport/OccamOptInTools.cs:14` |
| `OCCAM_EXAM_MCP` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Exam/ExamMcpRuntime.cs:34` |
| `OCCAM_EXTERNAL_SEARCH_PATH` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Search/ExternalCliSearchProvider.cs:29` |
| `OCCAM_GET_URL` | runtime | Operator setting. Unset uses the code default at the reader. | `scripts/get-ff-occam.sh:5` |
| `OCCAM_HOME` | runtime | Install root used to find workers and the host binary. | `src/FFOccamMcp.Core/Lifecycle/HostIdentity.cs:272` |
| `OCCAM_HOST` | runtime | Legacy snippet label. occam connect does not read this as the host to wire. | `scripts/get-ff-occam.ps1:63` |
| `OCCAM_HOST_THROTTLE_MS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/RobotsThrottleService.cs:32` |
| `OCCAM_HTTPS_PROXY` | network | HTTPS egress proxy for workers. Falls back to OCCAM_HTTP_PROXY when unset. | `src/FFOccamMcp.Core/Workers/EgressProxyConfig.cs:12` |
| `OCCAM_HTTP_DAEMON` | network | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/HttpDaemonHost.cs:66` |
| `OCCAM_HTTP_DAEMON_IDLE_TTL_MS` | network | Idle milliseconds before the HTTP daemon stops. Default 120000. The worker exits on this timer only when RSS is above 256 MiB. The host idle monitor stops the process with no RSS check. Same variable, two mechanisms. | `src/FFOccamMcp.Core/Workers/HttpDaemonHost.cs:74` |
| `OCCAM_HTTP_DAEMON_PORT` | network | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/HttpDaemonHost.cs:69` |
| `OCCAM_HTTP_DAEMON_PREWARM` | network | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:53` |
| `OCCAM_HTTP_DAEMON_RECYCLE_AFTER_RUNS` | network | HTTP daemon recycles after this many extracts. Default 50. | `workers/http-extract/http-daemon.mjs:27` |
| `OCCAM_HTTP_DAEMON_RSS_MB` | network | HTTP daemon recycles at this RSS. Default 768. A non-numeric value or a value below 32 falls back to 512, not 768. | `workers/http-extract/http-daemon.mjs:32` |
| `OCCAM_HTTP_OVERSIZE_MODE` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/shared/lib/response-body-cap.mjs:44` |
| `OCCAM_HTTP_PROXY` | network | HTTP egress proxy for workers. | `src/FFOccamMcp.Core/Workers/EgressProxyConfig.cs:11` |
| `OCCAM_INSTALL_DIR` | install | Operator setting. Unset uses the code default at the reader. | `scripts/get-ff-occam.ps1:57` |
| `OCCAM_JWT_AUDIENCE` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:198` |
| `OCCAM_JWT_ISSUER` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:197` |
| `OCCAM_JWT_JWKS_URI` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:201` |
| `OCCAM_JWT_METADATA_URI` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:200` |
| `OCCAM_KEYS_ROOT` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Receipts/ReceiptSigner.cs:89` |
| `OCCAM_LOG` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Telemetry/OccamLogger.cs:201` |
| `OCCAM_MAX_PDF_BYTES` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/http-extract/lib/http-extract-run.mjs:592` |
| `OCCAM_MAX_RESPONSE_BYTES` | runtime | HTTP body cap. Default 8 MiB. Above the cap the extract fails as response_too_large. | `workers/shared/lib/response-body-cap.mjs:29` |
| `OCCAM_MCP_MAX_MESSAGE_BYTES` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/WebSocketMcpStreams.cs:122` |
| `OCCAM_NODE_BIN` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/NodeRuntime.cs:25` |
| `OCCAM_NODE_MAX_OLD_SPACE_MB` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/NodeLaunchArguments.cs:24` |
| `OCCAM_NO_COLOR` | runtime | Operator setting. Unset uses the code default at the reader. | `scripts/lib/operator/install-ux.mjs:75` |
| `OCCAM_NO_PROXY` | network | Comma-separated hosts that bypass the egress proxy. | `src/FFOccamMcp.Core/Workers/EgressProxyConfig.cs:13` |
| `OCCAM_PDF_OCR` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/shared/lib/pdf-ocr.mjs:18` |
| `OCCAM_PDF_OCR_ARGS` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/shared/lib/pdf-ocr.mjs:43` |
| `OCCAM_PDF_OCR_BIN` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/shared/lib/pdf-ocr.mjs:33` |
| `OCCAM_PDF_OCR_TIMEOUT_MS` | runtime | Operator setting. Unset uses the code default at the reader. | `workers/shared/lib/pdf-ocr.mjs:39` |
| `OCCAM_PLAYBOOKS_LOCAL_ROOT` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Playbooks/PlaybookPaths.cs:17` |
| `OCCAM_PLAYWRIGHT_BROWSERS_PATH` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/PlaywrightEnvironment.cs:47` |
| `OCCAM_PROFILE` | profile | Boot profile. Unset or unknown uses reader. Does not lock the session unless OCCAM_PROFILE_LOCK=1. | `src/FFOccamMcp.Core/Transport/OccamToolProfile.cs:90` |
| `OCCAM_PROFILE_LOCK` | profile | When 1, occam_client_capabilities(profile=…) cannot change the tool surface. | `src/FFOccamMcp.Core/Transport/OccamToolProfile.cs:82` |
| `OCCAM_PROXY_LIST` | network | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/ProxyListParser.cs:16` |
| `OCCAM_PROXY_LIST_FILE` | network | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/ProxyListParser.cs:10` |
| `OCCAM_RECEIPTS` | evidence | Receipt v1. When unset, follows OCCAM_EVIDENCE_MCP. Off unless that flag or this variable turns receipts on. | `src/FFOccamMcp.Core/Consensus/ConsensusService.cs:117` |
| `OCCAM_RELEASE_BASE` | install | Operator setting. Unset uses the code default at the reader. | `scripts/get-ff-occam.ps1:69` |
| `OCCAM_RELEASE_BASE_URL` | install | Operator setting. Unset uses the code default at the reader. | `packages/occam-mcp/bin/occam-mcp.js:50` |
| `OCCAM_REMOTE_MAX_SESSIONS` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/RemoteMcpAuthOptions.cs:43` |
| `OCCAM_REPO_URL` | runtime | Operator setting. Unset uses the code default at the reader. | `scripts/install.ps1:12` |
| `OCCAM_REQUEST_HEADERS_FILE` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Session/RequestHeadersMerger.cs:37` |
| `OCCAM_RESPECT_ROBOTS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/RobotsThrottleService.cs:31` |
| `OCCAM_RID` | install | win-x64, linux-x64, or osx-arm64. Other values are rejected. | `scripts/get-ff-occam.ps1:55` |
| `OCCAM_ROBOTS_TIMEOUT_MS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Composition/OccamServiceCollectionExtensions.cs:98` |
| `OCCAM_SEARCH_403_COOLDOWN_S` | search | Seconds a search arm stays paused after HTTP 403. Default 20. | `src/FFOccamMcp.Core/Search/SearchProviderHealth.cs:43` |
| `OCCAM_SEARCH_API_KEY` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/SearchService.cs:72` |
| `OCCAM_SEARCH_DEGRADE_MINUTES` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Search/SearchProviderHealth.cs:40` |
| `OCCAM_SEARCH_FANOUT_TIMEOUT_MS` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/SearchService.cs:120` |
| `OCCAM_SEARCH_PROVIDER` | search | Singular search arm. Unset uses local SearXNG on 127.0.0.1:8888 when JSON answers, otherwise duckduckgo+mojeek+bing fan-out. | `src/FFOccamMcp.Core/Services/SearchService.cs:329` |
| `OCCAM_SEARCH_PROVIDERS` | search | keyless selects the six built-in HTML search engines. | `src/FFOccamMcp.Core/Services/SearchService.cs:322` |
| `OCCAM_SEARCH_PROVIDER_GAP_MS` | search | Minimum gap between calls to the same search arm. Default 300. 0 disables the gap. | `src/FFOccamMcp.Core/Search/SearchProviderHealth.cs:46` |
| `OCCAM_SEARCH_PROVIDER_TIMEOUT_MS` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/SearchService.cs:118` |
| `OCCAM_SEARCH_RATE_MAX` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Search/SearchProviderHealth.cs:35` |
| `OCCAM_SEARCH_RATE_WINDOW_S` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Search/SearchProviderHealth.cs:37` |
| `OCCAM_SEARCH_TIMEOUT_MS` | search | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Composition/OccamServiceCollectionExtensions.cs:84` |
| `OCCAM_SEARCH_URL` | search | SearXNG base URL. Unset uses 127.0.0.1:8888 when that local JSON instance answers. | `src/FFOccamMcp.Core/Services/SearchService.cs:405` |
| `OCCAM_SESSIONS_ROOT` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Session/SessionProfileHeaders.cs:122` |
| `OCCAM_SITE_GENOME_FETCH` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Playbooks/PlaybookResolveOptions.cs:16` |
| `OCCAM_TIME_ANCHOR` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Receipts/TimeAnchorService.cs:18` |
| `OCCAM_TIMINGS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/HttpDaemonHost.cs:48` |
| `OCCAM_TLS_CERT_PASSWORD` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:196` |
| `OCCAM_TLS_CERT_PATH` | remote | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpCli.cs:195` |
| `OCCAM_TRANSLATE_API_KEY` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/TranslationService.cs:59` |
| `OCCAM_TRANSLATE_TIMEOUT_MS` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Composition/OccamServiceCollectionExtensions.cs:82` |
| `OCCAM_TRANSLATE_URL` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Services/TranslationService.cs:30` |
| `OCCAM_TSA_TIMEOUT_MS` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Composition/OccamServiceCollectionExtensions.cs:75` |
| `OCCAM_TSA_URL` | evidence | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Receipts/TimeAnchorService.cs:78` |
| `OCCAM_VERBOSE` | runtime | Operator setting. Unset uses the code default at the reader. | `scripts/get-ff-occam.ps1:66` |
| `OCCAM_VERSION` | install | Release version the bootstrap downloads. Unset uses the script default. | `scripts/get-ff-occam.ps1:54` |
| `OCCAM_WATCH_DB_PATH` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Watch/WatchStore.cs:32` |
| `OCCAM_WATCH_MCP` | profile | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Transport/OccamMcpServerRegistration.cs:185` |
| `OCCAM_WORKERS_FORCE_INSTALL` | install | Operator setting. Unset uses the code default at the reader. | `scripts/lib/ensure-workers-deps.mjs:93` |
| `PLAYWRIGHT_BROWSERS_PATH` | browser | Playwright browser cache directory. | `src/FFOccamMcp.Core/Services/FeatureDiscoveryService.cs:22` |
| `WT_BROWSER_MAX_PARALLEL` | browser | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Workers/BrowserConcurrencyGate.cs:28` |
| `WT_OCCAM_BANNER` | runtime | Fallback name for OCCAM_BANNER. | `src/FFOccamMcp.Core/Telemetry/OccamLogger.cs:181` |
| `WT_OCCAM_LOG` | runtime | Fallback name for OCCAM_LOG. | `src/FFOccamMcp.Core/Telemetry/OccamLogger.cs:201` |
| `WT_PLAYBOOKS_PATH` | runtime | Operator setting. Unset uses the code default at the reader. | `src/FFOccamMcp.Core/Playbooks/PlaybookPaths.cs:33` |
<!-- /gen:env-public -->
