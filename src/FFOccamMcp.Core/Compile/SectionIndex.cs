using System.Text;
using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

public enum FocusMatchStatus
{
    Hit,
    Weak,
    Miss,
}

public sealed record SectionEntry(
    int Ordinal,
    int Level,
    string Heading,
    string NormalizedHeading,
    IReadOnlyList<string> AnchorIds,
    int Start,
    int Length,
    int ParentOrdinal,
    double LinkDensity,
    bool IsIndexLike,
    string Text,
    string Body);

public sealed record SectionScoreTrace(
    int Ordinal,
    string Anchor,
    int Score,
    IReadOnlyList<string> Reasons);

public sealed record FocusSelection(
    FocusMatchStatus Status,
    double Confidence,
    SectionEntry? Section,
    string? MatchedAnchor,
    IReadOnlyList<SectionScoreTrace> Trace,
    bool FragmentResolved);

/// <summary>A bounded structural index over the existing Markdown surface.</summary>
public sealed class SectionIndex
{
    private static readonly Regex HeadingPattern = new(
        @"^(#{1,6})\s+(.+?)\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex ExplicitAnchorPattern = new(
        @"\s*\{#([^}]+)\}\s*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex MarkdownLinkPattern = new(
        @"\[[^\]]+\]\([^)]+\)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private SectionIndex(IReadOnlyList<SectionEntry> sections) => Sections = sections;

    public IReadOnlyList<SectionEntry> Sections { get; }

    public static SectionIndex Build(string markdown)
    {
        if (string.IsNullOrEmpty(markdown))
        {
            return new SectionIndex([]);
        }

        var headings = new List<(int Start, int ContentStart, int Level, string Heading, string? ExplicitAnchor)>();
        foreach (var headingLine in MarkdownStructure.FindHeadings(markdown))
        {
            var match = HeadingPattern.Match(headingLine.Line.TrimStart());
            if (!match.Success)
            {
                continue;
            }

            var rawHeading = match.Groups[2].Value.Trim();
            var anchorMatch = ExplicitAnchorPattern.Match(rawHeading);
            var explicitAnchor = anchorMatch.Success ? NormalizeIdentity(anchorMatch.Groups[1].Value) : null;
            var heading = anchorMatch.Success ? rawHeading[..anchorMatch.Index].TrimEnd() : rawHeading;
            headings.Add((headingLine.Start, headingLine.ContentStart, match.Groups[1].Length, heading, explicitAnchor));
        }

        if (headings.Count == 0)
        {
            return new SectionIndex([
                CreateEntry(0, 0, "Document", "document", ["document"], 0, markdown.Length, -1, markdown, markdown)
            ]);
        }

        var entries = new List<SectionEntry>(headings.Count + 1);
        var reservedAnchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var heading in headings)
        {
            if (!string.IsNullOrEmpty(heading.ExplicitAnchor))
            {
                reservedAnchors.Add(heading.ExplicitAnchor);
            }
        }

        var usedAnchors = new HashSet<string>(StringComparer.Ordinal);
        if (headings[0].Start > 0)
        {
            var preamble = markdown[..headings[0].Start].Trim();
            if (preamble.Length > 0)
            {
                entries.Add(CreateEntry(0, 0, "Document", "document", ["document"], 0, headings[0].Start, -1, preamble, preamble));
            }
        }

        var parentStack = new Stack<(int Level, int Ordinal)>();
        for (var i = 0; i < headings.Count; i++)
        {
            var heading = headings[i];
            var end = i + 1 < headings.Count ? headings[i + 1].Start : markdown.Length;
            var text = markdown[heading.Start..end].Trim();
            var body = heading.ContentStart < end ? markdown[heading.ContentStart..end].Trim() : string.Empty;
            var baseAnchor = heading.ExplicitAnchor ?? Slugify(heading.Heading);
            if (string.IsNullOrEmpty(baseAnchor))
            {
                baseAnchor = $"section-{i + 1}";
            }

            var synthetic = AllocateAnchor(baseAnchor, reservedAnchors, usedAnchors, heading.ExplicitAnchor is not null);
            var anchors = heading.ExplicitAnchor is null || heading.ExplicitAnchor == synthetic
                ? new[] { synthetic }
                : new[] { heading.ExplicitAnchor, synthetic };

            while (parentStack.Count > 0 && parentStack.Peek().Level >= heading.Level)
            {
                parentStack.Pop();
            }
            var ordinal = entries.Count;
            var parent = parentStack.Count == 0 ? -1 : parentStack.Peek().Ordinal;
            entries.Add(CreateEntry(
                ordinal,
                heading.Level,
                heading.Heading,
                NormalizeText(heading.Heading),
                anchors,
                heading.Start,
                end - heading.Start,
                parent,
                text,
                body));
            parentStack.Push((heading.Level, ordinal));
        }

        return new SectionIndex(entries);
    }

    private static SectionEntry CreateEntry(
        int ordinal,
        int level,
        string heading,
        string normalizedHeading,
        IReadOnlyList<string> anchors,
        int start,
        int length,
        int parent,
        string text,
        string body)
    {
        var linkCharacters = MarkdownLinkPattern.Matches(body).Sum(match => match.Length);
        var density = body.Length == 0 ? 0 : Math.Min(1.0, linkCharacters / (double)body.Length);
        var normalized = normalizedHeading;
        var indexLike = normalized.Contains("table of contents", StringComparison.Ordinal)
            || normalized.Contains("contents", StringComparison.Ordinal)
            || normalized.EndsWith(" index", StringComparison.Ordinal)
            || normalized == "index"
            || density >= 0.35;
        return new SectionEntry(
            ordinal, level, heading, normalizedHeading, anchors, start, length, parent,
            Math.Round(density, 4), indexLike, text, body);
    }

    internal static string NormalizeIdentity(string value)
    {
        var trimmed = value.Trim().TrimStart('#');
        try
        {
            return Uri.UnescapeDataString(trimmed).ToLowerInvariant();
        }
        catch (UriFormatException)
        {
            return trimmed.ToLowerInvariant();
        }
    }

    internal static string NormalizeText(string value)
    {
        var builder = new StringBuilder(value.Length);
        var separating = false;
        var source = Utf16Boundary.DropUnpairedSurrogates(value);
        foreach (var c in source.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
        {
            if (IsTechTokenChar(c))
            {
                if (separating && builder.Length > 0)
                {
                    builder.Append(' ');
                }
                builder.Append(c);
                separating = false;
            }
            else
            {
                separating = true;
            }
        }
        return builder.ToString().Trim();
    }

    internal static string[] Tokenize(string value)
    {
        var normalized = NormalizeText(value);
        if (normalized.Length == 0)
        {
            return [];
        }

        return normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(HasLetterOrDigit)
            .ToArray();
    }

    private static bool IsTechTokenChar(char c) =>
        char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '+' or '#' or '/';

    private static bool HasLetterOrDigit(string token)
    {
        foreach (var c in token)
        {
            if (char.IsLetterOrDigit(c))
            {
                return true;
            }
        }

        return false;
    }

    private static string AllocateAnchor(
        string baseAnchor,
        HashSet<string> reservedAnchors,
        HashSet<string> usedAnchors,
        bool explicitAnchor)
    {
        if (explicitAnchor && usedAnchors.Add(baseAnchor))
        {
            return baseAnchor;
        }

        var candidate = baseAnchor;
        var suffix = 2;
        while (usedAnchors.Contains(candidate)
            || (!explicitAnchor && reservedAnchors.Contains(candidate)))
        {
            candidate = $"{baseAnchor}-{suffix}";
            suffix++;
        }

        usedAnchors.Add(candidate);
        return candidate;
    }

    private static string Slugify(string heading)
    {
        var normalized = NormalizeText(heading);
        return Regex.Replace(normalized, @"\s+", "-", RegexOptions.CultureInvariant);
    }
}

/// <summary>Deterministic local ranker over <see cref="SectionIndex"/>.</summary>
public static partial class SectionRanker
{
    public static FocusSelection Select(SectionIndex index, string? focusQuery, string? focusFragment = null)
    {
        var fragment = string.IsNullOrWhiteSpace(focusFragment)
            ? null
            : SectionIndex.NormalizeIdentity(focusFragment);
        var query = string.IsNullOrWhiteSpace(focusQuery) ? fragment : focusQuery.Trim();
        var normalizedQuery = SectionIndex.NormalizeText(query ?? string.Empty);
        var terms = SectionIndex.Tokenize(query ?? string.Empty)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var traces = new List<SectionScoreTrace>(index.Sections.Count);
        var maxHeadingHits = 0;
        foreach (var section in index.Sections)
        {
            var hits = terms.Count(term => ContainsTerm(section.NormalizedHeading, term) || ContainsPrefix(section.NormalizedHeading, term));
            if (hits > maxHeadingHits)
            {
                maxHeadingHits = hits;
            }
        }

        foreach (var section in index.Sections)
        {
            var reasons = new List<string>(8);
            var score = 0;
            var exactFragment = fragment is not null && section.AnchorIds.Contains(fragment, StringComparer.Ordinal);
            if (exactFragment)
            {
                score += 10_000;
                reasons.Add("exact_fragment");
            }
            if (normalizedQuery.Length > 0 && section.AnchorIds.Contains(SectionIndex.NormalizeIdentity(normalizedQuery), StringComparer.Ordinal))
            {
                score += 4_000;
                reasons.Add("exact_anchor");
            }
            if (normalizedQuery.Length > 0 && section.NormalizedHeading == normalizedQuery)
            {
                score += 2_500;
                reasons.Add("exact_heading");
            }

            var headingHits = terms.Count(term => ContainsTerm(section.NormalizedHeading, term));
            var headingPrefixes = terms.Count(term => !ContainsTerm(section.NormalizedHeading, term) && ContainsPrefix(section.NormalizedHeading, term));
            if (headingHits > 0 || headingPrefixes > 0)
            {
                score += headingHits * 350 + headingPrefixes * 180;
                reasons.Add($"heading_terms:{headingHits + headingPrefixes}/{terms.Length}");
                if (headingHits == terms.Length)
                {
                    score += 700;
                    reasons.Add("heading_coverage");
                }
            }

            var normalizedBody = SectionIndex.NormalizeText(section.Body);
            var bodyHits = terms.Count(term => ContainsTerm(normalizedBody, term) || ContainsPrefix(normalizedBody, term));
            if (bodyHits > 0)
            {
                score += bodyHits * 45;
                reasons.Add($"nearby_body_terms:{bodyHits}/{terms.Length}");
            }
            if (normalizedQuery.Length > 0 && ContainsPhrase(normalizedBody, normalizedQuery))
            {
                score += 160;
                reasons.Add("nearby_phrase");
            }
            if (HasDefinitionalAnswer(section.Body, terms))
            {
                // Prefer a specific definitional leaf without allowing repeated-term prose to
                // overtake a heading that covers the complete query.
                // A level-1 introduction must not outrank a heading that covers more query terms.
                // Nested definitional leaves keep the bonus even when a parent heading is broader.
                if (headingHits + headingPrefixes >= maxHeadingHits || section.Level > 1)
                {
                    score += 900 + Math.Min(300, section.Level * 50);
                    reasons.Add("definitional_answer");
                }
            }
            if (score > 0 && section.Body.Length >= 32 && section.LinkDensity < 0.35)
            {
                score += 80;
                reasons.Add("answer_body");
            }
            if (section.IsIndexLike)
            {
                score -= 3_000;
                reasons.Add("index_penalty");
            }

            traces.Add(new SectionScoreTrace(
                section.Ordinal,
                section.AnchorIds.FirstOrDefault() ?? string.Empty,
                score,
                reasons));
        }

        var ranked = traces.OrderByDescending(trace => trace.Score).ThenBy(trace => trace.Ordinal).ToArray();
        var winnerTrace = ranked.FirstOrDefault();
        if (winnerTrace is null || winnerTrace.Score <= 0)
        {
            return new FocusSelection(FocusMatchStatus.Miss, 0, null, null, ranked, false);
        }
        var winner = index.Sections.First(section => section.Ordinal == winnerTrace.Ordinal);
        var resolved = fragment is not null && winner.AnchorIds.Contains(fragment, StringComparer.Ordinal);
        var exact = resolved
            || winnerTrace.Reasons.Contains("exact_anchor", StringComparer.Ordinal)
            || winnerTrace.Reasons.Contains("exact_heading", StringComparer.Ordinal);
        var covered = winnerTrace.Reasons.Contains("heading_coverage", StringComparer.Ordinal);
        var strong = exact || covered;
        var confidence = exact ? 0.97 : covered ? 0.88 : 0.60;
        return new FocusSelection(
            strong ? FocusMatchStatus.Hit : FocusMatchStatus.Weak,
            confidence,
            winner,
            resolved ? fragment : winner.AnchorIds.FirstOrDefault(),
            ranked,
            resolved);
    }

    private static bool ContainsTerm(string normalizedText, string term)
    {
        foreach (var token in SectionIndex.Tokenize(normalizedText))
        {
            if (TokensMatch(token, term))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsPrefix(string normalizedText, string term)
    {
        // Prefix is a weaker fallback and stays off for short tokens such as API.
        if (term.Length < 4)
        {
            return false;
        }

        foreach (var token in SectionIndex.Tokenize(normalizedText))
        {
            if (token.Length > term.Length && token.StartsWith(term, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsPhrase(string normalizedText, string normalizedQuery)
    {
        var haystack = SectionIndex.Tokenize(normalizedText);
        var needle = SectionIndex.Tokenize(normalizedQuery);
        if (needle.Length == 0 || haystack.Length < needle.Length)
        {
            return false;
        }

        for (var i = 0; i <= haystack.Length - needle.Length; i++)
        {
            var matched = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (!TokensMatch(haystack[i + j], needle[j]))
                {
                    matched = false;
                    break;
                }
            }

            if (matched)
            {
                return true;
            }
        }

        return false;
    }

    private static bool TokensMatch(string token, string term)
    {
        if (token.Equals(term, StringComparison.Ordinal))
        {
            return true;
        }

        // A dotted or slashed identifier still names its segments: `map` matches
        // `array.prototype.map`, while `C++` stays one token and does not match `C`.
        foreach (var segment in token.Split(['.', '/'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (segment.Equals(term, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // Keep deterministic English plural tolerance, but only on a whole token.
        return PluralStem(token) is { } tokenStem && tokenStem.Equals(term, StringComparison.Ordinal)
            || PluralStem(term) is { } termStem && termStem.Equals(token, StringComparison.Ordinal);
    }

    private static string? PluralStem(string value) =>
        value.Length > 4 && value.EndsWith('s') ? value[..^1] : null;

    private static bool HasDefinitionalAnswer(string body, IReadOnlyList<string> terms)
    {
        var lower = body.ToLowerInvariant();
        string[] connectors = [" is any ", " is a ", " is an ", " refers to ", " is defined as "];
        foreach (var connector in connectors)
        {
            var at = lower.IndexOf(connector, StringComparison.Ordinal);
            while (at >= 0)
            {
                var subjectStart = Math.Max(0, at - 48);
                var subject = SectionIndex.NormalizeText(lower[subjectStart..at]);
                if (terms.Any(term => ContainsTerm(subject, term)))
                {
                    return true;
                }

                at = lower.IndexOf(connector, at + connector.Length, StringComparison.Ordinal);
            }
        }

        return false;
    }
}
