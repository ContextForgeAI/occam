using System.Text.RegularExpressions;
using OccamMcp.Core.Text;

namespace OccamMcp.Core.Probe;

public static partial class HtmlLinkExtractor
{
    public static IReadOnlyList<MappedLink> Extract(
        string html,
        string baseUrl,
        int maxLinks = 50,
        bool sameDomainOnly = true)
    {
        if (string.IsNullOrWhiteSpace(html) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new List<MappedLink>();
        var enumerator = HtmlStreamScanner.EnumerateAnchors(html.AsSpan());
        var searchFrom = 0;

        while (enumerator.MoveNext())
        {
            if (links.Count >= maxLinks)
            {
                break;
            }

            var href = enumerator.Href.Trim();
            if (!TryNormalizeLink(href, baseUri, out var absolute, out var path))
            {
                continue;
            }

            if (sameDomainOnly && !IsSameHost(baseUri, absolute))
            {
                continue;
            }

            if (!seen.Add(absolute))
            {
                continue;
            }

            var title = MapLinkTitleSanitizer.Sanitize(StripTags(enumerator.InnerText).Trim());
            var context = ExtractNeighborContext(html, href.ToString(), ref searchFrom);
            links.Add(new MappedLink(absolute, title, path, Description: null, Context: context));
        }

        return links;
    }

    /// <summary>
    /// Read the main article before site chrome. Hub pages otherwise spend the
    /// extract window on navigation and miss body links such as ETag.
    /// </summary>
    public static IReadOnlyList<MappedLink> ExtractMainFirst(
        string html,
        string baseUrl,
        int maxLinks = 50,
        bool sameDomainOnly = true)
    {
        var main = SliceMainHtml(html);
        if (main is null)
        {
            return Extract(html, baseUrl, maxLinks, sameDomainOnly);
        }

        var links = Extract(main, baseUrl, maxLinks, sameDomainOnly).ToList();
        if (links.Count >= maxLinks)
        {
            return links;
        }

        var seen = new HashSet<string>(links.Select(link => link.Url), StringComparer.OrdinalIgnoreCase);
        foreach (var link in Extract(html, baseUrl, maxLinks, sameDomainOnly))
        {
            if (!seen.Add(link.Url))
            {
                continue;
            }

            links.Add(link);
            if (links.Count >= maxLinks)
            {
                break;
            }
        }

        return links;
    }

    internal static string? SliceMainHtml(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return null;
        }

        var start = IndexOfMainStart(html);
        if (start < 0)
        {
            return null;
        }

        var tagEnd = html.IndexOf('>', start);
        if (tagEnd < 0 || tagEnd + 1 >= html.Length)
        {
            return null;
        }

        var close = html.IndexOf("</main>", tagEnd, StringComparison.OrdinalIgnoreCase);
        if (close < 0)
        {
            close = html.IndexOf("</article>", tagEnd, StringComparison.OrdinalIgnoreCase);
        }

        return close > tagEnd
            ? html[tagEnd..close]
            : html[tagEnd..];
    }

    private static int IndexOfMainStart(string html)
    {
        var main = html.IndexOf("<main", StringComparison.OrdinalIgnoreCase);
        if (main >= 0)
        {
            return main;
        }

        var article = html.IndexOf("<article", StringComparison.OrdinalIgnoreCase);
        if (article >= 0)
        {
            return article;
        }

        var role = html.IndexOf("role=\"main\"", StringComparison.OrdinalIgnoreCase);
        if (role < 0)
        {
            role = html.IndexOf("role='main'", StringComparison.OrdinalIgnoreCase);
        }

        if (role < 0)
        {
            return -1;
        }

        return html.LastIndexOf('<', role);
    }

    /// <summary>
    /// Collect same-domain iframe documents such as a noscript table of contents.
    /// </summary>
    public static IReadOnlyList<MappedLink> ExtractFrameSources(
        string html,
        string baseUrl,
        bool sameDomainOnly = true,
        int maxLinks = 8)
    {
        if (string.IsNullOrWhiteSpace(html) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new List<MappedLink>();
        foreach (Match match in FrameSrcRegex().Matches(html))
        {
            if (links.Count >= maxLinks)
            {
                break;
            }

            var src = match.Groups["src"].Value.Trim();
            if (!TryNormalizeLink(src, baseUri, out var absolute, out var path))
            {
                continue;
            }

            if (sameDomainOnly && !IsSameHost(baseUri, absolute))
            {
                continue;
            }

            if (!path.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith(".htm", StringComparison.OrdinalIgnoreCase)
                && !path.EndsWith("/toc", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!seen.Add(absolute))
            {
                continue;
            }

            links.Add(new MappedLink(absolute, "toc", path));
        }

        return links;
    }

    /// <summary>
    /// Scan the full HTML for anchors whose path or title hits a primary focus anchor.
    /// Unbounded by DOM order (unlike <see cref="Extract"/>) so rare entity pages are not
    /// dropped when they appear after the sequential extract cap.
    /// </summary>
    public static IReadOnlyList<MappedLink> ExtractPrimaryMatches(
        string html,
        string baseUrl,
        IReadOnlyList<string> primaryAnchors,
        bool sameDomainOnly = true,
        int maxMatches = 48)
    {
        if (string.IsNullOrWhiteSpace(html)
            || primaryAnchors.Count == 0
            || !Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            return [];
        }

        var anchors = primaryAnchors
            .Where(a => a.Length >= 3)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (anchors.Count == 0)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new List<MappedLink>();
        var enumerator = HtmlStreamScanner.EnumerateAnchors(html.AsSpan());
        var searchFrom = 0;

        while (enumerator.MoveNext())
        {
            if (links.Count >= maxMatches)
            {
                break;
            }

            var href = enumerator.Href.Trim();
            if (!TryNormalizeLink(href, baseUri, out var absolute, out var path))
            {
                continue;
            }

            if (sameDomainOnly && !IsSameHost(baseUri, absolute))
            {
                continue;
            }

            var title = MapLinkTitleSanitizer.Sanitize(StripTags(enumerator.InnerText).Trim());
            var pathLower = path.ToLowerInvariant();
            var titleLower = (title ?? string.Empty).ToLowerInvariant();
            if (!anchors.Any(a =>
                    PathHitsPrimary(pathLower, a) || titleLower.Contains(a, StringComparison.Ordinal)))
            {
                continue;
            }

            if (!seen.Add(absolute))
            {
                continue;
            }

            var context = ExtractNeighborContext(html, href.ToString(), ref searchFrom);
            links.Add(new MappedLink(absolute, title, path, Description: null, Context: context));
        }

        return links;
    }

    private static bool PathHitsPrimary(string pathLower, string anchor)
    {
        if (pathLower.Contains(anchor, StringComparison.Ordinal))
        {
            return true;
        }

        foreach (var segment in pathLower.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.Equals(anchor, StringComparison.Ordinal)
                || segment.Equals(anchor + ".html", StringComparison.Ordinal)
                || segment.Equals(anchor + ".htm", StringComparison.Ordinal)
                || segment.StartsWith(anchor + ".", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Plain-text window around the next occurrence of <paramref name="hrefRaw"/> in the HTML
    /// (anchor neighbors: preceding/following words the ranker can use as soft evidence).
    /// </summary>
    private static string? ExtractNeighborContext(string html, string hrefRaw, ref int searchFrom)
    {
        if (string.IsNullOrEmpty(hrefRaw) || searchFrom >= html.Length)
        {
            return null;
        }

        var idx = html.IndexOf(hrefRaw, searchFrom, StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            // Absolute/normalized href may differ from raw attribute — best-effort skip.
            return null;
        }

        searchFrom = idx + hrefRaw.Length;
        const int radius = 100;
        var start = Math.Max(0, idx - radius);
        var end = Math.Min(html.Length, idx + hrefRaw.Length + radius);
        var window = StripTags(html.AsSpan(start, end - start)).Trim();
        if (window.Length < 8)
        {
            return null;
        }

        if (window.Length > 240)
        {
            window = window[..240].TrimEnd();
        }

        return MapLinkTitleSanitizer.Sanitize(window);
    }

    private static bool TryNormalizeLink(ReadOnlySpan<char> href, Uri baseUri, out string absolute, out string path)
    {
        absolute = string.Empty;
        path = string.Empty;
        if (href.IsEmpty || href.Trim().IsEmpty)
        {
            return false;
        }

        if (href[0] == '#'
            || href.StartsWith("javascript:", StringComparison.OrdinalIgnoreCase)
            || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || href.StartsWith("tel:", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!Uri.TryCreate(baseUri, href.ToString(), out var uri) || uri.Scheme is not "http" and not "https")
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

    private static bool IsSameHost(Uri baseUri, string absoluteUrl) =>
        Uri.TryCreate(absoluteUrl, UriKind.Absolute, out var uri)
        && uri.Host.Equals(baseUri.Host, StringComparison.OrdinalIgnoreCase);

    private static string StripTags(ReadOnlySpan<char> value) =>
        TagRegex().Replace(value.ToString(), " ").Replace('\n', ' ').Replace('\r', ' ');

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex TagRegex();

    [GeneratedRegex("""<iframe\b[^>]*\bsrc\s*=\s*["'](?<src>[^"']+)["']""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FrameSrcRegex();
}

internal static class MapLinkTitleSanitizer
{
    public static string? Sanitize(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return null;
        }

        var t = title.Trim();
        if (t.Length < 2 || LooksLikeSvgCssGarbage(t))
        {
            return null;
        }

        if (t.Length > 120)
        {
            t = t[..120].TrimEnd();
        }

        return string.IsNullOrWhiteSpace(t) ? null : t;
    }

    private static bool LooksLikeSvgCssGarbage(string title) =>
        title.Contains("xmlns", StringComparison.OrdinalIgnoreCase)
        || title.Contains("viewBox", StringComparison.OrdinalIgnoreCase)
        || title.Contains("{", StringComparison.Ordinal)
        || title.Contains("display:", StringComparison.OrdinalIgnoreCase);
}
