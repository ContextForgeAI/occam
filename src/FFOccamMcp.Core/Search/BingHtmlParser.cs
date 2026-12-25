using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace OccamMcp.Core.Search;

/// <summary>
/// Pure HTML → hits parser for Bing keyless SERP. No network.
/// Matches classic <c>li.b_algo h2 a</c> title anchors.
/// Live result hrefs are often <c>bing.com/ck/a</c> wrappers; the destination
/// URL is already in the <c>u=a1</c> query and is unwrapped here.
/// Each snippet is read from the same result block as its title, so a skipped
/// Bing chrome row cannot shift later snippets onto the wrong hit.
/// </summary>
public static partial class BingHtmlParser
{
    [GeneratedRegex(
        """<li\b[^>]*\bclass\s*=\s*["'][^"']*\bb_algo\b[^"']*["'][^>]*>(.*?)</li>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex AlgoBlockRegex();

    [GeneratedRegex(
        """<h2[^>]*>\s*<a\b[^>]*\bhref\s*=\s*["']([^"']+)["'][^>]*>(.*?)</a>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex AlgoTitleRegex();

    [GeneratedRegex(
        """<[^>]*\bclass\s*=\s*["'][^"']*\bb_caption\b[^"']*["'][^>]*>.*?<p[^>]*>(.*?)</p>""",
        RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex SnippetRegex();

    public static IReadOnlyList<SearchResultItem> Parse(string html, int maxResults)
    {
        if (string.IsNullOrEmpty(html) || maxResults < 1)
        {
            return [];
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<SearchResultItem>(Math.Min(maxResults, 16));
        foreach (Match block in AlgoBlockRegex().Matches(html))
        {
            var inner = block.Groups[1].Value;
            var titleMatch = AlgoTitleRegex().Match(inner);
            if (!titleMatch.Success)
            {
                continue;
            }

            var url = NormalizeUrl(titleMatch.Groups[1].Value);
            if (url is null || !seen.Add(url))
            {
                continue;
            }

            var title = SearchElapsed.Trim(StripTags(WebUtility.HtmlDecode(titleMatch.Groups[2].Value))) ?? url;
            string? snippet = null;
            var snip = SnippetRegex().Match(inner);
            if (snip.Success)
            {
                snippet = SearchElapsed.Trim(StripTags(WebUtility.HtmlDecode(snip.Groups[1].Value)));
            }

            items.Add(new SearchResultItem(title, url, snippet));
            if (items.Count >= maxResults)
            {
                break;
            }
        }

        return items;
    }

    internal static string? NormalizeUrl(string href)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return null;
        }

        var raw = WebUtility.HtmlDecode(href.Trim());
        if (raw.StartsWith("//", StringComparison.Ordinal))
        {
            raw = "https:" + raw;
        }
        else if (raw.StartsWith("/ck/", StringComparison.OrdinalIgnoreCase))
        {
            raw = "https://www.bing.com" + raw;
        }

        if (TryUnwrapClickUrl(raw, out var destination))
        {
            raw = destination;
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        if (uri.Host.Contains("bing.com", StringComparison.OrdinalIgnoreCase)
            || uri.Host.Contains("microsoft.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return uri.GetLeftPart(UriPartial.Query);
    }

    internal static bool TryUnwrapClickUrl(string raw, out string destination)
    {
        destination = "";
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || !uri.Host.Contains("bing.com", StringComparison.OrdinalIgnoreCase)
            || !uri.AbsolutePath.StartsWith("/ck/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var encoded = ReadQueryValue(uri.Query, "u");
        if (string.IsNullOrEmpty(encoded) || encoded.Length < 3 || !encoded.StartsWith("a1", StringComparison.Ordinal))
        {
            return false;
        }

        var payload = encoded[2..].Replace('-', '+').Replace('_', '/');
        switch (payload.Length % 4)
        {
            case 2:
                payload += "==";
                break;
            case 3:
                payload += "=";
                break;
        }

        try
        {
            destination = Encoding.UTF8.GetString(Convert.FromBase64String(payload));
        }
        catch (FormatException)
        {
            return false;
        }

        return Uri.TryCreate(destination, UriKind.Absolute, out var destUri)
            && (destUri.Scheme == Uri.UriSchemeHttp || destUri.Scheme == Uri.UriSchemeHttps);
    }

    private static string? ReadQueryValue(string query, string name)
    {
        if (string.IsNullOrEmpty(query))
        {
            return null;
        }

        var trimmed = query[0] == '?' ? query[1..] : query;
        foreach (var part in trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = part.IndexOf('=');
            var key = eq < 0 ? part : part[..eq];
            if (!key.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return eq < 0 ? "" : Uri.UnescapeDataString(part[(eq + 1)..]);
        }

        return null;
    }

    private static string StripTags(string html) => TagRegex().Replace(html, string.Empty);

    [GeneratedRegex("<[^>]+>", RegexOptions.CultureInvariant)]
    private static partial Regex TagRegex();
}
