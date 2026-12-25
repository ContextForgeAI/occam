using OccamMcp.Core.Compile;
using OccamMcp.Core.Handles;
using OccamMcp.Core.Probe;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Session;

namespace OccamMcp.Core.Services;

public sealed class MapService(HttpProbeFetcher fetcher, SourceHandleStore sourceHandles)
{
    public const int MaxLinksCap = 64;
    public const int DefaultMaxLinks = 32;
    public const int DefaultTimeoutMs = 15_000;
    public const int MinTimeoutMs = 3_000;
    public const int MaxTimeoutMs = 30_000;
    public const int MaxSecondLevelHubs = 3;
    internal const int MaxExpandedLinksPerHit = 16;

    public async Task<MapAnalysis> MapAsync(
        string url,
        int maxLinks = DefaultMaxLinks,
        bool sameDomainOnly = true,
        int timeoutMs = DefaultTimeoutMs,
        string source = "homepage",
        bool filterNonsense = true,
        string? focusQuery = null,
        string? sessionProfile = null,
        CancellationToken cancellationToken = default)
    {
        if (!sourceHandles.TryBind(url, out var boundUrl, out var bindCode, out var bindMessage))
        {
            return MapAnalysis.Failed(url, null, bindCode!, 0, message: bindMessage);
        }

        url = boundUrl;
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            return MapAnalysis.Failed(url, null, "invalid_url", 0);
        }

        var preflight = FetchPreflight.Prepare(url, sessionProfile);
        if (!preflight.Ok)
        {
            return MapAnalysis.Failed(url, null, preflight.FailureCode!, 0);
        }

        using (preflight.HeadersScope)
        {
            return await MapCoreAsync(
                url,
                maxLinks,
                sameDomainOnly,
                timeoutMs,
                source,
                filterNonsense,
                focusQuery,
                preflight.MergedHeaders,
                cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task<MapAnalysis> MapCoreAsync(
        string url,
        int maxLinks,
        bool sameDomainOnly,
        int timeoutMs,
        string source,
        bool filterNonsense,
        string? focusQuery,
        IReadOnlyDictionary<string, string>? requestHeaders,
        CancellationToken cancellationToken)
    {
        if (ContentFormatDetector.IsPdfUrl(url))
        {
            return MapAnalysis.Failed(url, null, "unsupported_content_type", 0);
        }

        var normalizedSource = NormalizeSource(source);
        if (normalizedSource == "invalid_source")
        {
            return MapAnalysis.Failed(url, null, "invalid_arguments", 0);
        }

        maxLinks = Math.Clamp(maxLinks, 1, MaxLinksCap);
        timeoutMs = Math.Clamp(timeoutMs, MinTimeoutMs, MaxTimeoutMs);

        var latencyMs = 0;
        var statusCode = 0;
        string? contentType = null;
        string? finalUrl = null;
        var links = new List<MappedLink>();
        var filtered = 0;
        var partial = false;
        var expanded = false;

        // When focusing, over-fetch candidates so ranking has a real pool (not just first N in DOM order).
        var extractCap = string.IsNullOrWhiteSpace(focusQuery)
            ? Math.Max(maxLinks * 2, maxLinks)
            : Math.Min(200, Math.Max(maxLinks * 8, 64));

        if (normalizedSource == "homepage")
        {
            var fetch = await fetcher.FetchAsync(
                url,
                timeoutMs,
                maxBytes: 512 * 1024,
                requestHeaders: requestHeaders,
                cancellationToken: cancellationToken).ConfigureAwait(false);
            latencyMs += fetch.LatencyMs;
            statusCode = fetch.StatusCode;
            contentType = fetch.ContentType;
            finalUrl = fetch.FinalUrl ?? url;

            if (fetch.FailureCode is not null && fetch.HtmlSample is null)
            {
                var code = fetch.FailureCode switch
                {
                    "timeout" => "timeout",
                    "unsupported_content_type" => "unsupported_content_type",
                    _ when fetch.FailureCode.StartsWith("http_", StringComparison.Ordinal) => fetch.FailureCode,
                    _ => "extraction_failed",
                };
                return MapAnalysis.Failed(url, finalUrl, code, latencyMs, statusCode);
            }

            links.AddRange(HtmlLinkExtractor.Extract(
                fetch.HtmlSample ?? string.Empty,
                finalUrl,
                extractCap,
                sameDomainOnly));
            links.AddRange(HtmlLinkExtractor.ExtractFrameSources(
                fetch.HtmlSample ?? string.Empty,
                finalUrl,
                sameDomainOnly));
            links.AddRange(ExtractPrimaryEnrichment(
                fetch.HtmlSample ?? string.Empty,
                finalUrl,
                focusQuery,
                sameDomainOnly));
        }

        if (normalizedSource is "sitemap" or "robots")
        {
            var discoverCap = extractCap;
            if (filterNonsense)
            {
                discoverCap = Math.Max(discoverCap, 48);
            }

            var discovery = await SitemapDiscovery.DiscoverAsync(
                fetcher,
                finalUrl ?? url,
                discoverCap,
                sameDomainOnly,
                timeoutMs,
                robotsOnly: normalizedSource == "robots",
                requestHeaders: requestHeaders,
                cancellationToken: cancellationToken,
                focusQuery: focusQuery).ConfigureAwait(false);
            latencyMs += discovery.LatencyMs;
            links.AddRange(discovery.Links);
            if (links.Count == 0)
            {
                var code = discovery.TimedOut ? "timeout" : "sitemap_not_found";
                return MapAnalysis.Failed(url, finalUrl, code, latencyMs, statusCode);
            }

            partial = discovery.TimedOut;
        }

        var deduped = MapLinkMerge.Deduplicate(links);
        if (filterNonsense)
        {
            var kept = new List<MappedLink>();
            foreach (var link in deduped)
            {
                if (MapLinkFilter.IsNonsense(link.Url, link.Path, link.Title))
                {
                    filtered++;
                    continue;
                }

                kept.Add(link);
            }

            deduped = kept;
        }

        if (!string.IsNullOrWhiteSpace(focusQuery))
        {
            var scored = MapLinkRanker.RankScored(deduped, focusQuery);

            // Expand hub pages when the seed links themselves do not name the query.
            // Context-only scores can look strong and would otherwise skip /std-index/.
            var seedNamesFocus = deduped.Any(link => SitemapDiscovery.LinkMatchesFocus(link, focusQuery));
            if (normalizedSource == "homepage"
                && !seedNamesFocus
                && latencyMs < timeoutMs)
            {
                var remainingMs = Math.Max(1_500, timeoutMs - latencyMs);
                var (extra, expandLatency) = await ExpandSecondLevelAsync(
                    scored,
                    focusQuery,
                    sameDomainOnly,
                    filterNonsense,
                    remainingMs,
                    requestHeaders,
                    cancellationToken).ConfigureAwait(false);
                latencyMs += expandLatency;
                if (extra.Count > 0)
                {
                    expanded = true;
                    deduped = MapLinkMerge.Deduplicate([.. deduped, .. extra], laterWinsMetadata: true);
                    if (filterNonsense)
                    {
                        deduped = deduped
                            .Where(l => !MapLinkFilter.IsNonsense(l.Url, l.Path, l.Title))
                            .ToList();
                    }

                    scored = MapLinkRanker.RankScored(deduped, focusQuery);
                }
            }

            var ranked = PreferSeedPath(scored.Select(s => s.Link).ToList(), finalUrl ?? url);
            deduped = OrderFocusedLinks(ranked, focusQuery, seedKeys: null).Take(maxLinks).ToList();
        }
        else if (deduped.Count > maxLinks)
        {
            deduped = deduped.Take(maxLinks).ToList();
        }

        if (deduped.Count == 0)
        {
            var emptyCode = normalizedSource == "homepage" ? "thin_extract" : "sitemap_not_found";
            return MapAnalysis.Failed(url, finalUrl ?? url, emptyCode, latencyMs, statusCode);
        }

        return new MapAnalysis
        {
            Ok = true,
            Url = url,
            FinalUrl = finalUrl ?? url,
            Links = deduped,
            LinkCount = deduped.Count,
            LatencyMs = latencyMs,
            StatusCode = statusCode,
            ContentType = contentType,
            Source = normalizedSource,
            FilteredCount = filtered,
            FocusQuery = string.IsNullOrWhiteSpace(focusQuery) ? null : focusQuery.Trim(),
            Partial = partial,
            Expanded = expanded,
        };
    }

    /// <summary>
    /// Fetch a few hub pages (library/docs/index) when the seed page lacks strong focus matches,
    /// then merge their links into the candidate pool.
    /// </summary>
    private async Task<(List<MappedLink> Links, int LatencyMs)> ExpandSecondLevelAsync(
        IReadOnlyList<(MappedLink Link, double Score)> scored,
        string focusQuery,
        bool sameDomainOnly,
        bool filterNonsense,
        int budgetMs,
        IReadOnlyDictionary<string, string>? requestHeaders,
        CancellationToken cancellationToken)
    {
        var hubs = SelectExpansionHubs(scored.Select(s => s.Link).ToList(), focusQuery, MaxSecondLevelHubs);
        if (hubs.Count == 0)
        {
            return ([], 0);
        }

        var perHubTimeout = Math.Clamp(budgetMs / hubs.Count, 1_500, 8_000);
        var extra = new List<MappedLink>();
        var latency = 0;

        var fetchedHubs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var hub in hubs)
        {
            latency += await AppendHubLinksAsync(
                hub.Url,
                perHubTimeout,
                focusQuery,
                sameDomainOnly,
                filterNonsense,
                requestHeaders,
                fetchedHubs,
                extra,
                cancellationToken).ConfigureAwait(false);
        }

        return (extra, latency);
    }

    private async Task<int> AppendHubLinksAsync(
        string hubUrl,
        int timeoutMs,
        string focusQuery,
        bool sameDomainOnly,
        bool filterNonsense,
        IReadOnlyDictionary<string, string>? requestHeaders,
        HashSet<string> fetchedHubs,
        List<MappedLink> extra,
        CancellationToken cancellationToken)
    {
        if (!fetchedHubs.Add(hubUrl))
        {
            return 0;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var fetch = await fetcher.FetchAsync(
            hubUrl,
            timeoutMs,
            maxBytes: 512 * 1024,
            requestHeaders: requestHeaders,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(fetch.HtmlSample))
        {
            return fetch.LatencyMs;
        }

        var pageUrl = fetch.FinalUrl ?? hubUrl;
        foreach (var link in HtmlLinkExtractor.ExtractMainFirst(
                     fetch.HtmlSample,
                     pageUrl,
                     maxLinks: 500,
                     sameDomainOnly: sameDomainOnly)
                 .Concat(HtmlLinkExtractor.ExtractFrameSources(fetch.HtmlSample, pageUrl, sameDomainOnly))
                 .Concat(ExtractPrimaryEnrichment(fetch.HtmlSample, pageUrl, focusQuery, sameDomainOnly)))
        {
            if (filterNonsense && MapLinkFilter.IsNonsense(link.Url, link.Path, link.Title))
            {
                continue;
            }

            extra.Add(link);
        }

        return fetch.LatencyMs;
    }

    internal static IReadOnlyList<MappedLink> PreferSeedPath(IReadOnlyList<MappedLink> links, string seedUrl)
    {
        if (!Uri.TryCreate(seedUrl, UriKind.Absolute, out var seedUri))
        {
            return links;
        }

        var seedPath = seedUri.AbsolutePath.TrimEnd('/');
        if (seedPath.Length == 0)
        {
            return links;
        }

        return links
            .OrderByDescending(link => SharesPathPrefix(link.Path, seedPath))
            .ToList();
    }

    private static bool SharesPathPrefix(string? path, string seedPath)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        var candidate = path.TrimEnd('/');
        return candidate.Equals(seedPath, StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith(seedPath + "/", StringComparison.OrdinalIgnoreCase);
    }

    internal static IReadOnlyList<MappedLink> OrderFocusedLinks(
        IReadOnlyList<MappedLink> ranked,
        string focusQuery,
        IReadOnlySet<string>? seedKeys,
        IReadOnlySet<string>? dualKeys = null)
    {
        return ranked
            .Select((link, index) =>
            {
                var key = MapLinkMerge.CanonicalKey(link.Url);
                var tier = SitemapDiscovery.LinkMatchesFocus(link, focusQuery)
                    ? 0
                    : seedKeys is null
                        ? (MapLinkMerge.HasSeedText(link) ? 1 : 2)
                        : seedKeys.Contains(key) && MapLinkMerge.HasSeedText(link) ? 1 : 2;
                var dual = dualKeys is not null && dualKeys.Contains(key);
                return (link, index, tier, dual);
            })
            .OrderBy(item => item.tier)
            .ThenByDescending(item => item.dual)
            .ThenBy(item => item.index)
            .Select(item => item.link)
            .ToList();
    }

    internal static IReadOnlyList<MappedLink> PreferModuleSiblings(
        IReadOnlyList<MappedLink> links,
        string? hitPath)
    {
        var stem = ModuleStem(hitPath);
        if (stem is null)
        {
            return links;
        }

        return links
            .OrderByDescending(link =>
            {
                var candidate = ModuleStem(link.Path);
                return candidate is not null
                       && candidate.Equals(stem, StringComparison.OrdinalIgnoreCase);
            })
            .ToList();
    }

    internal static string? ModuleStem(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var file = path.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        var dot = file.IndexOf('.');
        return dot > 0 ? file[..dot] : null;
    }

    private static IReadOnlyList<MappedLink> ExtractPrimaryEnrichment(
        string html,
        string baseUrl,
        string? focusQuery,
        bool sameDomainOnly)
    {
        if (string.IsNullOrWhiteSpace(focusQuery) || string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var decomp = FocusQueryDecomposition.Decompose(focusQuery);
        if (!decomp.HasPrimaryAnchors)
        {
            return [];
        }

        return HtmlLinkExtractor.ExtractPrimaryMatches(
            html,
            baseUrl,
            decomp.PrimaryAnchors,
            sameDomainOnly);
    }

    internal static IReadOnlyList<MappedLink> SelectExpansionHubs(
        IReadOnlyList<MappedLink> links,
        string focusQuery,
        int maxHubs)
    {
        var queryLower = focusQuery.Trim().ToLowerInvariant();
        return links
            .Where(l => LooksLikeHub(l) && !PathContainsQuery(l.Path, queryLower))
            .OrderByDescending(HubPriority)
            .ThenBy(l => l.Path, StringComparer.Ordinal)
            .Take(Math.Max(1, maxHubs))
            .ToList();
    }

    private static bool PathContainsQuery(string path, string queryLower) =>
        queryLower.Length >= 3
        && path.Contains(queryLower, StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeHub(MappedLink link)
    {
        var path = link.Path.ToLowerInvariant();
        if (path.EndsWith('/') || path.EndsWith("/index.html", StringComparison.Ordinal)
            || path.EndsWith("/index.htm", StringComparison.Ordinal)
            || IsContentsHub(path))
        {
            return true;
        }

        // Reference roots without a leaf document (e.g. /3/library, /docs/api) — not /library/foo.html.
        var lastSegment = path.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
        var isLeafDoc = lastSegment.Contains('.', StringComparison.Ordinal)
                        && !lastSegment.StartsWith("index.", StringComparison.Ordinal);
        if (!isLeafDoc
            && (path.Contains("/library", StringComparison.Ordinal)
                || path.Contains("/reference", StringComparison.Ordinal)
                || path.Contains("/docs", StringComparison.Ordinal)
                || path.Contains("/api", StringComparison.Ordinal)
                || path.Contains("/guide", StringComparison.Ordinal)))
        {
            return true;
        }

        return link.Title is not null && (
            link.Title.Contains("library", StringComparison.OrdinalIgnoreCase)
            || link.Title.Contains("reference", StringComparison.OrdinalIgnoreCase)
            || link.Title.Contains("documentation", StringComparison.OrdinalIgnoreCase)
            || link.Title.Contains("standard library", StringComparison.OrdinalIgnoreCase)
            || link.Title.Contains("index", StringComparison.OrdinalIgnoreCase));
    }

    private static int HubPriority(MappedLink link)
    {
        var path = link.Path.ToLowerInvariant();
        var score = 0;
        if (path.Contains("/library", StringComparison.Ordinal))
        {
            score += 5;
        }

        if (path.Contains("/reference", StringComparison.Ordinal))
        {
            score += 4;
        }

        if (path.Contains("/docs", StringComparison.Ordinal))
        {
            score += 3;
        }

        if (path.Contains("index", StringComparison.Ordinal)
            || (link.Title?.Contains("index", StringComparison.OrdinalIgnoreCase) ?? false)
            || (link.Title?.Contains("browse all", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            // /rfc-index/ and /std-index/ must outrank alphabetically earlier /about/ hubs.
            score += 12;
        }
        else if (path.EndsWith('/'))
        {
            score += 1;
        }

        if (IsContentsHub(path))
        {
            score += 6;
        }

        return score;
    }

    private static bool IsContentsHub(string path) =>
        path.EndsWith("/print.html", StringComparison.Ordinal)
        || path.EndsWith("/print.htm", StringComparison.Ordinal)
        || path.EndsWith("/toc.html", StringComparison.Ordinal)
        || path.EndsWith("/toc.htm", StringComparison.Ordinal)
        || path.EndsWith("/contents.html", StringComparison.Ordinal)
        || path.EndsWith("/contents.htm", StringComparison.Ordinal)
        || path.EndsWith("/print", StringComparison.Ordinal)
        || path.EndsWith("/toc", StringComparison.Ordinal)
        || path.EndsWith("/contents", StringComparison.Ordinal);

    /// <summary>
    /// Read outbound links from strong focus hits so crawl can follow a related page
    /// that the seed ranking did not keep.
    /// </summary>
    public async Task<IReadOnlyList<MappedLink>> ExpandStrongHitLinksAsync(
        IReadOnlyList<MappedLink> hits,
        bool sameDomainOnly = true,
        bool filterNonsense = true,
        int timeoutMs = DefaultTimeoutMs,
        string? sessionProfile = null,
        CancellationToken cancellationToken = default,
        string? focusQuery = null)
    {
        if (hits.Count == 0)
        {
            return [];
        }

        var preflight = FetchPreflight.Prepare(hits[0].Url, sessionProfile);
        if (!preflight.Ok)
        {
            return [];
        }

        using (preflight.HeadersScope)
        {
            var extra = new List<MappedLink>();
            var budgetMs = Math.Clamp(timeoutMs, MinTimeoutMs, MaxTimeoutMs);
            var take = Math.Min(MaxSecondLevelHubs, hits.Count);
            var perHitTimeout = Math.Clamp(budgetMs / take, 1_500, 8_000);
            foreach (var hit in hits.Take(take))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var fetch = await fetcher.FetchAsync(
                    hit.Url,
                    perHitTimeout,
                    maxBytes: 512 * 1024,
                    requestHeaders: preflight.MergedHeaders,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(fetch.HtmlSample))
                {
                    continue;
                }

                var pageUrl = fetch.FinalUrl ?? hit.Url;
                var pageLinks = new List<MappedLink>();
                foreach (var link in HtmlLinkExtractor.ExtractMainFirst(
                             fetch.HtmlSample,
                             pageUrl,
                             maxLinks: 500,
                             sameDomainOnly: sameDomainOnly))
                {
                    if (filterNonsense && MapLinkFilter.IsNonsense(link.Url, link.Path, link.Title))
                    {
                        continue;
                    }

                    pageLinks.Add(link);
                }

                // Keep focus hits first, then the article's own link order. A full
                // re-rank buried related pages such as ETag on a caching guide and
                // urllib.error on urllib.request.
                IReadOnlyList<MappedLink> rankedPage = pageLinks;
                if (pageLinks.Count > 0)
                {
                    rankedPage = pageLinks
                        .OrderByDescending(link =>
                            !string.IsNullOrWhiteSpace(focusQuery)
                            && SitemapDiscovery.LinkMatchesFocus(link, focusQuery))
                        .ToList();
                }

                extra.AddRange(PreferModuleSiblings(rankedPage, hit.Path).Take(MaxExpandedLinksPerHit));
            }

            return MapLinkMerge.Deduplicate(extra);
        }
    }

    internal static string NormalizeSource(string source) => source.Trim().ToLowerInvariant() switch
    {
        "sitemap" => "sitemap",
        "robots" => "robots",
        "homepage" or "" => "homepage",
        _ => "invalid_source",
    };

}

public sealed class MapAnalysis
{
    public required bool Ok { get; init; }
    public required string Url { get; init; }
    public string? FinalUrl { get; init; }
    public IReadOnlyList<MappedLink> Links { get; init; } = [];
    public int LinkCount { get; init; }
    public int LatencyMs { get; init; }
    public int StatusCode { get; init; }
    public string? ContentType { get; init; }
    public string Source { get; init; } = "homepage";
    public int FilteredCount { get; init; }
    public string? FocusQuery { get; init; }
    public string? FailureCode { get; init; }
    public string? FailureMessage { get; init; }
    public int? FailureStatusCode { get; init; }
    public bool Partial { get; init; }

    /// <summary>True when a second-level hub crawl ran because the seed page lacked strong focus hits.</summary>
    public bool Expanded { get; init; }

    public static MapAnalysis Failed(
        string url,
        string? finalUrl,
        string failureCode,
        int latencyMs,
        int statusCode = 0,
        string? message = null) =>
        new()
        {
            Ok = false,
            Url = url,
            FinalUrl = finalUrl,
            FailureCode = failureCode,
            FailureMessage = message,
            LatencyMs = latencyMs,
            FailureStatusCode = statusCode > 0 ? statusCode : null,
        };
}
