using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Xml;
using OccamMcp.Core.Compile;
using OccamMcp.Core.Probe;

namespace OccamMcp.Core.Services;

internal sealed record SitemapDiscoveryResult(
    IReadOnlyList<MappedLink> Links,
    bool TimedOut,
    int LatencyMs);

/// <summary>robots.txt + sitemap.xml discovery (cherry-pick from FFWebMCP P10-B1).</summary>
public static partial class SitemapDiscovery
{
    private const int MaxSitemapFetches = 4;
    private const int MaxSitemapBytes = 4 * 1024 * 1024;
    internal const int FocusScanCap = 50_000;
    internal const int FocusMatchCap = 512;
    internal const int FocusPrefixKeep = 32;

    public static IReadOnlyList<string> ParseRobotsSitemapUrls(string robotsBody, Uri baseUri)
    {
        if (string.IsNullOrWhiteSpace(robotsBody))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var urls = new List<string>();
        foreach (var line in robotsBody.Split('\n'))
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith("Sitemap:", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var value = trimmed["Sitemap:".Length..].Trim();
            if (TryNormalizeSitemapUrl(value, baseUri, out var absolute) && seen.Add(absolute))
            {
                urls.Add(absolute);
            }
        }

        return urls;
    }

    public static IReadOnlyList<MappedLink> ParseSitemapXml(
        string xml,
        Uri baseUri,
        int maxLinks,
        bool sameDomainOnly)
    {
        if (string.IsNullOrWhiteSpace(xml) || maxLinks <= 0)
        {
            return [];
        }

        var links = new List<MappedLink>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null,
            });

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element
                    || !string.Equals(reader.LocalName, "loc", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var loc = reader.ReadElementContentAsString().Trim();
                if (!TryNormalizePageUrl(loc, baseUri, sameDomainOnly, out var absolute, out var path))
                {
                    continue;
                }

                if (!seen.Add(absolute))
                {
                    continue;
                }

                links.Add(new MappedLink(absolute, null, path));
                if (links.Count >= maxLinks)
                {
                    break;
                }
            }
        }
        catch
        {
            foreach (Match match in SitemapLocRegex().Matches(xml))
            {
                var loc = match.Groups["url"].Value.Trim();
                if (!TryNormalizePageUrl(loc, baseUri, sameDomainOnly, out var absolute, out var path))
                {
                    continue;
                }

                if (!seen.Add(absolute))
                {
                    continue;
                }

                links.Add(new MappedLink(absolute, null, path));
                if (links.Count >= maxLinks)
                {
                    break;
                }
            }
        }

        return links;
    }

    /// <summary>
    /// Focused discovery ranks a scanned pool. Path or title matches stay first.
    /// Unmatched sitemap URLs are a short low-priority backfill, not equal peers.
    /// </summary>
    internal static IReadOnlyList<MappedLink> SelectFocusCandidates(
        IReadOnlyList<MappedLink> links,
        string focusQuery,
        int prefixKeep = FocusPrefixKeep,
        int matchCap = FocusMatchCap)
    {
        if (links.Count == 0 || string.IsNullOrWhiteSpace(focusQuery))
        {
            return links;
        }

        var terms = FocusQueryDecomposition.Decompose(focusQuery).AllTerms
            .Where(term => term.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (terms.Length == 0)
        {
            return links.Take(Math.Max(1, prefixKeep)).ToList();
        }

        var matches = new List<MappedLink>();
        var unmatched = new List<MappedLink>();
        foreach (var link in links)
        {
            if (PathMatchesFocus(link.Path, terms) || TitleMatchesFocus(link.Title, terms))
            {
                if (matches.Count < matchCap)
                {
                    matches.Add(link);
                }

                continue;
            }

            if (unmatched.Count < Math.Max(1, prefixKeep))
            {
                unmatched.Add(link);
            }
        }

        if (matches.Count == 0)
        {
            return unmatched;
        }

        matches.AddRange(unmatched);
        return matches;
    }

    internal static bool PathMatchesFocus(string? path, IReadOnlyList<string> terms)
    {
        if (string.IsNullOrWhiteSpace(path) || terms.Count == 0)
        {
            return false;
        }

        if (terms.Any(term => path.Contains(term, StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        var tokens = PathTokenRegex().Matches(path)
            .Select(match => match.Value.ToLowerInvariant())
            .ToArray();
        return terms.Any(term =>
        {
            var needle = term.ToLowerInvariant();
            return tokens.Any(token => FocusMatcher.PathTermEquals(token, needle));
        });
    }

    internal static bool TitleMatchesFocus(string? title, IReadOnlyList<string> terms) =>
        !string.IsNullOrWhiteSpace(title)
        && terms.Any(term => title.Contains(term, StringComparison.OrdinalIgnoreCase)
                             || PathMatchesFocus(title, [term]));

    internal static bool LinkMatchesFocus(MappedLink link, string focusQuery)
    {
        if (string.IsNullOrWhiteSpace(focusQuery))
        {
            return false;
        }

        var terms = FocusQueryDecomposition.Decompose(focusQuery).AllTerms
            .Where(term => term.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return PathMatchesFocus(link.Path, terms) || TitleMatchesFocus(link.Title, terms);
    }

    public static bool IsSitemapIndex(string xml) =>
        !string.IsNullOrWhiteSpace(xml)
        && xml.Contains("<sitemapindex", StringComparison.OrdinalIgnoreCase);

    internal static async Task<SitemapDiscoveryResult> DiscoverAsync(
        HttpProbeFetcher fetcher,
        string url,
        int maxLinks,
        bool sameDomainOnly,
        int timeoutMs,
        bool robotsOnly,
        IReadOnlyDictionary<string, string>? requestHeaders = null,
        CancellationToken cancellationToken = default,
        string? focusQuery = null)
    {
        var started = Stopwatch.GetTimestamp();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var seedUri))
        {
            return new SitemapDiscoveryResult([], false, ElapsedMs(started));
        }

        var focused = !string.IsNullOrWhiteSpace(focusQuery);
        var scanCap = focused ? FocusScanCap : maxLinks;

        // Treat timeoutMs as a TOTAL discovery budget, not a per-fetch one. robots + up to
        // MaxSitemapFetches sitemaps ran sequentially at the full timeout each, so a slow host could
        // stall map for ~5x the caller's timeout. A shared deadline bounds the whole walk to ~timeoutMs
        // while still letting early sitemaps use what budget remains.
        using var deadlineCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadlineCts.CancelAfter(TimeSpan.FromMilliseconds(Math.Max(1, timeoutMs)));
        int RemainingMs() => Math.Max(0, timeoutMs - ElapsedMs(started));

        var links = new List<MappedLink>();
        SitemapDiscoveryResult Finish(bool timedOut)
        {
            IReadOnlyList<MappedLink> selected = focused
                ? SelectFocusCandidates(links, focusQuery!)
                : links;
            return new SitemapDiscoveryResult(selected, timedOut, ElapsedMs(started));
        }

        try
        {
            var remaining = RemainingMs();
            if (remaining == 0)
            {
                return Finish(true);
            }

            var robotsUrl = new Uri(seedUri, "/robots.txt").ToString();
            var robotsFetch = await fetcher.FetchAsync(
                robotsUrl,
                remaining,
                maxBytes: 128 * 1024,
                requestHeaders: requestHeaders,
                cancellationToken: deadlineCts.Token).ConfigureAwait(false);
            if (robotsFetch.FailureCode == "timeout")
            {
                return Finish(true);
            }

            var sitemapUrls = ParseRobotsSitemapUrls(robotsFetch.HtmlSample ?? string.Empty, seedUri).ToList();
            if (!robotsOnly && sitemapUrls.Count == 0)
            {
                sitemapUrls.Add(new Uri(seedUri, "/sitemap.xml").ToString());
            }

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var fetched = 0;
            var queue = new Queue<string>(sitemapUrls);

            while (queue.Count > 0 && fetched < MaxSitemapFetches && links.Count < scanCap)
            {
                remaining = RemainingMs();
                if (remaining == 0)
                {
                    return Finish(true);
                }

                var sitemapUrl = queue.Dequeue();
                fetched++;
                var fetch = await fetcher.FetchAsync(
                    sitemapUrl,
                    remaining,
                    maxBytes: MaxSitemapBytes,
                    requestHeaders: requestHeaders,
                    cancellationToken: deadlineCts.Token).ConfigureAwait(false);
                if (fetch.FailureCode == "timeout")
                {
                    return Finish(true);
                }

                var body = fetch.HtmlSample ?? string.Empty;
                if (string.IsNullOrWhiteSpace(body))
                {
                    continue;
                }

                if (IsSitemapIndex(body))
                {
                    var nestedMaps = new List<string>();
                    foreach (Match match in SitemapLocRegex().Matches(body))
                    {
                        var nested = match.Groups["url"].Value.Trim();
                        if (TryNormalizeSitemapUrl(nested, seedUri, out var absolute))
                        {
                            nestedMaps.Add(absolute);
                        }
                    }

                    foreach (var nested in PreferSeedLocale(nestedMaps, seedUri))
                    {
                        queue.Enqueue(nested);
                    }

                    continue;
                }

                foreach (var link in ParseSitemapXml(body, seedUri, scanCap - links.Count, sameDomainOnly))
                {
                    if (seen.Add(link.Url))
                    {
                        links.Add(link);
                    }

                    if (links.Count >= scanCap)
                    {
                        break;
                    }
                }
            }

            return Finish(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Finish(true);
        }
    }

    internal static IReadOnlyList<string> PreferSeedLocale(IReadOnlyList<string> sitemapUrls, Uri seedUri)
    {
        var locale = seedUri.AbsolutePath
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(segment => segment.Contains('-', StringComparison.Ordinal) || segment.Length is 2);
        if (string.IsNullOrWhiteSpace(locale) || sitemapUrls.Count <= 1)
        {
            return sitemapUrls;
        }

        return sitemapUrls
            .OrderByDescending(url => url.Contains("/" + locale + "/", StringComparison.OrdinalIgnoreCase)
                                      || url.Contains("/" + locale.Replace('-', '_') + "/", StringComparison.OrdinalIgnoreCase)
                                      || url.Contains("/" + locale.ToLowerInvariant() + "/", StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static int ElapsedMs(long started) =>
        (int)Math.Round(Stopwatch.GetElapsedTime(started).TotalMilliseconds);

    private static bool TryNormalizeSitemapUrl(string raw, Uri baseUri, out string absolute)
    {
        absolute = string.Empty;
        if (!Uri.TryCreate(baseUri, raw.Trim(), out var uri) || uri.Scheme is not "http" and not "https")
        {
            return false;
        }

        absolute = uri.ToString();
        return true;
    }

    private static bool TryNormalizePageUrl(
        string raw,
        Uri baseUri,
        bool sameDomainOnly,
        out string absolute,
        out string path)
    {
        absolute = string.Empty;
        path = string.Empty;
        if (!Uri.TryCreate(baseUri, raw.Trim(), out var uri) || uri.Scheme is not "http" and not "https")
        {
            return false;
        }

        if (sameDomainOnly && !uri.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        absolute = uri.GetLeftPart(UriPartial.Path);
        if (!string.IsNullOrEmpty(uri.Query))
        {
            absolute += uri.Query;
        }

        path = uri.AbsolutePath;
        return true;
    }

    [GeneratedRegex(@"<loc>\s*(?<url>[^<\s]+)\s*</loc>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SitemapLocRegex();

    [GeneratedRegex(@"[A-Za-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex PathTokenRegex();
}
