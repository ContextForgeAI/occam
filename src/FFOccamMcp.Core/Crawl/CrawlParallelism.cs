using OccamMcp.Core.Routing;
using OccamMcp.Core.Workers;

namespace OccamMcp.Core.Crawl;

/// <summary>
/// Caps concurrent per-URL transcodes inside links-mode <c>occam_crawl</c>.
/// Crawl is same-domain by design, so the default stays at the HTTP origin cap.
/// Pagination remains serial.
/// </summary>
internal static class CrawlParallelism
{
    public const int DefaultHttpParallel = 4;

    public static int ResolveMaxParallel(OccamBackendPolicy policy, int urlCount)
    {
        var boundedCount = Math.Clamp(urlCount, 1, CrawlService.MaxPagesCap);
        if (boundedCount <= 1)
        {
            return 1;
        }

        if (string.Equals(Environment.GetEnvironmentVariable("OCCAM_CRAWL_PARALLEL"), "0", StringComparison.Ordinal))
        {
            return 1;
        }

        if (int.TryParse(Environment.GetEnvironmentVariable("OCCAM_CRAWL_MAX_PARALLEL"), out var configured))
        {
            return Math.Clamp(configured, 1, CrawlService.MaxPagesCap);
        }

        var browserMaxParallel = BrowserConcurrencyLimiter.ResolveMaxParallel();
        return policy switch
        {
            OccamBackendPolicy.Http => Math.Min(DefaultHttpParallel, boundedCount),
            OccamBackendPolicy.Browser => Math.Min(browserMaxParallel, boundedCount),
            _ => Math.Min(Math.Max(DefaultHttpParallel, browserMaxParallel), boundedCount),
        };
    }
}
