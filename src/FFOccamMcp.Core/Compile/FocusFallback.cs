using System.Text;
using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

/// <summary>
/// Replaces a collapsed focused window with the opening of the page. Listing pages rarely
/// repeat words such as "top stories", and one oversized table or list can leave only a
/// heading or a stray fragment inside an otherwise unused budget.
/// </summary>
internal static partial class FocusFallback
{
    public const string Reason = "focus_fallback";

    private const int MinRoomTokens = 64;
    private const int MaxListingThreshold = 600;
    private const int MaxUnmatchedThreshold = 400;
    private const string TailMarker = "\n\n<!-- SNIP: tail (reason: head_safe) -->";

    // Words that ask for the entries of a page rather than for one fact on it.
    private static readonly HashSet<string> ListingCues = new(StringComparer.Ordinal)
    {
        "top", "latest", "recent", "newest", "trending", "popular", "featured", "available",
        "headlines", "stories", "news", "posts", "articles", "entries", "chapters",
        "announcements", "listing", "summarize", "summarise", "frontpage",
        "последние", "свежие", "новые", "популярные", "топ", "список", "новости", "статьи",
        "посты", "заголовки", "записи", "главы", "оглавление",
    };

    private static readonly HashSet<string> ListingFiller = new(StringComparer.Ordinal)
    {
        "list", "all", "show", "give", "get", "find", "read", "see", "current", "main", "today",
        "page", "site", "website", "blog", "front", "homepage", "here", "overview", "most",
        "releases", "repositories", "repos", "projects", "modules", "topics", "links", "results",
        "issues", "discussions", "threads", "updates", "events", "products", "sections", "items",
        "guides", "pages", "contents", "table", "videos", "questions", "jobs", "books", "papers",
        "key", "points", "content", "highlights", "briefly", "article",
        "покажи", "все", "главные", "доступные", "релизы", "страницы", "сайте", "блога", "модулей",
    };

    /// <summary>Returns replacement markdown, or null when the focused window stands.</summary>
    public static string? TryReplace(
        string source,
        string kept,
        int maxTokens,
        string? focusQuery,
        string? focusFragment)
    {
        if (string.IsNullOrWhiteSpace(source)
            || string.IsNullOrWhiteSpace(focusQuery)
            || string.Equals(source, kept, StringComparison.Ordinal))
        {
            return null;
        }

        var bodyTokens = TokenEstimator.Estimate(Body(kept));
        if (bodyTokens >= Math.Min(maxTokens / 2, MaxListingThreshold))
        {
            return null;
        }

        var room = Math.Min(maxTokens, TokenEstimator.Estimate(source));
        if (room < MinRoomTokens || bodyTokens >= Math.Min(room / 2, MaxListingThreshold))
        {
            return null;
        }

        var terms = FocusRetention.DistinctiveTerms(focusQuery);
        if (!IsListingQuery(focusQuery, terms, source))
        {
            // An oversized procedure stays an honest omission.
            if (kept.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal)
                || bodyTokens >= Math.Min(room / 3, MaxUnmatchedThreshold))
            {
                return null;
            }

            // A short answer that names its subject is a legitimate result.
            var visible = SnipRegex().Replace(kept, string.Empty);
            if (terms.Count == 0
                || terms.Any(term => Mentions(visible, term))
                || FocusRetention.ContainsDefinitionUnit(kept, focusQuery, focusFragment))
            {
                return null;
            }
        }

        if (!string.IsNullOrWhiteSpace(focusFragment)
            && SectionRanker.Select(SectionIndex.Build(source), focusQuery, focusFragment).FragmentResolved)
        {
            return null;
        }

        var replacement = Opening(source.Trim(), maxTokens);
        return TokenEstimator.Estimate(Body(replacement)) > bodyTokens + Math.Max(16, bodyTokens / 2)
            ? replacement
            : null;
    }

    public static bool IsListing(string source, string focusQuery) =>
        IsListingQuery(focusQuery, FocusRetention.DistinctiveTerms(focusQuery), source);

    private static bool IsListingQuery(string query, IReadOnlyList<string> terms, string source)
    {
        if (terms.Count == 0
            || FocusRetention.Identifiers(query).Count > 0
            || !(terms.Any(ListingCues.Contains) || ListOfRegex().IsMatch(query)))
        {
            return false;
        }

        // "latest Rust posts" on the Rust blog is still a listing; "latest security fixes" is not.
        var subjects = terms.Where(term =>
            !ListingCues.Contains(term) && !ListingFiller.Contains(term) && !term.All(char.IsDigit)).ToList();
        if (subjects.Count == 0)
        {
            return true;
        }

        var title = source.TrimStart().Split('\n', 2)[0];
        return HeadingRegex().IsMatch(title) && subjects.All(term => Mentions(title, term));
    }

    private static bool Mentions(string text, string term)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        // Space-less scripts have no word boundaries to tokenize on.
        if (term.Any(c => c is >= '\u0E00' and <= '\u0EFF' or >= '\u3040' and <= '\u9FFF' or >= '\uAC00' and <= '\uD7AF'))
        {
            return true;
        }

        // A single term goes through the digest matcher, which also accepts stems and synonyms.
        return FocusMatcher.MatchesMarkdown(text, term) || FocusMatcher.MatchesForDigest(text, term);
    }

    private static string Body(string markdown)
    {
        var body = new StringBuilder();
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line == "…" || line.StartsWith("<!-- SNIP:", StringComparison.Ordinal))
            {
                continue;
            }

            // A linked heading is usually the title of a listing entry.
            if (!HeadingRegex().IsMatch(line) || LinkedHeadingRegex().IsMatch(line))
            {
                body.Append(line).Append('\n');
            }
        }

        return body.ToString().Trim();
    }

    private static string Opening(string text, int maxTokens)
    {
        if (TokenEstimator.Estimate(text) <= maxTokens)
        {
            return text;
        }

        var budget = maxTokens;
        var cut = TokenBudget.TruncateHeadSafe(text, budget);
        while (TokenEstimator.Estimate(cut) > maxTokens && budget > 16)
        {
            budget -= Math.Max(4, TokenEstimator.Estimate(cut) - maxTokens);
            cut = TokenBudget.TruncateHeadSafe(text, budget);
        }

        if (!cut.EndsWith(TailMarker, StringComparison.Ordinal))
        {
            return cut;
        }

        var lines = cut[..^TailMarker.Length].Split('\n').ToList();
        var fences = lines.Count(IsFence);
        if (fences % 2 == 1)
        {
            var open = lines.FindLastIndex(IsFence);
            if (open > 0 && string.Join('\n', lines.Take(open)).Length > cut.Length / 2)
            {
                lines.RemoveRange(open, lines.Count - open);
            }
            else
            {
                var closed = string.Join('\n', lines).TrimEnd() + "\n```" + TailMarker;
                if (TokenEstimator.Estimate(closed) <= maxTokens)
                {
                    return closed;
                }
            }
        }

        // Do not end on a heading whose content was cut away.
        while (lines.Count > 1 && (lines[^1].Trim().Length == 0 || HeadingRegex().IsMatch(lines[^1].Trim())))
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return string.Join('\n', lines).TrimEnd() + TailMarker;
    }

    private static bool IsFence(string line) => line.TrimStart().StartsWith("```", StringComparison.Ordinal);

    [GeneratedRegex(@"\blist (?:of|all)\b|\btable of contents\b|\b(?:front|home) ?page\b|\b(?:main|key) (?:topics|points)\b|\bwhat(?:'s| is) (?:on )?(?:this|the) page\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ListOfRegex();

    [GeneratedRegex(@"^#{1,6}\s")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^#{1,6}\s+\[.+\]\([^#)]")]
    private static partial Regex LinkedHeadingRegex();

    [GeneratedRegex(@"<!-- SNIP:.*?-->")]
    private static partial Regex SnipRegex();
}
