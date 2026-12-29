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
        var fetched = await TranscodeBatchAsync(
            batch,
            backendPolicy,
            focusQuery,
            fitMarkdown,
            perUrlMaxTokens,
            sessionProfile,
            playbookPolicy,
            cancellationToken).ConfigureAwait(false);
        var succeeded = fetched.Count(item => item.Page.Ok);
        var failed = fetched.Length - succeeded;
        var pages = DropDuplicates(fetched, out var duplicates);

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
            Jsonl: jsonl,
            Duplicates: duplicates.Count > 0 ? [.. duplicates] : null);
    }

    /// <summary>Keeps the earliest copy of each document in queue order.</summary>
    internal static List<CrawlPageResult> DropDuplicates(
        IReadOnlyList<(CrawlPageResult Page, CrawlPageIdentity? Identity)> fetched,
        out List<CrawlDuplicate> duplicates)
    {
        duplicates = [];
        var pages = new List<CrawlPageResult>(fetched.Count);
        var kept = new List<(int Index, CrawlPageIdentity Identity)>();
        foreach (var (page, identity) in fetched)
        {
            if (identity is null)
            {
                pages.Add(page);
                continue;
            }

            var match = kept.FindIndex(entry => entry.Identity.Duplicates(identity));
            if (match < 0)
            {
                kept.Add((pages.Count, identity));
                pages.Add(page);
                continue;
            }

            var index = kept[match].Index;
            duplicates.Add(new CrawlDuplicate(page.Url, pages[index].Url));
            if (pages[index].Title is null && page.Title is not null)
            {
                pages[index] = pages[index] with { Title = page.Title };
            }
        }

        // Extraction can reduce every heading to the site name. The HTML <title> still tells
        // those pages apart.
        foreach (var group in kept.Where(entry => entry.Identity.Title is not null)
                     .GroupBy(entry => entry.Identity.Title!, StringComparer.OrdinalIgnoreCase))
        {
            var members = group.ToList();
            if (members.Count < 3
                || members.Any(entry => entry.Identity.DocumentTitle is null)
                || members.Select(entry => entry.Identity.DocumentTitle).Distinct(StringComparer.OrdinalIgnoreCase).Count() * 2 <= members.Count)
            {
                continue;
            }

            foreach (var (index, identity) in members)
            {
                pages[index] = pages[index] with { Title = identity.DocumentTitle };
            }
        }

        return pages;
    }

    private async Task<(CrawlPageResult Page, CrawlPageIdentity? Identity)[]> TranscodeBatchAsync(
        IReadOnlyList<string> batch,
        OccamBackendPolicy backendPolicy,
        string? focusQuery,
        bool fitMarkdown,
        int? perUrlMaxTokens,
        string? sessionProfile,
        string playbookPolicy,
        CancellationToken cancellationToken)
    {
        var options = new OccamTranscodeOptions
        {
            MaxTokens = perUrlMaxTokens,
            FitMarkdown = fitMarkdown,
            DisableFocusFallback = true,
            KeepSourceMarkdown = true,
            FocusQuery = string.IsNullOrWhiteSpace(focusQuery) ? null : focusQuery.Trim(),
            SessionProfile = sessionProfile,
            PlaybookPolicy = playbookPolicy,
        };
        var maxParallel = CrawlParallelism.ResolveMaxParallel(backendPolicy, batch.Count);
        var pages = new (CrawlPageResult Page, CrawlPageIdentity? Identity)[batch.Count];
        if (maxParallel <= 1)
        {
            for (var i = 0; i < batch.Count; i++)
            {
                pages[i] = await TranscodePageAsync(batch[i], backendPolicy, options, cancellationToken)
                    .ConfigureAwait(false);
            }

            return pages;
        }

        using var gate = new SemaphoreSlim(maxParallel, maxParallel);
        var tasks = new Task[batch.Count];
        for (var i = 0; i < batch.Count; i++)
        {
            var index = i;
            tasks[i] = Task.Run(async () =>
            {
                await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    pages[index] = await TranscodePageAsync(
                        batch[index], backendPolicy, options, cancellationToken).ConfigureAwait(false);
                }
                finally
                {
                    gate.Release();
                }
            }, cancellationToken);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return pages;
    }

    private async Task<(CrawlPageResult Page, CrawlPageIdentity? Identity)> TranscodePageAsync(
        string url,
        OccamBackendPolicy backendPolicy,
        OccamTranscodeOptions options,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var outcome = await pipeline.TranscodeAsync(url, backendPolicy, options, cancellationToken)
            .ConfigureAwait(false);
        if (outcome.Ok)
        {
            var identity = CrawlPageIdentity.From(
                outcome.FinalUrl ?? url, outcome.SourceMarkdown ?? outcome.Markdown, outcome.DocumentTitle);
            var page = new CrawlPageResult(
                url,
                true,
                identity.Title,
                outcome.Markdown,
                null,
                outcome.Backend,
                outcome.TokensEstimated ?? TokenEstimator.Estimate(outcome.Markdown ?? string.Empty),
                outcome.LatencyMs);
            return (page, identity);
        }

        return (new CrawlPageResult(
            url,
            false,
            null,
            null,
            FailureCodeStrings.Normalize(outcome.FailureCode ?? "extraction_failed"),
            outcome.Backend,
            0,
            outcome.LatencyMs), null);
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
                    DisableFocusFallback = true,
                    KeepSourceMarkdown = true,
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
                    CrawlPageIdentity.TitleOf(outcome.SourceMarkdown ?? outcome.Markdown, outcome.DocumentTitle),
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
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { MapLinkMerge.CanonicalKey(seed) };
        var queue = new List<string> { seed };

        var sources = string.Equals(mapSource, "homepage", StringComparison.OrdinalIgnoreCase)
            ? new[] { "homepage" }
            : new[] { "sitemap", "homepage" };

        var sitemapLinks = new List<MappedLink>();
        var seedLinks = new List<MappedLink>();
        var focused = !string.IsNullOrWhiteSpace(focusQuery);
        // Keep a focused table of contents intact. A 20-link map window otherwise
        // drops later chapter pages such as slices after the ownership hits.
        var discoverLinks = focused
            ? Math.Min(MapService.MaxLinksCap, Math.Max(maxLinks, 48))
            : maxLinks;
        foreach (var source in sources)
        {
            var map = await mapService.MapAsync(
                seed,
                maxLinks: discoverLinks,
                sameDomainOnly: true,
                source: source,
                focusQuery: focusQuery,
                sessionProfile: sessionProfile,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!map.Ok || map.Links.Count == 0)
            {
                continue;
            }

            if (string.Equals(source, "homepage", StringComparison.OrdinalIgnoreCase))
            {
                seedLinks.AddRange(map.Links);
            }
            else
            {
                sitemapLinks.AddRange(map.Links);
            }

            // A focused crawl always merges the seed page with the sitemap. An old sitemap
            // prefix can look like a strong hit and hide newer homepage links.
            if (focused && string.Equals(source, "sitemap", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (sitemapLinks.Count > 0 || seedLinks.Count > 0)
            {
                break;
            }
        }

        var sitemapKeys = sitemapLinks
            .Select(link => MapLinkMerge.CanonicalKey(link.Url))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var seedKeys = seedLinks
            .Select(link => MapLinkMerge.CanonicalKey(link.Url))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var dualKeys = sitemapKeys.Intersect(seedKeys, StringComparer.OrdinalIgnoreCase)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var discovered = MapLinkMerge.Deduplicate([.. sitemapLinks, .. seedLinks], laterWinsMetadata: true);

        var expandedOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expandedPreferredFromHits = new List<MappedLink>();
        if (focused && discovered.Count > 0)
        {
            var scored = MapLinkRanker.RankScored(discovered, focusQuery!);
            var focusMatches = discovered
                .Where(link => LinkMatchesFocus(link, focusQuery!))
                .ToList();
            if (MapLinkRanker.HasStrongHit(scored) || focusMatches.Count > 0
                || discovered.Any(link => IsIndexOrContentsHub(link)))
            {
                var beforeExpand = discovered
                    .Select(link => MapLinkMerge.CanonicalKey(link.Url))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var strongHits = scored
                    .Where(entry => entry.Score >= MapLinkRanker.StrongHitThreshold)
                    .Select(entry => entry.Link)
                    .ToList();
                var hits = SelectCrawlExpandHubs(
                    focusMatches,
                    strongHits,
                    discovered,
                    seed,
                    MapService.MaxSecondLevelHubs);
                if (hits.Count == 0)
                {
                    hits = MapService.SelectExpansionHubs(
                        discovered,
                        focusQuery!,
                        MapService.MaxSecondLevelHubs).ToList();
                }
                var extra = await mapService.ExpandStrongHitLinksAsync(
                    hits,
                    sameDomainOnly: true,
                    filterNonsense: true,
                    sessionProfile: sessionProfile,
                    cancellationToken: cancellationToken,
                    focusQuery: focusQuery).ConfigureAwait(false);

                AppendExpandedLinks(
                    extra,
                    seed,
                    beforeExpand,
                    discovered,
                    expandedOnly,
                    expandedPreferredFromHits);

                // A related page such as urllib.request can itself link the next
                // known page. Read one more hop from the first expanded seed-path pages.
                var secondPool = expandedPreferredFromHits
                    .Concat(discovered.Where(link =>
                        SharesSeedPath(seed, link.Url)
                        && MapService.ModuleStem(link.Path) is not null
                        && hits.All(hit => MapLinkMerge.CanonicalKey(hit.Url) != MapLinkMerge.CanonicalKey(link.Url))))
                    .GroupBy(link => MapLinkMerge.CanonicalKey(link.Url), StringComparer.OrdinalIgnoreCase)
                    .Select(group => group.First())
                    .ToList();
                var secondHits = SelectSecondHopHubs(
                    secondPool,
                    discovered,
                    focusQuery!,
                    MapService.MaxSecondLevelHubs);
                if (secondHits.Count > 0)
                {
                    var extra2 = await mapService.ExpandStrongHitLinksAsync(
                        secondHits,
                        sameDomainOnly: true,
                        filterNonsense: true,
                        sessionProfile: sessionProfile,
                        cancellationToken: cancellationToken,
                        focusQuery: focusQuery).ConfigureAwait(false);

                    var beforeSecond = expandedPreferredFromHits.Count;
                    AppendExpandedLinks(
                        extra2,
                        seed,
                        beforeExpand,
                        discovered,
                        expandedOnly,
                        expandedPreferredFromHits);
                    // Keep second-hop module pages next to the related page they came from.
                    // Appending them after the whole first hop buried urllib.parse/error.
                    if (expandedPreferredFromHits.Count > beforeSecond)
                    {
                        var added = expandedPreferredFromHits.Skip(beforeSecond).ToList();
                        expandedPreferredFromHits.RemoveRange(beforeSecond, added.Count);
                        var insertAt = Math.Min(secondHits.Count, expandedPreferredFromHits.Count);
                        expandedPreferredFromHits.InsertRange(insertAt, added);
                    }
                }
            }
        }

        IReadOnlyList<MappedLink> ordered = discovered;
        if (focused && discovered.Count > 0)
        {
            var ranked = MapLinkRanker.Rank(discovered, focusQuery, Math.Max(discovered.Count, 1));
            ordered = MapService.OrderFocusedLinks(ranked, focusQuery!, seedKeys, dualKeys);
        }

        var focusAndSeed = new List<MappedLink>();
        var backfill = new List<MappedLink>();
        foreach (var link in ordered)
        {
            var key = MapLinkMerge.CanonicalKey(link.Url);
            if (expandedOnly.Contains(key))
            {
                continue;
            }

            if (focused
                && (LinkMatchesFocus(link, focusQuery!)
                    || (seedKeys.Contains(key) && MapLinkMerge.HasSeedText(link))))
            {
                focusAndSeed.Add(link);
            }
            else
            {
                backfill.Add(link);
            }
        }

        // Direct focus matches first, then related pages found by reading those hits,
        // then other titled seed links, then unmatched sitemap backfill.
        // A section seed keeps that path ahead of off-path query matches.
        var focusHits = focusAndSeed
            .Where(link => LinkMatchesFocus(link, focusQuery ?? string.Empty))
            .ToList();
        var seedRest = focusAndSeed
            .Where(link => !LinkMatchesFocus(link, focusQuery ?? string.Empty))
            .ToList();
        var chapterSiblings = SelectChapterSiblings(discovered, focusHits);
        // When the query already has path or title hits, do not spend the page
        // window on unmatched TOC or sitemap filler. Chapter siblings and pages
        // reached from those hits still stay, so a slices page can follow ownership.
        if (focused && focusHits.Count > 0)
        {
            seedRest = [];
            backfill = [];
            if (HasBoundedSeedPath(seed)
                && focusHits.Any(link => SharesSeedPath(seed, link.Url)))
            {
                focusHits = focusHits.Where(link => SharesSeedPath(seed, link.Url)).ToList();
                chapterSiblings = chapterSiblings.Where(link => SharesSeedPath(seed, link.Url)).ToList();
                expandedPreferredFromHits = expandedPreferredFromHits
                    .Where(link => SharesSeedPath(seed, link.Url))
                    .ToList();
            }
        }

        // When the seed is a docs section, keep that path ahead of same-domain
        // pages whose URL merely repeats the query, such as Cache API for "cache".
        var candidates = OrderFocusedCrawlCandidates(
            focusHits,
            chapterSiblings,
            expandedPreferredFromHits,
            seedRest,
            backfill,
            seed);

        foreach (var link in candidates)
        {
            var key = MapLinkMerge.CanonicalKey(link.Url);
            if (string.IsNullOrWhiteSpace(link.Url) || !seen.Add(key))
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

    private static void AppendExpandedLinks(
        IReadOnlyList<MappedLink> extra,
        string seed,
        HashSet<string> beforeExpand,
        List<MappedLink> discovered,
        HashSet<string> expandedOnly,
        List<MappedLink> expandedPreferredFromHits)
    {
        foreach (var link in extra)
        {
            var key = MapLinkMerge.CanonicalKey(link.Url);
            if (!beforeExpand.Add(key))
            {
                continue;
            }

            discovered.Add(link);
            expandedOnly.Add(key);
            // Keep the hit-page rank. Re-ranking the merged pool buries a related
            // page whose path does not repeat the focus term.
            if (SharesSeedPath(seed, link.Url))
            {
                expandedPreferredFromHits.Add(link);
            }
        }
    }

    internal static bool PathContainsFocusTerm(string url, string focusQuery)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || string.IsNullOrWhiteSpace(focusQuery))
        {
            return false;
        }

        var terms = FocusQueryDecomposition.Decompose(focusQuery).AllTerms
            .Where(term => term.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return SitemapDiscovery.PathMatchesFocus(uri.AbsolutePath, terms);
    }

    internal static bool LinkMatchesFocus(MappedLink link, string focusQuery) =>
        SitemapDiscovery.LinkMatchesFocus(link, focusQuery)
        || PathContainsFocusTerm(link.Url, focusQuery);

    /// <summary>
    /// Prefer seed-path focus hits when expanding outbound links.
    /// A same-domain cache query otherwise expands Cache API pages and misses
    /// the HTTP caching guide under the seed path.
    /// </summary>
    internal static List<MappedLink> SelectCrawlExpandHubs(
        IReadOnlyList<MappedLink> pathHits,
        IReadOnlyList<MappedLink> strongHits,
        IReadOnlyList<MappedLink> discovered,
        string seed,
        int maxHubs)
    {
        maxHubs = Math.Max(1, maxHubs);
        var seedPathHits = pathHits.Where(link => SharesSeedPath(seed, link.Url)).ToList();
        IReadOnlyList<MappedLink> primary = seedPathHits.Count > 0
            ? seedPathHits
            : pathHits.Count > 0 ? pathHits : strongHits;
        var selected = new List<MappedLink>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(MappedLink link)
        {
            var key = MapLinkMerge.CanonicalKey(link.Url);
            if (selected.Count >= maxHubs || string.IsNullOrWhiteSpace(link.Url) || !seen.Add(key))
            {
                return;
            }

            selected.Add(link);
        }

        foreach (var hit in primary)
        {
            Add(hit);
        }

        foreach (var hit in pathHits)
        {
            Add(hit);
        }

        foreach (var link in discovered
                     .Where(IsIndexOrContentsHub)
                     .OrderBy(link => link.Path, StringComparer.OrdinalIgnoreCase))
        {
            Add(link);
        }

        foreach (var hit in strongHits)
        {
            Add(hit);
        }

        return selected;
    }

    internal static bool IsIndexOrContentsHub(MappedLink link)
    {
        var path = (link.Path ?? string.Empty).ToLowerInvariant();
        return path.Contains("index", StringComparison.Ordinal)
            || path.EndsWith("/print.html", StringComparison.Ordinal)
            || path.EndsWith("/toc.html", StringComparison.Ordinal)
            || path.EndsWith("/contents.html", StringComparison.Ordinal)
            || (link.Title?.Contains("browse all", StringComparison.OrdinalIgnoreCase) ?? false);
    }

    internal static string? ChapterKey(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var name = path.Replace('\\', '/');
        var slash = name.LastIndexOf('/');
        if (slash >= 0)
        {
            name = name[(slash + 1)..];
        }

        if (name.Length < 3
            || (name[0] != 'c' && name[0] != 'C')
            || (name[1] != 'h' && name[1] != 'H')
            || !char.IsDigit(name[2]))
        {
            return null;
        }

        var end = 2;
        while (end < name.Length && char.IsDigit(name[end]))
        {
            end++;
        }

        return name[..end].ToLowerInvariant();
    }

    internal static List<MappedLink> SelectChapterSiblings(
        IReadOnlyList<MappedLink> discovered,
        IReadOnlyList<MappedLink> focusHits)
    {
        var chapters = focusHits
            .Select(hit => ChapterKey(hit.Path))
            .Where(key => key is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (chapters.Count == 0)
        {
            return [];
        }

        return discovered
            .Where(link => ChapterKey(link.Path) is { } key && chapters.Contains(key))
            .ToList();
    }

    /// <summary>
    /// Second hop prefers a related module page such as urllib.request over the
    /// first unrelated outbound links of the original hit.
    /// </summary>
    internal static List<MappedLink> SelectSecondHopHubs(
        IReadOnlyList<MappedLink> expanded,
        IReadOnlyList<MappedLink> discovered,
        string focusQuery,
        int maxHubs)
    {
        maxHubs = Math.Max(1, maxHubs);
        var stemCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in discovered.Concat(expanded))
        {
            var stem = MapService.ModuleStem(link.Path);
            if (stem is null)
            {
                continue;
            }

            stemCounts[stem] = stemCounts.TryGetValue(stem, out var count) ? count + 1 : 1;
        }

        return expanded
            .Select((link, index) => (link, index))
            .OrderByDescending(item => LinkMatchesFocus(item.link, focusQuery))
            .ThenByDescending(item =>
            {
                var stem = MapService.ModuleStem(item.link.Path);
                return stem is not null
                       && stemCounts.TryGetValue(stem, out var count)
                       && count >= 2;
            })
            .ThenBy(item => item.index)
            .Select(item => item.link)
            .Take(maxHubs)
            .ToList();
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

    internal static bool HasBoundedSeedPath(string seed) =>
        Uri.TryCreate(seed, UriKind.Absolute, out var uri)
        && uri.AbsolutePath.TrimEnd('/').Length > 0;

    /// <summary>
    /// Focused crawl queue: seed-path pages first when the seed is a section,
    /// then same-domain matches outside that path.
    /// </summary>
    internal static List<MappedLink> OrderFocusedCrawlCandidates(
        IReadOnlyList<MappedLink> focusHits,
        IReadOnlyList<MappedLink> chapterSiblings,
        IReadOnlyList<MappedLink> expandedPreferredFromHits,
        IReadOnlyList<MappedLink> seedRest,
        IReadOnlyList<MappedLink> backfill,
        string seed)
    {
        if (!HasBoundedSeedPath(seed))
        {
            return
            [
                .. focusHits,
                .. chapterSiblings,
                .. expandedPreferredFromHits,
                .. seedRest,
                .. backfill,
            ];
        }

        return
        [
            .. focusHits.Where(link => SharesSeedPath(seed, link.Url)),
            .. chapterSiblings.Where(link => SharesSeedPath(seed, link.Url)),
            .. expandedPreferredFromHits,
            .. seedRest.Where(link => SharesSeedPath(seed, link.Url)),
            .. backfill.Where(link => SharesSeedPath(seed, link.Url)),
            .. focusHits.Where(link => !SharesSeedPath(seed, link.Url)),
            .. chapterSiblings.Where(link => !SharesSeedPath(seed, link.Url)),
            .. seedRest.Where(link => !SharesSeedPath(seed, link.Url)),
            .. backfill.Where(link => !SharesSeedPath(seed, link.Url)),
        ];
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
