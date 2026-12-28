using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

public static partial class TokenBudget
{
    private const string SandwichMarker = "\n\n…\n\n";

    public static (string Text, bool Truncated, string? Strategy) Apply(
        string text,
        int? maxTokens,
        string? focusQuery = null,
        string? focusFragment = null)
    {
        if (maxTokens is null)
        {
            return (text, false, null);
        }

        if (TokenEstimator.Estimate(text) <= maxTokens.Value)
        {
            return (text, false, null);
        }

        if (!string.IsNullOrWhiteSpace(focusQuery) || !string.IsNullOrWhiteSpace(focusFragment))
        {
            var focused = TruncateFocusCentered(text, maxTokens.Value, focusQuery ?? focusFragment!, focusFragment);
            if (!string.IsNullOrWhiteSpace(focused))
            {
                return (focused, true, "focus_window");
            }

            var sandwich = TruncateSandwichSafe(text, maxTokens.Value, SandwichMarker, 0.55, 0.40);
            return (sandwich.Text, true, sandwich.Strategy);
        }

        var head = TruncateHeadSafe(text, maxTokens.Value);
        return (head, true, "head_safe");
    }

    internal static string TruncateFocusCentered(
        string text,
        int maxTokens,
        string focusQuery,
        string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(focusQuery))
        {
            return string.Empty;
        }

        var anchor = TryExtractDefinitionalAnchorParagraph(text, focusQuery);

        var index = SectionIndex.Build(text);
        var selection = SectionRanker.Select(index, focusQuery, focusFragment);
        if (selection.Section is null)
        {
            var fallback = anchor is null ? string.Empty : FitWithDefinitionalAnchor(anchor, string.Empty);
            var filled = FocusRetention.PreferDefinition(
                text,
                FocusRetention.Fill(text, fallback, maxTokens, focusQuery, focusFragment),
                maxTokens,
                focusQuery,
                focusFragment);
            return FocusRetention.PreferBestAnswer(text, filled, maxTokens, focusQuery, focusFragment);
        }

        var ancestors = AncestorHeadingPrefix(index, selection.Section);
        var selected = selection.Section.Text;
        anchor = anchor is not null && selected.Contains(anchor, StringComparison.Ordinal)
            ? anchor
            : null;
        var ancestorTokens = ancestors.Length == 0 ? 0 : TokenEstimator.Estimate(ancestors) + 2;
        var bodyBudget = anchor is null
            ? maxTokens
            : Math.Max(96, maxTokens - TokenEstimator.Estimate(anchor) - 6);
        bodyBudget = Math.Max(32, bodyBudget - ancestorTokens);
        var body = TokenEstimator.Estimate(selected) <= bodyBudget
            ? selected
            : TruncateSectionFocusAware(selected, bodyBudget, focusQuery, focusFragment);
        if (body.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal))
        {
            return FocusRetention.PreferBestAnswer(
                text,
                FocusRetention.PreferDefinition(text, body, maxTokens, focusQuery, focusFragment),
                maxTokens,
                focusQuery,
                focusFragment);
        }

        var result = FitWithDefinitionalAnchor(anchor, body);
        if (ancestors.Length > 0 && !result.StartsWith(ancestors, StringComparison.Ordinal))
        {
            result = ancestors + "\n\n" + result;
        }

        if (TokenEstimator.Estimate(result) > maxTokens)
        {
            result = FocusRetention.Shrink(result, maxTokens, focusQuery, focusFragment);
        }

        result = FocusRetention.Fill(text, result, maxTokens, focusQuery, focusFragment);
        result = FocusRetention.PreferDefinition(text, result, maxTokens, focusQuery, focusFragment);
        result = FocusRetention.PreferBestAnswer(text, result, maxTokens, focusQuery, focusFragment);
        var unchosenCount = selection.Trace.Count(trace =>
            trace.Score > 0 && trace.Ordinal != selection.Section.Ordinal);
        if (unchosenCount == 0)
        {
            return result;
        }

        var marker = $"\n\n<!-- SNIP: {unchosenCount} unchosen (reason: budget_exceeded) -->";
        if (TokenEstimator.Estimate(result + marker) <= maxTokens)
        {
            return result + marker;
        }

        // A filled answer can sit after the opening window. Keep it even when the
        // omission comment no longer fits; the compiler still returns a manifest.
        if (TokenEstimator.Estimate(result) <= maxTokens)
        {
            return result;
        }

        // Do not split a protected answer merely to make room for an omission comment.
        // The compiler also returns a machine-readable omission manifest.
        var minimum = AnswerUnitSelector.Select(selection.Section, focusQuery, focusFragment);
        if (minimum?.EvidenceKind is "instruction" or "definition") return result;

        var shrunk = FocusRetention.Shrink(result, maxTokens, focusQuery, focusFragment);
        return TokenEstimator.Estimate(shrunk) <= maxTokens ? shrunk : TruncateHeadSafe(shrunk, maxTokens);
    }

    private static string AncestorHeadingPrefix(SectionIndex index, SectionEntry section)
    {
        var lines = new List<string>();
        var parent = section.ParentOrdinal;
        while (parent >= 0 && parent < index.Sections.Count)
        {
            var entry = index.Sections[parent];
            if (entry.Level > 0 && !string.IsNullOrWhiteSpace(entry.Heading))
            {
                lines.Add($"{new string('#', Math.Clamp(entry.Level, 1, 6))} {entry.Heading}");
            }

            parent = entry.ParentOrdinal;
        }

        lines.Reverse();
        return string.Join("\n\n", lines);
    }

    private static int ScoreSection(string section, string focusQuery)
    {
        var heading = section.Split('\n', 2)[0];
        var headingLower = heading.ToLowerInvariant();
        var terms = FocusMatcher.Tokenize(focusQuery);
        var score = 0;

        if (FocusMatcher.MatchesMarkdown(section, focusQuery))
        {
            score = 10;
            // A section whose heading names the queried concept is more on-topic than one that only
            // mentions it in passing.
            score += terms.Count(term => headingLower.Contains(term, StringComparison.Ordinal));

            // Leaf headings (###) are usually the most specific match for a concept.
            if (heading.StartsWith("### ", StringComparison.Ordinal))
            {
                score += 3;
            }
        }
        else if (FocusMatcher.MatchesMarkdown(heading, focusQuery))
        {
            score = 2;
        }

        // A section that both matches the query AND reads definitionally ("X is a…", "X refers to…")
        // is the best answer to a "what is <concept>" focus. Reward it generically — no per-topic
        // keyword — enough to lift a real definition above sibling sections that merely mention the
        // term. The stronger boost applies when the definition's subject is itself the queried term.
        if (score > 0 && WantsDefinitionalFocus(focusQuery) && ContainsDefinitionalProse(section))
        {
            score += DefinitionSubjectMatchesQuery(section.ToLowerInvariant(), terms) ? 12 : 4;
        }

        return score;
    }

    // Generic definitional connectors — the shapes an English definition takes ("X is a…",
    // "X refers to…"). Replaces the old per-concept keyword list that named "closure" literally.
    private static readonly string[] DefinitionalConnectors =
        [" is any ", " is a ", " is an ", " is the ", " are the ", " refers to ", " is defined as "];

    // Any real topical focus query may have a definition worth preserving; whether a given block is
    // actually a definition is decided by ContainsDefinitionalProse / the anchor finder, not by a
    // hardcoded concept list. Gate only on the query carrying a usable content term.
    private static bool WantsDefinitionalFocus(string focusQuery) =>
        FocusMatcher.Tokenize(focusQuery).Any(term => term.Length >= 4);

    private static bool ContainsDefinitionalProse(string section) =>
        DefinitionalConnectors.Any(c => section.Contains(c, StringComparison.OrdinalIgnoreCase));

    // True when a definitional sentence's subject is (a stem of) a queried term — i.e. the text
    // defines the thing the user asked about, not merely some other term in a matching section.
    private static bool DefinitionSubjectMatchesQuery(string lowerText, List<string> terms)
    {
        foreach (var connector in DefinitionalConnectors)
        {
            var at = lowerText.IndexOf(connector, StringComparison.Ordinal);
            while (at >= 0)
            {
                var windowStart = Math.Max(0, at - 40);
                var window = lowerText[windowStart..at];
                if (terms.Any(term => term.Length >= 4 && LooseContains(window, term)))
                {
                    return true;
                }

                at = lowerText.IndexOf(connector, at + connector.Length, StringComparison.Ordinal);
            }
        }

        return false;
    }

    // Substring match tolerant of a single trailing English plural 's' on the query term, so a query
    // for "closures"/"functions" still matches prose that says "closure"/"function". Language-neutral
    // scripts fall back to the plain substring test.
    private static bool LooseContains(string lowerText, string term)
    {
        if (lowerText.Contains(term, StringComparison.Ordinal))
        {
            return true;
        }

        return term.Length > 4 && term.EndsWith('s')
            && lowerText.Contains(term[..^1], StringComparison.Ordinal);
    }

    internal static string PreserveDefinitionalAnchor(
        string sourceMarkdown,
        string compiledMarkdown,
        int? maxTokens,
        string? focusQuery,
        string? focusFragment = null)
    {
        if (maxTokens is null || (string.IsNullOrWhiteSpace(focusQuery) && string.IsNullOrWhiteSpace(focusFragment)))
        {
            return compiledMarkdown;
        }

        // An option or directive definition already answers the query. Prepending a
        // different paragraph that only looks definitional would push that answer out.
        if (FocusRetention.ContainsDefinitionUnit(compiledMarkdown, focusQuery, focusFragment))
        {
            return TokenEstimator.Estimate(compiledMarkdown) <= maxTokens.Value
                ? compiledMarkdown
                : FocusRetention.Shrink(compiledMarkdown, maxTokens.Value, focusQuery, focusFragment);
        }

        var anchor = string.IsNullOrWhiteSpace(focusQuery)
            ? null
            : TryExtractDefinitionalAnchorParagraph(sourceMarkdown, focusQuery);
        if (anchor is null)
        {
            // No anchor found — but still enforce token budget without dropping a late focused answer.
            if (TokenEstimator.Estimate(compiledMarkdown) > maxTokens.Value)
            {
                return FocusRetention.Shrink(compiledMarkdown, maxTokens.Value, focusQuery, focusFragment);
            }
            return compiledMarkdown;
        }
        var fitted = FitWithDefinitionalAnchor(anchor, compiledMarkdown);
        return TokenEstimator.Estimate(fitted) <= maxTokens.Value
            ? fitted
            : FocusRetention.Shrink(fitted, maxTokens.Value, focusQuery, focusFragment);
    }

    /// <summary>
    /// A budget window can keep a paragraph or code block after its section headings were dropped.
    /// Put back that block's heading chain when the result still fits the cap.
    /// </summary>
    internal static string RestoreHeadingsForRetainedAnchor(
        string sourceMarkdown,
        string compiledMarkdown,
        int? maxTokens)
    {
        if (string.IsNullOrWhiteSpace(sourceMarkdown) || string.IsNullOrWhiteSpace(compiledMarkdown))
        {
            return compiledMarkdown;
        }

        var anchor = FirstRetainedBlock(compiledMarkdown);
        if (anchor is null)
        {
            return compiledMarkdown;
        }

        var index = SectionIndex.Build(sourceMarkdown);
        SectionEntry? owner = null;
        foreach (var section in index.Sections)
        {
            if (section.Level <= 0 || !section.Text.Contains(anchor, StringComparison.Ordinal))
            {
                continue;
            }

            if (owner is null || section.Level >= owner.Level)
            {
                owner = section;
            }
        }

        if (owner is null)
        {
            return compiledMarkdown;
        }

        var headings = new List<string>();
        var parent = owner.ParentOrdinal;
        while (parent >= 0 && parent < index.Sections.Count)
        {
            var entry = index.Sections[parent];
            if (entry.Level > 0 && !string.IsNullOrWhiteSpace(entry.Heading))
            {
                headings.Add($"{new string('#', Math.Clamp(entry.Level, 1, 6))} {entry.Heading}");
            }

            parent = entry.ParentOrdinal;
        }

        headings.Reverse();
        headings.Add($"{new string('#', Math.Clamp(owner.Level, 1, 6))} {owner.Heading}");

        var body = compiledMarkdown;
        foreach (var heading in headings)
        {
            body = RemoveHeadingLine(body, heading);
        }

        var restored = string.Join("\n\n", headings) + "\n\n" + body.Trim();
        if (maxTokens is int cap && TokenEstimator.Estimate(restored) > cap)
        {
            return compiledMarkdown;
        }

        return restored;
    }

    private static string? FirstRetainedBlock(string markdown)
    {
        foreach (var block in markdown.Split("\n\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (block.StartsWith('#') || block.StartsWith("<!-- SNIP:", StringComparison.Ordinal))
            {
                continue;
            }

            if (block.Length >= 24)
            {
                return block;
            }
        }

        return null;
    }

    private static string RemoveHeadingLine(string markdown, string heading)
    {
        var lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var kept = lines.Where(line => !string.Equals(line.Trim(), heading, StringComparison.Ordinal));
        return string.Join('\n', kept).Trim();
    }

    private static string? TryExtractDefinitionalAnchorParagraph(string text, string focusQuery)
    {
        var terms = FocusMatcher.Tokenize(focusQuery).Where(t => t.Length >= 4).ToList();
        if (terms.Count == 0)
        {
            return null;
        }

        // The best anchor is the paragraph that both mentions a queried term and reads as a
        // definition. Score by how many query terms it carries, with a bonus when the definition's
        // subject is the queried term itself; keep the strongest. Replaces the old literal search
        // for "a closure is any piece of source code" (one MDN golden case).
        string? best = null;
        var bestScore = 0;
        foreach (var para in SplitParagraphs(text))
        {
            if (!ContainsDefinitionalProse(para))
            {
                continue;
            }

            var lower = para.ToLowerInvariant();
            var termHits = terms.Count(term => LooseContains(lower, term));
            if (termHits == 0)
            {
                continue;
            }

            var score = (termHits * 2) + (DefinitionSubjectMatchesQuery(lower, terms) ? 5 : 0);
            if (score > bestScore)
            {
                bestScore = score;
                best = para.Trim();
            }
        }

        return best;
    }

    private static IEnumerable<string> SplitParagraphs(string text) =>
        text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => p.Trim())
            .Where(p => p.Length > 0);

    // True when the chosen body already contains the anchor's opening sentence, so prepending the
    // anchor would duplicate it. Generic replacement for the old literal "any piece of source code"
    // check.
    private static bool AnchorAlreadyPresent(string body, string? anchor)
    {
        if (string.IsNullOrWhiteSpace(body) || string.IsNullOrWhiteSpace(anchor))
        {
            return false;
        }

        var probe = FirstSentence(anchor);
        return probe.Length >= 16 && body.Contains(probe, StringComparison.OrdinalIgnoreCase);
    }

    private static string FirstSentence(string text)
    {
        var trimmed = text.Trim();
        var dot = trimmed.IndexOf(". ", StringComparison.Ordinal);
        var end = dot >= 16 ? dot : Math.Min(trimmed.Length, 80);
        return trimmed[..end];
    }

    private static string FitWithDefinitionalAnchor(string? anchor, string body)
    {
        if (string.IsNullOrWhiteSpace(anchor))
        {
            return body ?? string.Empty;
        }

        if (AnchorAlreadyPresent(body, anchor))
        {
            return body;
        }

        return string.IsNullOrWhiteSpace(body) ? anchor : $"{anchor}\n\n{body}";
    }

    internal static string TruncateSectionFocusAware(
        string section,
        int maxTokens,
        string focusQuery,
        string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(section) || maxTokens <= 0)
        {
            return string.Empty;
        }

        if (TokenEstimator.Estimate(section) <= maxTokens)
        {
            return section;
        }

        var localIndex = SectionIndex.Build(section);
        var localSection = localIndex.Sections.FirstOrDefault();
        var minimum = localSection is null ? null : AnswerUnitSelector.Select(localSection, focusQuery, focusFragment);
        if (minimum?.EvidenceKind == "instruction" && minimum.Tokens > maxTokens)
        {
            const string marker = "<!-- SNIP: instruction omitted (reason: budget_exceeded) -->";
            return TokenEstimator.Estimate(marker) <= maxTokens ? marker : string.Empty;
        }
        if (minimum is not null && minimum.Tokens <= maxTokens)
        {
            var protectedBlocks = AnswerUnitSelector.SplitBlocks(minimum.Text);
            var extras = AnswerUnitSelector.SplitBlocks(section)
                .Where(block => !protectedBlocks.Contains(block, StringComparer.Ordinal))
                .Select((block, ordinal) => new
                {
                    Text = block,
                    Ordinal = ordinal,
                    Score = ScoreBodyBlock(block, focusQuery, WantsDefinitionalFocus(focusQuery),
                        block.StartsWith("```", StringComparison.Ordinal)),
                })
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Ordinal);
            var retained = new List<string>(protectedBlocks);
            foreach (var extra in extras)
            {
                var trial = string.Join("\n\n", retained.Append(extra.Text));
                if (TokenEstimator.Estimate(trial) <= maxTokens)
                {
                    retained.Add(extra.Text);
                }
            }
            return string.Join("\n\n", retained);
        }

        var definitional = WantsDefinitionalFocus(focusQuery);
        var lines = section.Split('\n');
        var headingLines = new List<string>();
        var bodyBlocks = new List<(string Text, int Score)>();

        var block = new List<string>();
        void FlushBlock()
        {
            if (block.Count == 0)
            {
                return;
            }

            var text = string.Join('\n', block).Trim();
            block.Clear();
            if (text.Length == 0)
            {
                return;
            }

            if (text.StartsWith('#'))
            {
                headingLines.Add(text);
                return;
            }

            var isCode = text.StartsWith("```", StringComparison.Ordinal);
            var score = ScoreBodyBlock(text, focusQuery, definitional, isCode);
            bodyBlocks.Add((text, score));
        }

        foreach (var line in lines)
        {
            if (line.StartsWith("```", StringComparison.Ordinal) && block.Count > 0
                && block[0].StartsWith("```", StringComparison.Ordinal))
            {
                block.Add(line);
                FlushBlock();
                continue;
            }

            if (line.StartsWith("```", StringComparison.Ordinal))
            {
                FlushBlock();
            }

            block.Add(line);
            if (line.StartsWith("```", StringComparison.Ordinal) && block.Count > 1)
            {
                FlushBlock();
            }
        }

        FlushBlock();

        var ordered = bodyBlocks.OrderByDescending(b => b.Score).ToList();
        var result = new List<string>(headingLines);
        foreach (var (text, _) in ordered)
        {
            var trial = string.Join("\n\n", result.Append(text));
            if (TokenEstimator.Estimate(trial) <= maxTokens)
            {
                result.Add(text);
            }
        }

        if (result.Count > headingLines.Count)
        {
            return string.Join("\n\n", result);
        }

        var definitionalBlock = ordered.FirstOrDefault(b => b.Score >= 8).Text;
        if (!string.IsNullOrEmpty(definitionalBlock))
        {
            var withHeading = string.Join("\n\n", headingLines.Append(definitionalBlock));
            if (TokenEstimator.Estimate(withHeading) <= maxTokens)
            {
                return withHeading;
            }

            return FocusRetention.Shrink(withHeading, maxTokens, focusQuery, focusFragment);
        }

        return FocusRetention.Shrink(section, maxTokens, focusQuery, focusFragment);
    }

    private static int ScoreBodyBlock(string text, string focusQuery, bool definitionalFocus, bool isCode)
    {
        if (isCode)
        {
            return definitionalFocus ? 0 : 3;
        }

        var score = FocusMatcher.MatchesMarkdown(text, focusQuery) ? 6 : 0;
        score += FocusRetention.Score(text, focusQuery);

        // Generic definitional-shape boost (no per-topic literal). A block that states what the
        // concept *is* outranks sibling prose that only mentions it.
        if (text.Contains(" is any ", StringComparison.OrdinalIgnoreCase))
        {
            score += 10;
        }
        else if (text.Contains(" is a ", StringComparison.OrdinalIgnoreCase)
                 || text.Contains(" is an ", StringComparison.OrdinalIgnoreCase))
        {
            score += 6;
        }
        else if (text.Contains(" refers to ", StringComparison.OrdinalIgnoreCase)
                 || text.Contains(" is defined as ", StringComparison.OrdinalIgnoreCase))
        {
            score += 5;
        }

        return score;
    }

    private static List<string> SplitMarkdownSections(string text)
    {
        var sections = new List<string>();
        var current = new List<string>();
        foreach (var line in text.Split('\n'))
        {
            if ((line.StartsWith("## ", StringComparison.Ordinal) || line.StartsWith("### ", StringComparison.Ordinal))
                && current.Count > 0)
            {
                sections.Add(string.Join('\n', current).Trim());
                current = [line];
                continue;
            }

            current.Add(line);
        }

        if (current.Count > 0)
        {
            sections.Add(string.Join('\n', current).Trim());
        }

        return sections.Where(section => section.Length > 0).ToList();
    }

    private const string HeadSafeSnipMarker = "\n\n<!-- SNIP: tail (reason: head_safe) -->";

    internal static string TruncateHeadSafe(string text, int maxTokens)
    {
        if (string.IsNullOrEmpty(text) || maxTokens <= 0)
        {
            return string.Empty;
        }

        var snipMarkerTokens = TokenEstimator.Estimate(HeadSafeSnipMarker);
        // Script-aware char budget (not maxTokens*4): a CJK/Cyrillic body is far denser than ASCII,
        // so the flat inverse over-kept several times the token budget on non-Latin pages.
        var maxChars = TokenEstimator.CharBudgetForTokens(text, Math.Max(1, maxTokens - snipMarkerTokens));
        if (text.Length <= maxChars)
        {
            return text;
        }

        var cut = FindSafeCutIndex(text, maxChars, fromStart: true);
        return text[..cut].TrimEnd() + HeadSafeSnipMarker;
    }

    internal static (string Text, string Strategy) TruncateSandwichSafe(
        string text,
        int maxTokens,
        string marker,
        double headRatio,
        double tailRatio)
    {
        if (string.IsNullOrEmpty(text) || maxTokens <= 0)
        {
            return (string.Empty, "head_safe");
        }

        if (TokenEstimator.Estimate(text) <= maxTokens)
        {
            return (text, "sandwich");
        }

        // Split the token budget (minus the marker we ACTUALLY insert) between head and tail by ratio,
        // then convert each share to a character count with the script-aware walker — a flat
        // maxTokens*4 char budget over-kept non-Latin text several-fold. The SandwichMarker ("\n\n…\n\n")
        // is swapped for a much longer HTML SNIP comment, so its own tokens are reserved here.
        var snipMarker = marker == SandwichMarker ? "\n\n<!-- SNIP: middle (reason: budget_exceeded) -->\n\n" : marker;
        var markerTokens = TokenEstimator.Estimate(snipMarker);
        var contentTokens = Math.Max(1, maxTokens - markerTokens);
        var headTokens = Math.Max(1, (int)Math.Floor(contentTokens * headRatio));
        var tailTokens = Math.Max(0, (int)Math.Floor(contentTokens * tailRatio));
        if (headTokens + tailTokens > contentTokens)
        {
            tailTokens = Math.Max(0, contentTokens - headTokens);
        }

        var headChars = TokenEstimator.CharBudgetForTokens(text, headTokens);
        var tailChars = tailTokens > 0 ? TokenEstimator.CharBudgetForTokensFromEnd(text, tailTokens) : 0;

        var headCut = FindSafeCutIndex(text, Math.Min(headChars, text.Length), fromStart: true);
        var headText = text[..headCut];

        var tailStartPreferred = Math.Max(headCut, text.Length - tailChars);
        var tailStart = FindSafeCutIndex(text, tailStartPreferred, fromStart: false);
        if (tailStart <= headCut)
        {
            return (TruncateHeadSafe(text, maxTokens), "head_safe");
        }

        var tailText = text[tailStart..].TrimStart('\n');
        var sandwich = headText.TrimEnd() + snipMarker + tailText;
        if (TokenEstimator.Estimate(sandwich) <= maxTokens)
        {
            return (sandwich, "sandwich");
        }

        // A link-boundary shift can keep a long URL past the budget. Drop those links and mark the hole.
        var withoutLinks = DropMarkdownLinks(sandwich);
        if (TokenEstimator.Estimate(withoutLinks) <= maxTokens)
        {
            return (withoutLinks, "sandwich");
        }

        return (TruncateHeadSafe(text, maxTokens), "head_safe");
    }

    private static string DropMarkdownLinks(string text)
    {
        return MarkdownLinkDropPattern().Replace(text, "$1 <!-- SNIP: link omitted -->");
    }

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkdownLinkDropPattern();

    private static int FindSafeCutIndex(string text, int preferredIndex, bool fromStart)
    {
        if (text.Length == 0)
        {
            return 0;
        }

        var cut = Math.Clamp(preferredIndex, 1, text.Length);
        if (fromStart)
        {
            var lastNewline = text.LastIndexOf('\n', cut - 1);
            if (lastNewline > cut / 2)
            {
                cut = lastNewline;
            }
        }
        else
        {
            var nextNewline = text.IndexOf('\n', cut);
            if (nextNewline >= 0 && nextNewline < text.Length - 1 && nextNewline <= cut + 64)
            {
                cut = nextNewline + 1;
            }
        }

        cut = AdjustForWordBoundary(text, cut);
        cut = AdjustForMarkdownLink(text, cut);
        cut = AdjustForUrlParenthesis(text, cut);
        cut = Math.Clamp(cut, 1, text.Length);
        if (fromStart)
        {
            var prefix = Utf16Boundary.PrefixLength(text, cut);
            if (prefix > 0)
            {
                return prefix;
            }

            return text.Length >= 2 && char.IsSurrogatePair(text, 0) ? 2 : Math.Min(1, text.Length);
        }

        return Utf16Boundary.SuffixStart(text, cut);
    }

    private static int AdjustForUrlParenthesis(string text, int cut)
    {
        if (cut <= 0 || cut >= text.Length)
        {
            return cut;
        }

        var scanStart = Math.Max(0, cut - 240);
        var open = text.LastIndexOf('(', cut - 1);
        while (open >= scanStart)
        {
            if (open + 1 < text.Length)
            {
                var slice = text.AsSpan(open + 1, Math.Min(8, text.Length - open - 1));
                if (slice.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    || slice.StartsWith("/en", StringComparison.OrdinalIgnoreCase))
                {
                    var close = text.IndexOf(')', open + 1);
                    if (close >= 0 && cut > open && cut < close)
                    {
                        return open;
                    }
                }
            }

            if (open == 0)
            {
                break;
            }

            open = text.LastIndexOf('(', open - 1);
        }

        return cut;
    }

    private static int AdjustForWordBoundary(string text, int cut)
    {
        if (cut <= 0 || cut >= text.Length)
        {
            return cut;
        }

        if (char.IsLetterOrDigit(text[cut - 1]) && char.IsLetterOrDigit(text[cut]))
        {
            var lastSpace = text.LastIndexOf(' ', cut - 1);
            if (lastSpace > cut / 2)
            {
                return lastSpace;
            }
        }

        return cut;
    }

    private static int AdjustForMarkdownLink(string text, int cut)
    {
        for (var scan = Math.Min(cut, text.Length - 1); scan >= Math.Max(0, cut - 240); scan--)
        {
            if (text[scan] != '[')
            {
                continue;
            }

            var linkEnd = FindMarkdownLinkEnd(text, scan);
            if (linkEnd > cut)
            {
                return scan;
            }

            break;
        }

        return cut;
    }

    private static int FindMarkdownLinkEnd(string text, int openBracket)
    {
        var closeBracket = text.IndexOf(']', openBracket + 1);
        if (closeBracket < 0 || closeBracket + 1 >= text.Length || text[closeBracket + 1] != '(')
        {
            return openBracket;
        }

        var closeParen = text.IndexOf(')', closeBracket + 2);
        return closeParen >= 0 ? closeParen + 1 : openBracket;
    }
}
