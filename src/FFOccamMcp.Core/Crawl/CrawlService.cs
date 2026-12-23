using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OccamMcp.Core.Compile;
using OccamMcp.Core.Probe;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Services;
using OccamMcp.Core.Tools;

namespace OccamMcp.Core.Crawl;

/// <summary>
/// Resumable same-domain crawl (ADR-0018, ADR-0020): map-based link crawl or pagination chain
/// with optional structured records output and post-dedupe filtering.
/// </summary>
public interface ICrawlService
{
    Task<CrawlOutcome> CrawlAsync(
        string? seedUrl,
        string? resumeToken,
        int maxPages,
        int maxLinksDiscover,
        string mapSource,
        OccamBackendPolicy backendPolicy,
        string? focusQuery,
        bool fitMarkdown,
        int? perUrlMaxTokens,
        string? sessionProfile,
        string playbookPolicy,
        bool includeJsonl,
        CancellationToken cancellationToken,
        string follow = "links",
        string output = "pages",
        string? filters = null);
}

public sealed class CrawlService(
    MapService mapService,
    TranscodePipeline pipeline,
    KnowledgeExtractService? extractService = null) : ICrawlService
{
    public const int MaxPagesCap = 32;
    public const int DefaultMaxPages = 8;
    public const int MaxSeenKeysCap = 2000;
    private const int ResumeVersionLinks = 1;
    private const int ResumeVersionPagination = 2;

    /// <summary>Serial politeness delay between fetches to the same host in pagination mode (ms).</summary>
    internal int PolitenessDelayMs { get; init; } = 1000;

    /// <summary>Optional test seam for deterministic multi-page / partial-failure unit tests.</summary>
    internal Func<string, OccamBackendPolicy, string?, Task<KnowledgeExtractResult>>? ExtractOverrideForTests { get; init; }

    public async Task<CrawlOutcome> CrawlAsync(
        string? seedUrl,
        string? resumeToken,
        int maxPages,
        int maxLinksDiscover,
        string mapSource,
        OccamBackendPolicy backendPolicy,
        string? focusQuery,
        bool fitMarkdown,
        int? perUrlMaxTokens,
        string? sessionProfile,
        string playbookPolicy,
        bool includeJsonl,
        CancellationToken cancellationToken,
        string follow = "links",
        string output = "pages",
        string? filters = null)
    {
        var normalizedFollow = (follow ?? "links").Trim().ToLowerInvariant();
        if (normalizedFollow is not ("links" or "pagination"))
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", "follow must be \"links\" or \"pagination\".");
        }

        var normalizedOutput = (output ?? "pages").Trim().ToLowerInvariant();
        if (normalizedOutput is not ("pages" or "records"))
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", "output must be \"pages\" or \"records\".");
        }

        if (normalizedOutput == "records" && !Playbooks.PlaybookPolicy.ShouldApply(playbookPolicy))
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", "output=\"records\" cannot be used with playbook_policy=\"off\".");
        }

        if (!string.IsNullOrWhiteSpace(filters) && normalizedOutput != "records")
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", "filters requires output=\"records\".");
        }

        if (!RecordFilterSet.TryParse(filters, out var filterSet, out var filterError))
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", filterError ?? "Invalid filters.");
        }

        maxPages = Math.Clamp(maxPages, 1, MaxPagesCap);
        maxLinksDiscover = Math.Clamp(maxLinksDiscover, 1, MapService.MaxLinksCap);

        if (normalizedFollow == "pagination")
        {
            return await CrawlPaginationAsync(
                seedUrl,
                resumeToken,
                maxPages,
                backendPolicy,
                focusQuery,
                fitMarkdown,
                perUrlMaxTokens,
                sessionProfile,
                playbookPolicy,
                includeJsonl,
                normalizedOutput,
                filterSet,
                cancellationToken).ConfigureAwait(false);
        }

        if (normalizedOutput == "records")
        {
            return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", "output=\"records\" requires follow=\"pagination\".");
        }

        List<string> queue;
        string seed;
        if (!string.IsNullOrWhiteSpace(resumeToken))
        {
            if (!TryDecodeResume(resumeToken, out var state, out var decodeError))
            {
                return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", decodeError!);
            }

            seed = state.Seed;
            queue = [.. state.Queue];
        }
        else
        {
            if (string.IsNullOrWhiteSpace(seedUrl)
                || !Uri.TryCreate(seedUrl, UriKind.Absolute, out _))
            {
                return CrawlOutcome.Fail(seedUrl ?? "", "invalid_url", "seed url is required when resume_token is omitted.");
            }

            seed = seedUrl.Trim();
            queue = await BuildQueueAsync(seed, maxLinksDiscover, mapSource, sessionProfile, focusQuery, cancellationToken)
                .ConfigureAwait(false);
            if (queue.Count == 0)
            {
                return CrawlOutcome.Fail(seed, "crawl_empty", "No crawlable URLs discovered from seed.");
            }
        }

        var batch = queue.Take(maxPages).ToList();
        var remaining = queue.Skip(maxPages).ToList();
        var pages = new List<CrawlPageResult>(batch.Count);
        var succeeded = 0;
        var failed = 0;

        foreach (var url in batch)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var options = new OccamTranscodeOptions
            {
                MaxTokens = perUrlMaxTokens,
                FitMarkdown = fitMarkdown,
                FocusQuery = string.IsNullOrWhiteSpace(focusQuery) ? null : focusQuery.Trim(),
                SessionProfile = sessionProfile,
                PlaybookPolicy = playbookPolicy,
            };

            var outcome = await pipeline.TranscodeAsync(url, backendPolicy, options, cancellationToken)
                .ConfigureAwait(false);
            if (outcome.Ok)
            {
                succeeded++;
                pages.Add(new CrawlPageResult(
                    url,
                    true,
                    Title: null,
                    outcome.Markdown,
                    null,
                    outcome.Backend,
                    outcome.TokensEstimated ?? TokenEstimator.Estimate(outcome.Markdown ?? string.Empty),
                    outcome.LatencyMs));
            }
            else
            {
                failed++;
                pages.Add(new CrawlPageResult(
                    url,
                    false,
                    null,
                    null,
                    FailureCodeStrings.Normalize(outcome.FailureCode ?? "extraction_failed"),
                    outcome.Backend,
                    0,
                    outcome.LatencyMs));
            }
        }

        string? nextResume = remaining.Count == 0
            ? null
            : EncodeResume(new CrawlResumeState(ResumeVersionLinks, seed, [.. remaining]));

        string? jsonl = null;
        if (includeJsonl)
        {
            var sb = new StringBuilder();
            foreach (var page in pages)
            {
                sb.AppendLine(JsonSerializer.Serialize(page, CrawlJsonContext.Default.CrawlPageResult));
            }

            jsonl = sb.ToString();
        }

        return new CrawlOutcome(
            Ok: true,
            SeedUrl: seed,
            Pages: pages,
            Requested: batch.Count,
            Succeeded: succeeded,
            Failed: failed,
            ResumeToken: nextResume,
            Remaining: remaining.Count,
            Jsonl: jsonl);
    }

    private async Task<CrawlOutcome> CrawlPaginationAsync(
        string? seedUrl,
        string? resumeToken,
        int maxPages,
        OccamBackendPolicy backendPolicy,
        string? focusQuery,
        bool fitMarkdown,
        int? perUrlMaxTokens,
        string? sessionProfile,
        string playbookPolicy,
        bool includeJsonl,
        string output,
        RecordFilterSet? filterSet,
        CancellationToken cancellationToken)
    {
        string seed;
        string? currentUrl;
        var seenKeyHashes = new HashSet<string>(StringComparer.Ordinal);

        if (!string.IsNullOrWhiteSpace(resumeToken))
        {
            if (!TryDecodeResume(resumeToken, out var state, out var decodeError))
            {
                return CrawlOutcome.Fail(seedUrl ?? "", "invalid_arguments", decodeError!);
            }

            seed = state.Seed;
            currentUrl = state.NextUrl;
            if (state.SeenKeys is not null)
            {
                foreach (var k in state.SeenKeys)
                {
                    if (!string.IsNullOrEmpty(k))
                    {
                        seenKeyHashes.Add(k);
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(currentUrl))
            {
                return CrawlOutcome.Fail(seed, "invalid_arguments", "resume_token has no next URL to continue.");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(seedUrl) || !Uri.TryCreate(seedUrl, UriKind.Absolute, out _))
            {
                return CrawlOutcome.Fail(seedUrl ?? "", "invalid_url", "seed url is required when resume_token is omitted.");
            }

            seed = seedUrl.Trim();
            currentUrl = seed;
        }

        var visitedUrls = new HashSet<string>(StringComparer.Ordinal);
        var pages = new List<CrawlPageResult>();
        var dedupedRecords = new List<JsonElement>();
        var warnings = new HashSet<string>(StringComparer.Ordinal);
        var knownFields = new HashSet<string>(StringComparer.Ordinal);
        string? recordKey = null;
        Dictionary<string, OccamRecordFieldSchemaInfo>? recordSchema = null;
        int? declaredTotal = null;
        var siteEmptyMatched = false;
        var recordsDeduped = 0;

        // R1: validate filter field names against the resolved schema BEFORE the first fetch.
        if (output == "records" && filterSet is not null && ExtractOverrideForTests is null && extractService is not null
            && !string.IsNullOrWhiteSpace(currentUrl)
            && extractService.TryResolveRecordFields(currentUrl, out var resolvedRecordFields))
        {
            if (!filterSet.ValidateFields(resolvedRecordFields, out var preflightFieldError))
            {
                return CrawlOutcome.Fail(seed, "invalid_arguments", preflightFieldError ?? "Unknown filter field.");
            }
        }
        var succeeded = 0;
        var failed = 0;
        var requested = 0;
        CrawlStoppedAt? stoppedAt = null;
        string? nextUrl = null;
        string? lastHost = null;

        for (var pageIndex = 1; pageIndex <= maxPages && !string.IsNullOrWhiteSpace(currentUrl); pageIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!visitedUrls.Add(currentUrl))
            {
                nextUrl = null;
                break; // loop guard
            }

            var currentHost = Uri.TryCreate(currentUrl, UriKind.Absolute, out var curUri) ? curUri.Host : null;
            if (pageIndex > 1
                && PolitenessDelayMs > 0
                && !string.IsNullOrEmpty(currentHost)
                && string.Equals(currentHost, lastHost, StringComparison.OrdinalIgnoreCase))
            {
                await Task.Delay(PolitenessDelayMs, cancellationToken).ConfigureAwait(false);
            }
            lastHost = currentHost;
            requested++;

            if (output == "records")
            {
                if (ExtractOverrideForTests is null && extractService is null)
                {
                    return CrawlOutcome.Fail(seed, "workers_unavailable", "KnowledgeExtractService is not registered.");
                }

                var extractResult = ExtractOverrideForTests is not null
                    ? await ExtractOverrideForTests(currentUrl, backendPolicy, sessionProfile).ConfigureAwait(false)
                    : await Task.Run(() => extractService!.Extract(currentUrl, backendPolicy, sessionProfile), cancellationToken).ConfigureAwait(false);

                if (!extractResult.Ok)
                {
                    failed++;
                    var code = FailureCodeStrings.Normalize(extractResult.FailureCode ?? "extraction_failed");
                    if (succeeded == 0)
                    {
                        return CrawlOutcome.Fail(seed, code, extractResult.FailureMessage ?? code);
                    }

                    stoppedAt = new CrawlStoppedAt(pageIndex, currentUrl, code);
                    nextUrl = currentUrl; // resume retries the failing page
                    break;
                }

                succeeded++;
                if (extractResult.Warnings is not null)
                {
                    foreach (var w in extractResult.Warnings)
                    {
                        warnings.Add(w);
                    }
                }

                if (extractResult.DeclaredTotal.HasValue && !declaredTotal.HasValue)
                {
                    declaredTotal = extractResult.DeclaredTotal.Value;
                }

                if (extractResult.Empty == true)
                {
                    siteEmptyMatched = true;
                }

                recordKey ??= extractResult.RecordKey;
                if (recordSchema is null && extractResult.RecordSchema is not null)
                {
                    recordSchema = extractResult.RecordSchema.ToDictionary(
                        p => p.Key,
                        p => new OccamRecordFieldSchemaInfo(p.Value.Unit, p.Value.Final, p.Value.Note),
                        StringComparer.Ordinal);
                    foreach (var k in recordSchema.Keys)
                    {
                        knownFields.Add(k);
                    }
                }

                recordsDeduped += extractResult.RecordsDeduped ?? 0;

                if (extractResult.Records is { ValueKind: JsonValueKind.Array } arr)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in item.EnumerateObject())
                            {
                                knownFields.Add(prop.Name);
                            }
                        }

                        if (!string.IsNullOrEmpty(recordKey)
                            && item.ValueKind == JsonValueKind.Object
                            && item.TryGetProperty(recordKey, out var keyEl)
                            && keyEl.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                        {
                            var hash = HashKeyPrefix(keyEl.ToString());
                            if (!seenKeyHashes.Add(hash))
                            {
                                recordsDeduped++;
                                continue;
                            }
                        }

                        dedupedRecords.Add(item.Clone());
                    }
                }

                nextUrl = extractResult.Pagination?.NextUrl;
                currentUrl = nextUrl;
            }
            else
            {
                var options = new OccamTranscodeOptions
                {
                    MaxTokens = perUrlMaxTokens,
                    FitMarkdown = fitMarkdown,
                    FocusQuery = string.IsNullOrWhiteSpace(focusQuery) ? null : focusQuery.Trim(),
                    SessionProfile = sessionProfile,
                    PlaybookPolicy = playbookPolicy,
                };

                var outcome = await pipeline.TranscodeAsync(currentUrl, backendPolicy, options, cancellationToken)
                    .ConfigureAwait(false);
                if (!outcome.Ok)
                {
                    failed++;
                    var code = FailureCodeStrings.Normalize(outcome.FailureCode ?? "extraction_failed");
                    if (succeeded == 0)
                    {
                        return CrawlOutcome.Fail(seed, code, outcome.Message ?? code);
                    }

                    stoppedAt = new CrawlStoppedAt(pageIndex, currentUrl, code);
                    nextUrl = currentUrl;
                    break;
                }

                succeeded++;
                pages.Add(new CrawlPageResult(
                    currentUrl,
                    true,
                    Title: null,
                    outcome.Markdown,
                    null,
                    outcome.Backend,
                    outcome.TokensEstimated ?? TokenEstimator.Estimate(outcome.Markdown ?? string.Empty),
                    outcome.LatencyMs));

                nextUrl = outcome.Pagination?.NextUrl;
                currentUrl = nextUrl;
            }
        }

        if (output == "records")
        {
            if (filterSet is not null && !filterSet.ValidateFields(knownFields, out var fieldError))
            {
                return CrawlOutcome.Fail(seed, "invalid_arguments", fieldError ?? "Unknown filter field.");
            }

            var uniqueBeforeFilters = dedupedRecords.Count;
            List<JsonElement> finalRecords;
            var filteredOut = 0;
            if (filterSet is not null)
            {
                finalRecords = new List<JsonElement>(dedupedRecords.Count);
                foreach (var rec in dedupedRecords)
                {
                    if (filterSet.Matches(rec))
                    {
                        finalRecords.Add(rec);
                    }
                    else
                    {
                        filteredOut++;
                    }
                }
            }
            else
            {
                finalRecords = dedupedRecords;
            }

            var complete = stoppedAt is null
                && string.IsNullOrWhiteSpace(nextUrl)
                && (!declaredTotal.HasValue || uniqueBeforeFilters == declaredTotal.Value);

            string? nextResume = string.IsNullOrWhiteSpace(nextUrl)
                ? null
                : EncodeResume(new CrawlResumeState(
                    ResumeVersionPagination,
                    seed,
                    [],
                    Mode: "pagination",
                    NextUrl: nextUrl,
                    SeenKeys: [.. seenKeyHashes.Take(MaxSeenKeysCap)]));

            return new CrawlOutcome(
                Ok: true,
                SeedUrl: seed,
                Pages: [],
                Requested: requested,
                Succeeded: succeeded,
                Failed: failed,
                ResumeToken: nextResume,
                Remaining: string.IsNullOrWhiteSpace(nextUrl) ? 0 : 1,
                Complete: complete,
                StoppedAt: stoppedAt,
                Records: [.. finalRecords],
                RecordCount: finalRecords.Count,
                RecordKey: recordKey,
                RecordsDeduped: recordsDeduped,
                RecordsFilteredOut: filterSet is not null ? filteredOut : null,
                RecordSchema: recordSchema,
                DeclaredTotal: declaredTotal,
                Empty: siteEmptyMatched && uniqueBeforeFilters == 0 ? true : null,
                Warnings: warnings.Count > 0 ? [.. warnings] : null);
        }

        var pagesComplete = stoppedAt is null && string.IsNullOrWhiteSpace(nextUrl);
        string? pageResume = string.IsNullOrWhiteSpace(nextUrl)
            ? null
            : EncodeResume(new CrawlResumeState(
                ResumeVersionPagination,
                seed,
                [],
                Mode: "pagination",
                NextUrl: nextUrl));

        string? pageJsonl = null;
        if (includeJsonl)
        {
            var sb = new StringBuilder();
            foreach (var page in pages)
            {
                sb.AppendLine(JsonSerializer.Serialize(page, CrawlJsonContext.Default.CrawlPageResult));
            }

            pageJsonl = sb.ToString();
        }

        return new CrawlOutcome(
            Ok: true,
            SeedUrl: seed,
            Pages: pages,
            Requested: requested,
            Succeeded: succeeded,
            Failed: failed,
            ResumeToken: pageResume,
            Remaining: string.IsNullOrWhiteSpace(nextUrl) ? 0 : 1,
            Jsonl: pageJsonl,
            Complete: pagesComplete,
            StoppedAt: stoppedAt);
    }

    private static string HashKeyPrefix(string key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        return Convert.ToHexString(bytes.AsSpan(0, 8));
    }

    private async Task<List<string>> BuildQueueAsync(
        string seed,
        int maxLinks,
        string mapSource,
        string? sessionProfile,
        string? focusQuery,
        CancellationToken cancellationToken)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { seed };
        var queue = new List<string> { seed };

        var sources = string.Equals(mapSource, "homepage", StringComparison.OrdinalIgnoreCase)
            ? new[] { "homepage" }
            : new[] { "sitemap", "homepage" };

        var discovered = new List<MappedLink>();
        var focused = !string.IsNullOrWhiteSpace(focusQuery);
        foreach (var source in sources)
        {
            var map = await mapService.MapAsync(
                seed,
                maxLinks: maxLinks,
                sameDomainOnly: true,
                source: source,
                focusQuery: focusQuery,
                sessionProfile: sessionProfile,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!map.Ok || map.Links.Count == 0)
            {
                continue;
            }

            discovered.AddRange(map.Links);

            // A focused crawl always merges the seed page with the sitemap. An old sitemap
            // prefix can look like a strong hit and hide newer homepage links.
            if (focused && string.Equals(source, "sitemap", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (discovered.Count > 0)
            {
                break;
            }
        }

        IEnumerable<MappedLink> ordered = discovered;
        var expandedOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expandedPreferredFromHits = new List<MappedLink>();
        if (focused && discovered.Count > 0)
        {
            var scored = MapLinkRanker.RankScored(discovered, focusQuery!);
            if (MapLinkRanker.HasStrongHit(scored))
            {
                var beforeExpand = new HashSet<string>(
                    discovered.Select(link => link.Url),
                    StringComparer.OrdinalIgnoreCase);
                var strongHits = scored
                    .Where(entry => entry.Score >= MapLinkRanker.StrongHitThreshold)
                    .Select(entry => entry.Link)
                    .ToList();
                var pathHits = strongHits
                    .Where(link => PathContainsFocusTerm(link.Url, focusQuery!))
                    .ToList();
                var hits = (pathHits.Count > 0 ? pathHits : strongHits)
                    .Take(MapService.MaxSecondLevelHubs)
                    .ToList();
                var extra = await mapService.ExpandStrongHitLinksAsync(
                    hits,
                    sameDomainOnly: true,
                    filterNonsense: true,
                    sessionProfile: sessionProfile,
                    cancellationToken: cancellationToken,
                    focusQuery: focusQuery).ConfigureAwait(false);
                foreach (var link in extra)
                {
                    if (!beforeExpand.Add(link.Url))
                    {
                        continue;
                    }

                    discovered.Add(link);
                    expandedOnly.Add(link.Url);
                    // Keep the hit-page rank. Re-ranking the merged pool buries a related
                    // page whose path does not repeat the focus term.
                    if (SharesSeedPath(seed, link.Url))
                    {
                        expandedPreferredFromHits.Add(link);
                    }
                }
            }

            ordered = MapLinkRanker.Rank(discovered, focusQuery, Math.Max(discovered.Count, 1));
        }

        var strongPreferred = new List<MappedLink>();
        var expandedPreferred = expandedPreferredFromHits;
        var preferred = new List<MappedLink>();
        var rest = new List<MappedLink>();
        var scoreByUrl = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        if (focused && discovered.Count > 0)
        {
            foreach (var entry in MapLinkRanker.RankScored(discovered, focusQuery!))
            {
                scoreByUrl.TryAdd(entry.Link.Url, entry.Score);
            }
        }
        foreach (var link in ordered)
        {
            if (!SharesSeedPath(seed, link.Url))
            {
                if (!expandedOnly.Contains(link.Url))
                {
                    rest.Add(link);
                }

                continue;
            }

            if (expandedOnly.Contains(link.Url))
            {
                continue;
            }

            if (scoreByUrl.TryGetValue(link.Url, out var score)
                     && score >= MapLinkRanker.StrongHitThreshold
                     && PathContainsFocusTerm(link.Url, focusQuery!))
            {
                strongPreferred.Add(link);
            }
            else
            {
                preferred.Add(link);
            }
        }

        // Strong seed-path hits first, then pages found only by reading those hits.
        preferred.InsertRange(0, expandedPreferred);
        preferred.InsertRange(0, strongPreferred);

        foreach (var link in preferred.Count > 0 ? preferred.Concat(rest) : rest)
        {
            if (string.IsNullOrWhiteSpace(link.Url) || !seen.Add(link.Url))
            {
                continue;
            }

            queue.Add(link.Url);
            if (queue.Count >= maxLinks + 1)
            {
                return queue;
            }
        }

        return queue;
    }

    internal static bool PathContainsFocusTerm(string url, string focusQuery)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(focusQuery))
        {
            return false;
        }

        var path = uri.AbsolutePath;
        return FocusQueryDecomposition.Decompose(focusQuery).AllTerms
            .Where(term => term.Length >= 3)
            .Any(term => path.Contains(term, StringComparison.OrdinalIgnoreCase));
    }

    internal static bool SharesSeedPath(string seed, string candidate)
    {
        if (!Uri.TryCreate(seed, UriKind.Absolute, out var seedUri)
            || !Uri.TryCreate(candidate, UriKind.Absolute, out var candidateUri))
        {
            return false;
        }

        var seedPath = seedUri.AbsolutePath.TrimEnd('/');
        if (seedPath.Length == 0)
        {
            return true;
        }

        var candidatePath = candidateUri.AbsolutePath.TrimEnd('/');
        return candidatePath.Equals(seedPath, StringComparison.OrdinalIgnoreCase)
            || candidatePath.StartsWith(seedPath + "/", StringComparison.OrdinalIgnoreCase);
    }

    internal static string EncodeResume(CrawlResumeState state)
    {
        var json = JsonSerializer.Serialize(state, CrawlJsonContext.Default.CrawlResumeState);
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
    }

    internal static bool TryDecodeResume(string token, out CrawlResumeState state, out string? error)
    {
        state = null!;
        error = null;
        try
        {
            var json = Encoding.UTF8.GetString(Convert.FromBase64String(token.Trim()));
            var parsed = JsonSerializer.Deserialize(json, CrawlJsonContext.Default.CrawlResumeState);
            if (parsed is null
                || parsed.Version is not (ResumeVersionLinks or ResumeVersionPagination)
                || string.IsNullOrWhiteSpace(parsed.Seed))
            {
                error = "resume_token is malformed or unsupported version.";
                return false;
            }

            state = parsed with { Queue = parsed.Queue ?? [] };
            return true;
        }
        catch (Exception)
        {
            error = "resume_token must be a base64 CrawlResumeState payload from a prior crawl.";
            return false;
        }
    }
}
