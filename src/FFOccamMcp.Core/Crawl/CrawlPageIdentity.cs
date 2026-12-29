using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OccamMcp.Core.Compile;
using OccamMcp.Core.Services;

namespace OccamMcp.Core.Crawl;

/// <summary>
/// Title and content fingerprint of a crawled page, taken from the extract before pruning.
/// Pruned output can lose the title, and two different pages can prune to the same text.
/// </summary>
internal sealed partial class CrawlPageIdentity
{
    private const int MaxTitleLength = 300;
    private const int TitleSearchLines = 12;
    private const int ShingleWords = 5;
    private const int MinShingles = 200;
    private const int SketchSize = 2048;
    private const double NearDuplicateOverlap = 0.9;

    private readonly string _urlKey;
    private readonly string _contentHash;
    private readonly string _titleKey;
    private readonly int _shingleCount;
    private readonly ulong[] _sketch;

    private CrawlPageIdentity(
        string urlKey, string? title, string? documentTitle, string contentHash, int shingleCount, ulong[] sketch)
    {
        _urlKey = urlKey;
        Title = title ?? documentTitle;
        DocumentTitle = documentTitle;
        _titleKey = (documentTitle ?? title) is { } key ? NormalizeWords(key) : string.Empty;
        _contentHash = contentHash;
        _shingleCount = shingleCount;
        _sketch = sketch;
    }

    public string? Title { get; }

    public string? DocumentTitle { get; }

    public static string? TitleOf(string? markdown, string? documentTitle) =>
        ExtractTitle(markdown ?? string.Empty) ?? CleanDocumentTitle(documentTitle);

    public static CrawlPageIdentity From(string url, string? markdown, string? documentTitle = null)
    {
        var text = markdown ?? string.Empty;
        var title = ExtractTitle(text);
        var rawTitle = CleanDocumentTitle(documentTitle);
        var urlKey = MapLinkMerge.CanonicalKey(url);
        if (string.IsNullOrWhiteSpace(text))
        {
            return new CrawlPageIdentity(urlKey, title, rawTitle, string.Empty, 0, []);
        }

        var exact = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(exact)));
        var shingles = Shingles(FocusLexicon.Visible(text));
        var sketch = new ulong[shingles.Count];
        shingles.CopyTo(sketch);
        Array.Sort(sketch);
        if (sketch.Length > SketchSize)
        {
            Array.Resize(ref sketch, SketchSize);
        }

        return new CrawlPageIdentity(urlKey, title, rawTitle, hash, shingles.Count, sketch);
    }

    public bool Duplicates(CrawlPageIdentity other)
    {
        if (string.Equals(_urlKey, other._urlKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (_contentHash.Length == 0 || other._contentHash.Length == 0)
        {
            return false;
        }

        if (_contentHash == other._contentHash)
        {
            return true;
        }

        return _shingleCount >= MinShingles
            && other._shingleCount >= MinShingles
            && TitlesAgree(_titleKey, other._titleKey)
            && !DifferOnlyByNumber(_urlKey, other._urlKey)
            && Overlap(_sketch, other._sketch) >= NearDuplicateOverlap;
    }

    /// <summary>First level-one heading near the top of the extract, outside code fences.</summary>
    public static string? ExtractTitle(string markdown)
    {
        var seen = 0;
        var inFence = false;
        var inFrontMatter = false;
        var start = 0;
        while (start < markdown.Length && seen < TitleSearchLines)
        {
            var end = markdown.IndexOf('\n', start);
            if (end < 0)
            {
                end = markdown.Length;
            }

            var line = markdown.AsSpan(start, end - start).Trim();
            start = end + 1;
            if (line.IsEmpty)
            {
                continue;
            }

            if (line is "---" && (seen == 0 || inFrontMatter))
            {
                inFrontMatter = !inFrontMatter;
                seen++;
                continue;
            }

            if (inFrontMatter)
            {
                continue;
            }

            seen++;
            if (line.StartsWith("```") || line.StartsWith("~~~"))
            {
                inFence = !inFence;
                continue;
            }

            if (!inFence && line.StartsWith("# "))
            {
                var title = CleanTitle(line[2..].ToString());
                if (title is not null)
                {
                    return title;
                }
            }
        }

        return null;
    }

    private static string? CleanTitle(string raw)
    {
        var text = FocusLexicon.Visible(raw.Length > 2000 ? raw[..2000] : raw);
        text = text.Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("**", string.Empty, StringComparison.Ordinal)
            .Replace("¶", string.Empty, StringComparison.Ordinal);
        return BoundTitle(AnchorSuffixRegex().Replace(text, string.Empty));
    }

    private static string? CleanDocumentTitle(string? raw) =>
        string.IsNullOrWhiteSpace(raw) ? null : BoundTitle(raw);

    private static string? BoundTitle(string text)
    {
        text = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (!text.Any(char.IsLetterOrDigit))
        {
            return null;
        }

        if (text.Length <= MaxTitleLength)
        {
            return text;
        }

        var cut = char.IsHighSurrogate(text[MaxTitleLength - 1]) ? MaxTitleLength - 1 : MaxTitleLength;
        return text[..cut].TrimEnd() + "…";
    }

    private static bool TitlesAgree(string a, string b) =>
        a.Length == 0 || b.Length == 0
        || $" {a} ".Contains($" {b} ", StringComparison.Ordinal)
        || $" {b} ".Contains($" {a} ", StringComparison.Ordinal);

    /// <summary>Versioned or dated copies such as /v1/guide and /v2/guide stay separate.</summary>
    private static bool DifferOnlyByNumber(string a, string b) =>
        a != b && DigitRunRegex().Replace(a, "0") == DigitRunRegex().Replace(b, "0");

    private static double Overlap(ulong[] a, ulong[] b)
    {
        int i = 0, j = 0, shared = 0, total = 0;
        while (total < SketchSize && (i < a.Length || j < b.Length))
        {
            if (j == b.Length || (i < a.Length && a[i] < b[j]))
            {
                i++;
            }
            else if (i == a.Length || b[j] < a[i])
            {
                j++;
            }
            else
            {
                shared++;
                i++;
                j++;
            }

            total++;
        }

        return total == 0 ? 0 : (double)shared / total;
    }

    private static string NormalizeWords(string text)
    {
        var sb = new StringBuilder(text.Length);
        ForEachWord(text, word =>
        {
            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append(word.ToString().ToLowerInvariant());
        });
        return sb.ToString();
    }

    private static HashSet<ulong> Shingles(string text)
    {
        var set = new HashSet<ulong>();
        var window = new ulong[ShingleWords];
        var count = 0;
        ForEachWord(text, word =>
        {
            var h = 14695981039346656037UL;
            foreach (var c in word)
            {
                h = (h ^ char.ToLowerInvariant(c)) * 1099511628211UL;
            }

            window[count % ShingleWords] = h;
            count++;
            if (count < ShingleWords)
            {
                return;
            }

            var s = 0x9E3779B97F4A7C15UL;
            for (var k = 0; k < ShingleWords; k++)
            {
                s = Mix(s ^ window[(count + k) % ShingleWords]);
            }

            set.Add(s);
        });
        return set;
    }

    private static ulong Mix(ulong x)
    {
        x ^= x >> 33;
        x *= 0xFF51AFD7ED558CCDUL;
        x ^= x >> 33;
        x *= 0xC4CEB9FE1A85EC53UL;
        return x ^ (x >> 33);
    }

    private delegate void WordVisitor(ReadOnlySpan<char> word);

    private static void ForEachWord(string text, WordVisitor visit)
    {
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (!char.IsLetterOrDigit(c))
            {
                i++;
                continue;
            }

            var start = i++;
            if (!FocusLexicon.IsSpaceless(c))
            {
                while (i < text.Length
                    && (char.IsLetterOrDigit(text[i]) || char.GetUnicodeCategory(text[i]) is
                        System.Globalization.UnicodeCategory.NonSpacingMark
                        or System.Globalization.UnicodeCategory.SpacingCombiningMark)
                    && !FocusLexicon.IsSpaceless(text[i]))
                {
                    i++;
                }
            }

            visit(text.AsSpan(start, i - start));
        }
    }

    [GeneratedRegex(@"(\s+\{#[^}]*\}|\s+[#§]+|🔗)\s*$")]
    private static partial Regex AnchorSuffixRegex();

    [GeneratedRegex(@"\d+")]
    private static partial Regex DigitRunRegex();
}
