### occam

Record `CascadeResponseDto` in `src/FFOccamMcp.Core/Cascade/CascadeResponseMapper.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `partial` | bool |
| `url` | string |
| `markdown` | string? |
| `failure` | CascadeFailureDto? |
| `playbookId` | string? |
| `backend` | string? |
| `maxTokens` | int? |
| `focusQuery` | string? |
| `contentHash` | string? |
| `mode` | string |
| `steps` | CascadeStepDto[] |
| `omitted` | string[] |
| `hint` | string? |

### occam_transcode success

Record `OccamTranscodeSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamTranscodeUrlInfo |
| `markdown` | string |
| `backend` | string |
| `mediaRefs` | OccamTranscodeMediaRefInfo[]? |
| `compile` | OccamTranscodeCompileInfo? |
| `session` | OccamTranscodeSessionInfo? |
| `confidence` | double |
| `quality` | OccamTranscodeQualityInfo? |
| `receipt` | OccamTranscodeReceiptInfo? |
| `recovery` | OccamTranscodeRecoveryInfo[]? |
| `unchanged` | bool? |
| `agentHints` | OccamTranscodeAgentHintsInfo? |
| `chunks` | Workers.WorkerExtractChunkInfo[]? |
| `screenshot` | string? |
| `cached` | bool? |
| `cacheAgeS` | int? |
| `blocks` | Workers.WorkerExtractBlockInfo[]? |
| `tables` | Workers.WorkerExtractTableInfo[]? |
| `feed` | Workers.WorkerExtractFeedInfo? |
| `translatedMarkdown` | string? |
| `translatedTo` | string? |
| `meta` | Workers.WorkerExtractMetaInfo? |
| `diff` | OccamTranscodeDiffInfo? |
| `llmsTxt` | bool? |
| `timings` | OccamTranscodeTimingsInfo? |
| `browserProvisioned` | OccamTranscodeBrowserProvisionedInfo? |
| `contentHash` | string? |
| `deltaOnly` | bool? |
| `materializationKey` | string? |
| `access` | Semantics.SemanticAccessInfo? |
| `focus` | Semantics.SemanticFocusInfo? |
| `completeness` | Semantics.SemanticCompletenessInfo? |
| `verdict` | string? |
| `toc` | OccamTranscodeTocEntry[]? |
| `mustContain` | OccamTranscodeMustContainInfo? |
| `statusCode` | int? |
| `pagination` | OccamPaginationInfo? |

### occam_transcode failure

Record `OccamTranscodeFailureResponse` in `src/FFOccamMcp.Core/Tools/OccamTranscodeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamTranscodeUrlInfo |
| `failure` | OccamTranscodeFailureInfo |
| `agentMeta` | OccamTranscodeAgentMetaInfo? |
| `agentHints` | OccamTranscodeAgentHintsInfo? |
| `timings` | OccamTranscodeTimingsInfo? |
| `receipt` | ReceiptEnvelope? |
| `browserProvisioned` | OccamTranscodeBrowserProvisionedInfo? |
| `recovery` | OccamTranscodeRecoveryInfo[]? |
| `access` | Semantics.SemanticAccessInfo? |
| `focus` | Semantics.SemanticFocusInfo? |
| `completeness` | Semantics.SemanticCompletenessInfo? |
| `verdict` | string? |
| `next_action` | string? |

### occam_digest success

Record `OccamDigestSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamDigestModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `digestId` | string |
| `items` | OccamDigestItemInfo[] |
| `combined` | string? |
| `stats` | OccamDigestStatsInfo |
| `agentHints` | OccamDigestAgentHintsInfo? |
| `timestamp` | string |
| `sourceUrl` | string? |
| `discoveredLinks` | OccamDigestDiscoveredLinkInfo[]? |
| `unchanged` | bool? |

### occam_probe success

Record `OccamProbeSuccessResponse` in `src/FFOccamMcp.Core/Tools/OccamProbeModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `url` | OccamProbeUrlInfo |
| `classification` | OccamProbeClassificationInfo |
| `recommendation` | OccamProbeRecommendationInfo |
| `policy` | OccamProbePolicyInfo |
| `statusCode` | int |
| `contentType` | string? |
| `probeLatencyMs` | int |
| `agentHints` | OccamProbeAgentHintsInfo |
| `socialMeta` | OccamProbeSocialMetaInfo? |
| `redirectChain` | string[]? |
| `timestamp` | string |
| `access` | Semantics.SemanticAccessInfo? |

### occam_crawl

Record `CrawlOutcome` in `src/FFOccamMcp.Core/Crawl/CrawlModels.cs`. Wire names follow camelCase unless `JsonPropertyName` overrides.

| Field | Type |
|---|---|
| `ok` | bool |
| `seedUrl` | string |
| `pages` | IReadOnlyList<CrawlPageResult> |
| `requested` | int |
| `succeeded` | int |
| `failed` | int |
| `resumeToken` | string? |
| `remaining` | int |
| `failureCode` | string? |
| `failureMessage` | string? |
| `jsonl` | string? |
| `complete` | bool? |
| `stoppedAt` | CrawlStoppedAt? |
| `records` | JsonElement[]? |
| `recordCount` | int? |
| `recordKey` | string? |
| `recordsDeduped` | int? |
| `recordsFilteredOut` | int? |
| `recordSchema` | Dictionary<string, OccamRecordFieldSchemaInfo>? |
| `declaredTotal` | int? |
| `empty` | bool? |
| `warnings` | string[]? |
| `duplicates` | CrawlDuplicate[]? |
