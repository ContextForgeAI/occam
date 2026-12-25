namespace OccamMcp.Core.Services;

/// <summary>Heuristic soft-404 path filter for map links (cherry-pick P10-B2).</summary>
public static class MapSoft404Filter
{
    private static readonly string[] Soft404Titles =
    [
        "404", "not found", "page not found", "error", "oops",
    ];

    public static bool LooksLikeSoft404(string path, string? title)
    {
        if (!string.IsNullOrWhiteSpace(title))
        {
            var lowerTitle = title.Trim().ToLowerInvariant();
            if (Soft404Titles.Any(marker => TitleHasMarker(lowerTitle, marker)))
            {
                return true;
            }
        }

        var lowerPath = path.ToLowerInvariant();
        if (lowerPath is "/" or "")
        {
            return false;
        }

        return lowerPath.Contains("/404", StringComparison.Ordinal)
            || lowerPath.Contains("/not-found", StringComparison.Ordinal)
            || lowerPath.Contains("/error", StringComparison.Ordinal);
    }

    private static bool TitleHasMarker(string lowerTitle, string marker)
    {
        if (marker.Contains(' ', StringComparison.Ordinal) || marker.Any(char.IsDigit))
        {
            return lowerTitle.Contains(marker, StringComparison.Ordinal);
        }

        var start = 0;
        while (start <= lowerTitle.Length - marker.Length)
        {
            var found = lowerTitle.IndexOf(marker, start, StringComparison.Ordinal);
            if (found < 0)
            {
                return false;
            }

            var beforeOk = found == 0 || !char.IsLetterOrDigit(lowerTitle[found - 1]);
            var after = found + marker.Length;
            var afterOk = after >= lowerTitle.Length || !char.IsLetterOrDigit(lowerTitle[after]);
            if (beforeOk && afterOk)
            {
                return true;
            }

            start = found + 1;
        }

        return false;
    }
}
