using OccamMcp.Core.Probe;

namespace OccamMcp.Core.Services;

/// <summary>
/// Canonical URL keys and metadata merge for sitemap + seed discovery.
/// </summary>
internal static class MapLinkMerge
{
    public static string CanonicalKey(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return (url ?? string.Empty).Trim();
        }

        var path = uri.AbsolutePath;
        if (path.Length > 1)
        {
            path = path.TrimEnd('/');
        }

        var key = $"{uri.Scheme.ToLowerInvariant()}://{uri.Host.ToLowerInvariant()}{path}";
        if (!string.IsNullOrEmpty(uri.Query))
        {
            key += uri.Query;
        }

        return key;
    }

    public static MappedLink Merge(MappedLink incumbent, MappedLink incoming, bool preferIncomingUrl)
    {
        var urlSource = preferIncomingUrl ? incoming : incumbent;
        var fallback = preferIncomingUrl ? incumbent : incoming;
        return new MappedLink(
            urlSource.Url,
            FirstNonEmpty(incoming.Title, incumbent.Title),
            string.IsNullOrWhiteSpace(urlSource.Path) ? fallback.Path : urlSource.Path,
            FirstNonEmpty(incoming.Description, incumbent.Description),
            FirstNonEmpty(incoming.Context, incumbent.Context));
    }

    public static List<MappedLink> Deduplicate(IEnumerable<MappedLink> links, bool laterWinsMetadata = false)
    {
        var order = new List<string>();
        var byKey = new Dictionary<string, MappedLink>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in links)
        {
            if (string.IsNullOrWhiteSpace(link.Url))
            {
                continue;
            }

            var key = CanonicalKey(link.Url);
            if (!byKey.TryGetValue(key, out var existing))
            {
                byKey[key] = link;
                order.Add(key);
                continue;
            }

            byKey[key] = Merge(existing, link, preferIncomingUrl: laterWinsMetadata);
        }

        return order.Select(key => byKey[key]).ToList();
    }

    public static bool HasSeedText(MappedLink link) =>
        !string.IsNullOrWhiteSpace(link.Title) || !string.IsNullOrWhiteSpace(link.Context);

    private static string? FirstNonEmpty(string? preferred, string? fallback) =>
        !string.IsNullOrWhiteSpace(preferred) ? preferred : fallback;
}
