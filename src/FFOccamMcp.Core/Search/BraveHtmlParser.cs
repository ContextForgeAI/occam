using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OccamMcp.Core.Search;

/// <summary>
/// Pure HTML → hits parser for Brave Search keyless SERP. No network.
/// Result clicks are often <c>/go/v1/</c> cloaks; the destination host and
/// path breadcrumbs are already in the cite line, and some cards also carry
/// an absolute destination href.
/// </summary>
public static partial class BraveHtmlParser
{
    [GeneratedRegex(
        """<div\b[^>]*\bdata-type\s*=\s*["']web["'][^>]*>""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WebResultStartRegex();

    [GeneratedRegex(
        """class\s*=\s*["'][^"']*\bsearch-snippet-title\b[^"']*["'][^>]*>(.*?)</div>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex TitleRegex();

    [GeneratedRegex(
        """<cite\b[^>]*\bclass\s*=\s*["'][^"']*\bsnippet-url\b[^"']*["'][^>]*>(.*?)</cite>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CiteRegex();

    [GeneratedRegex(
        """class\s*=\s*["'][^"']*\bcontent\b[^"']*\bdesktop-default-regular\b[^"']*["'][^>]*>(.*?)</div>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SnippetRegex();

    [GeneratedRegex(
        """href\s*=\s*["'](https://[^"']+)["']""",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AbsoluteHrefRegex();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CommentRegex();

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex TagRegex();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex SpaceRegex();

    public static IReadOnlyList<SearchResultItem> Parse(string html, int maxResults)
    {
        if (string.IsNullOrEmpty(html) || maxResults < 1)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<SearchResultItem>(Math.Min(maxResults, 16));
        var starts = WebResultStartRegex().Matches(html);
        for (var i = 0; i < starts.Count; i++)
        {
            var start = starts[i].Index + starts[i].Length;
            var end = i + 1 < starts.Count ? starts[i + 1].Index : html.Length;
            var block = html[start..end];
            var titleMatch = TitleRegex().Match(block);
            var citeMatch = CiteRegex().Match(block);
            if (!titleMatch.Success || !citeMatch.Success)
            {
                continue;
            }

            var reconstructed = ReconstructCiteUrl(citeMatch.Groups[1].Value);
            var url = PreferAbsoluteDestination(block, reconstructed) ?? reconstructed;
            url = NormalizeUrl(url);
            if (url is null || !seen.Add(url))
            {
                continue;
            }

            var title = SearchElapsed.Trim(StripTags(WebUtility.HtmlDecode(titleMatch.Groups[1].Value))) ?? url;
            string? snippet = null;
            var snipMatch = SnippetRegex().Match(block);
            if (snipMatch.Success)
            {
                snippet = SearchElapsed.Trim(StripTags(WebUtility.HtmlDecode(snipMatch.Groups[1].Value)));
            }

            items.Add(new SearchResultItem(title, url, snippet));
            if (items.Count >= maxResults)
            {
                break;
            }
        }

        return items;
    }

    /// <summary>Brave challenge interstitial. Occam does not solve it.</summary>
    public static bool LooksLikeChallenge(string html) =>
        !string.IsNullOrEmpty(html)
        && !html.Contains("data-type=\"web\"", StringComparison.OrdinalIgnoreCase)
        && (html.Contains("captcha", StringComparison.OrdinalIgnoreCase)
            || html.Contains("unusual traffic", StringComparison.OrdinalIgnoreCase)
            || html.Contains("flagged as being suspicious", StringComparison.OrdinalIgnoreCase));

    internal static string? ReconstructCiteUrl(string citeHtml)
    {
        var text = Textify(citeHtml);
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        text = text.Replace("https:// ", "https://", StringComparison.OrdinalIgnoreCase)
            .Replace("http:// ", "http://", StringComparison.OrdinalIgnoreCase);
        var parts = text.Split('›', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
        {
            return null;
        }

        var origin = parts[0];
        if (!origin.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !origin.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            origin = "https://" + origin.TrimStart('/');
        }

        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        var path = new StringBuilder();
        for (var i = 1; i < parts.Length; i++)
        {
            var segment = parts[i];
            if (segment.Contains(' ', StringComparison.Ordinal)
                || segment.Contains('?', StringComparison.Ordinal)
                || segment.Contains('&', StringComparison.Ordinal))
            {
                break;
            }

            path.Append('/');
            path.Append(segment);
        }

        return uri.GetLeftPart(UriPartial.Authority) + path;
    }

    private static string? PreferAbsoluteDestination(string block, string? reconstructed)
    {
        if (string.IsNullOrEmpty(reconstructed)
            || !Uri.TryCreate(reconstructed, UriKind.Absolute, out var citeUri))
        {
            return reconstructed;
        }

        foreach (Match href in AbsoluteHrefRegex().Matches(block))
        {
            var candidate = NormalizeUrl(href.Groups[1].Value);
            if (candidate is null
                || !Uri.TryCreate(candidate, UriKind.Absolute, out var dest)
                || !dest.Host.Equals(citeUri.Host, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return candidate;
        }

        return reconstructed;
    }

    private static string? NormalizeUrl(string? href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        var raw = WebUtility.HtmlDecode(href.Trim());
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        if (uri.Host.Contains("brave.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Query);
    }

    private static string Textify(string html)
    {
        var stripped = TagRegex().Replace(CommentRegex().Replace(html, string.Empty), string.Empty);
        return SpaceRegex().Replace(WebUtility.HtmlDecode(stripped), " ").Trim();
    }

    private static string StripTags(string html) => TagRegex().Replace(html, string.Empty);
}
