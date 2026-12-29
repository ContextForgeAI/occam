using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

/// <summary>
/// Keeps a focused budget window on the answering definition, option, or directive.
/// A heading match or an index table that only lists the identifier is not the answer.
/// </summary>
internal static partial class FocusRetention
{
    private static readonly HashSet<string> Stopwords = new(StringComparer.Ordinal)
    {
        "what", "does", "the", "how", "why", "who", "whom", "this", "that", "with", "from",
        "into", "your", "did", "are", "was", "were", "been", "have", "has", "had", "will",
        "would", "can", "could", "should", "about", "which", "when", "where", "than", "then",
        "them", "they", "their", "there", "these", "those", "and", "for", "not", "but", "you",
        "что", "как", "это", "для", "или", "при", "про",
        "делает", "создаёт", "создает", "возвращает", "означает",
        "return", "returns", "create", "creates",
        "statement", "method", "function", "operator", "command", "clause",
    };

    public static IReadOnlyList<string> DistinctiveTerms(string? focusQuery, string? focusFragment = null)
    {
        var terms = new List<string>();
        void Add(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (var term in FocusMatcher.Tokenize(raw))
            {
                if (!Stopwords.Contains(term) && !terms.Contains(term, StringComparer.Ordinal))
                {
                    terms.Add(term);
                }
            }
        }

        Add(focusQuery);
        Add(focusFragment);
        foreach (var identifier in Identifiers(focusQuery, focusFragment))
        {
            Add(identifier.Replace('_', ' ').Replace('-', ' '));
            foreach (var term in FocusMatcher.Tokenize(identifier.Replace('_', ' ').Replace('-', ' ').Replace('.', ' ')))
            {
                // A method name such as `then` is a stopword in ordinary English and still
                // the subject of "What does Promise then return".
                if (!terms.Contains(term, StringComparer.Ordinal))
                {
                    terms.Add(term);
                }
            }
        }

        return terms;
    }

    public static IReadOnlyList<string> Identifiers(string? focusQuery, string? focusFragment = null)
    {
        var found = new List<string>();
        void Collect(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            foreach (Match match in IdentifierRegex().Matches(raw))
            {
                var value = match.Value.TrimStart('-').ToLowerInvariant();
                if (value.Length >= 3 && !found.Contains(value, StringComparer.Ordinal))
                {
                    found.Add(value);
                }
            }

            foreach (Match match in TypeMethodRegex().Matches(raw))
            {
                var method = match.Groups[2].Value.ToLowerInvariant();
                if (method.Length >= 3
                    && Stopwords.Contains(method)
                    && !found.Contains(method, StringComparer.Ordinal))
                {
                    found.Add(method);
                }
            }
        }

        Collect(focusQuery);
        Collect(focusFragment);
        return found;
    }

    public static int Score(string block, string? focusQuery, string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(block) || IsIndexTable(block))
        {
            return 0;
        }

        var identifiers = Identifiers(focusQuery, focusFragment);
        var score = 0;
        if (identifiers.Any(id => IsDefinitionBlock(block, id) || IsOptionLabel(block, id)))
        {
            score += 40;
        }

        foreach (var term in DistinctiveTerms(focusQuery, focusFragment))
        {
            if (FocusMatcher.MatchesMarkdown(block, term) || ContainsIdentifierSegment(block, term))
            {
                score += 8;
            }
        }

        if (score > 0
            && !IsExampleBlock(block)
            && !block.TrimStart().StartsWith('#'))
        {
            score += 12;
        }

        return score;
    }

    public static int[] ScoreAll(
        IReadOnlyList<string> blocks,
        string? focusQuery,
        string? focusFragment = null)
    {
        var scores = new int[blocks.Count];
        for (var i = 0; i < blocks.Count; i++)
        {
            scores[i] = Score(blocks[i], focusQuery, focusFragment);
        }

        var identifiers = Identifiers(focusQuery, focusFragment);
        for (var i = 0; i < blocks.Count - 1; i++)
        {
            if (!identifiers.Any(id =>
                    IsDefinitionBlock(blocks[i], id)
                    || IsOptionLabel(blocks[i], id)
                    || IsSignatureLabel(blocks[i], id)
                    || IsIdentifierHeading(blocks[i], id)))
            {
                continue;
            }

            var follow = NextProseIndex(blocks, i);
            if (follow < 0)
            {
                continue;
            }

            // The definition after `--amend` or a Syntax table often does not repeat the identifier.
            scores[follow] = Math.Max(scores[follow], scores[i] + 8);
        }

        return scores;
    }

    public static MinimumAnswerUnit? FindDefinitionUnit(
        IReadOnlyList<string> blocks,
        string heading,
        string? focusQuery,
        string? focusFragment = null)
    {
        var identifiers = Identifiers(focusQuery, focusFragment);
        if (identifiers.Count == 0 || blocks.Count == 0)
        {
            return null;
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            if (IsIndexTable(blocks[i]))
            {
                continue;
            }

            foreach (var identifier in identifiers)
            {
                if (!IsDefinitionBlock(blocks[i], identifier)
                    && !IsOptionLabel(blocks[i], identifier)
                    && !IsSignatureLabel(blocks[i], identifier)
                    && !IsIdentifierHeading(blocks[i], identifier))
                {
                    continue;
                }

                var parts = new List<string> { heading };
                if (i > 0 && blocks[i - 1].Length <= 80 && !blocks[i - 1].StartsWith('#'))
                {
                    parts.Add(blocks[i - 1]);
                }

                parts.Add(blocks[i]);
                var follow = NextAnswerIndex(blocks, i);
                if (follow < 0 || !IsAnswerCandidate(blocks[follow]))
                {
                    continue;
                }

                if (IsIdentifierHeading(blocks[i], identifier)
                    && Score(blocks[follow], focusQuery, focusFragment) <= 0
                    && !FocusMatcher.MatchesMarkdown(blocks[follow], identifier))
                {
                    continue;
                }

                parts.Add(blocks[follow]);

                var text = string.Join("\n\n", parts.Where(part => !string.IsNullOrWhiteSpace(part)).Distinct(StringComparer.Ordinal));
                return new MinimumAnswerUnit(text, TokenEstimator.Estimate(text), "definition");
            }
        }

        return null;
    }

    public static string Fill(
        string source,
        string kept,
        int maxTokens,
        string? focusQuery,
        string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(source) || maxTokens <= 0)
        {
            return kept;
        }

        // An oversized instruction stays an honest omission when that instruction
        // is the answer. A different focused fact can still be recovered.
        if (kept.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal))
        {
            if (OmittedInstructionAnswersQuery(source, focusQuery, focusFragment))
            {
                return kept;
            }

            kept = string.Empty;
        }

        var blocks = AnswerUnitSelector.SplitBlocks(source);
        var scores = ScoreAll(blocks, focusQuery, focusFragment);
        var unit = FindDefinitionUnit(blocks, string.Empty, focusQuery, focusFragment);
        var unitBlocks = unit is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(AnswerUnitSelector.SplitBlocks(unit.Text), StringComparer.Ordinal);
        var returnAnswer = FindPreferredReturnAnswerIndex(blocks, focusQuery, focusFragment);
        if (returnAnswer >= 0)
        {
            unitBlocks.Add(blocks[returnAnswer]);
        }

        var working = kept;
        if (returnAnswer >= 0)
        {
            working = TryKeep(source, working, blocks[returnAnswer], scores, unitBlocks, maxTokens, focusQuery, focusFragment);
            var returnFollow = FindReturnValueFollowIndex(blocks, focusQuery, focusFragment).Follow;
            if (returnFollow >= 0 && returnFollow != returnAnswer)
            {
                var heading = PreviousHeading(blocks, returnFollow);
                if (!string.IsNullOrWhiteSpace(heading))
                {
                    working = TryKeep(source, working, heading, scores, unitBlocks, maxTokens, focusQuery, focusFragment);
                }

                working = TryKeep(source, working, blocks[returnFollow], scores, unitBlocks, maxTokens, focusQuery, focusFragment);
            }
        }

        if (unit is not null)
        {
            foreach (var part in AnswerUnitSelector.SplitBlocks(unit.Text))
            {
                working = TryKeep(source, working, part, scores, unitBlocks, maxTokens, focusQuery, focusFragment);
            }
        }

        var candidates = blocks
            .Select((text, ordinal) => new { Text = text, Ordinal = ordinal, Score = scores[ordinal] })
            .Where(item => item.Score > 0 && !ContainsBlock(working, item.Text))
            .OrderByDescending(item => item.Score)
            .ThenBy(item => item.Ordinal)
            .ToList();

        foreach (var candidate in candidates)
        {
            if (IsDanglingIntroduction(blocks, candidate.Text, working))
            {
                continue;
            }

            working = TryKeep(source, working, candidate.Text, scores, unitBlocks, maxTokens, focusQuery, focusFragment);
        }

        return DropDanglingIntroductions(working);
    }

    private static bool IsDanglingIntroduction(IReadOnlyList<string> sourceBlocks, string candidate, string kept)
    {
        if (candidate.Length > 80 || !candidate.TrimEnd().EndsWith(':'))
        {
            return false;
        }

        var index = -1;
        for (var i = 0; i < sourceBlocks.Count; i++)
        {
            if (sourceBlocks[i].Equals(candidate, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }

        if (index < 0 || index + 1 >= sourceBlocks.Count || !InstructionDependencies.IsInstruction(sourceBlocks[index + 1]))
        {
            return false;
        }

        return !ContainsBlock(kept, sourceBlocks[index + 1]);
    }

    private static string DropDanglingIntroductions(string text)
    {
        var blocks = AnswerUnitSelector.SplitBlocks(text);
        var kept = new List<string>();
        for (var i = 0; i < blocks.Count; i++)
        {
            var block = blocks[i];
            if (block.Length <= 80
                && block.TrimEnd().EndsWith(':')
                && (i + 1 >= blocks.Count || !InstructionDependencies.IsInstruction(blocks[i + 1])))
            {
                continue;
            }

            kept.Add(block);
        }

        return kept.Count == 0 ? text : string.Join("\n\n", kept);
    }

    public static string Shrink(string text, int maxTokens, string? focusQuery, string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(text) || TokenEstimator.Estimate(text) <= maxTokens)
        {
            return text;
        }

        var blocks = AnswerUnitSelector.SplitBlocks(text);
        var scores = ScoreAll(blocks, focusQuery, focusFragment);
        var unit = FindDefinitionUnit(blocks, string.Empty, focusQuery, focusFragment);
        var unitBlocks = unit is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : new HashSet<string>(AnswerUnitSelector.SplitBlocks(unit.Text), StringComparer.Ordinal);
        var returnAnswer = FindPreferredReturnAnswerIndex(blocks, focusQuery, focusFragment);
        if (returnAnswer >= 0)
        {
            unitBlocks.Add(blocks[returnAnswer]);
        }
        else if (QueryAsksWhatIsReturned(focusQuery) || QueryAsksWhatIsReturned(focusFragment))
        {
            var identifiers = Identifiers(focusQuery, focusFragment);
            foreach (var block in blocks)
            {
                if (IsAnswerCandidate(block) && identifiers.Any(identifier => StatesMethodReturn(block, identifier)))
                {
                    unitBlocks.Add(block);
                }
            }
        }

        var ranked = blocks
            .Select((block, ordinal) => new
            {
                Text = block,
                Ordinal = ordinal,
                Rank = unitBlocks.Contains(block) ? 3 : scores[ordinal] > 0 ? 2 : block.StartsWith('#') ? 1 : 0,
                Score = scores[ordinal],
            })
            .OrderByDescending(item => item.Rank)
            .ThenByDescending(item => item.Score)
            .ThenBy(item => item.Ordinal)
            .ToList();

        var chosen = new List<(int Ordinal, string Text)>();
        foreach (var item in ranked)
        {
            var trial = chosen.Append((item.Ordinal, item.Text)).OrderBy(entry => entry.Ordinal).Select(entry => entry.Text);
            if (TokenEstimator.Estimate(string.Join("\n\n", trial)) <= maxTokens)
            {
                chosen.Add((item.Ordinal, item.Text));
                continue;
            }

            if (item.Score <= 0 && item.Rank < 2)
            {
                continue;
            }

            var used = chosen.Count == 0
                ? 0
                : TokenEstimator.Estimate(string.Join("\n\n", chosen.OrderBy(entry => entry.Ordinal).Select(entry => entry.Text)));
            var remaining = maxTokens - used;
            if (remaining < 24)
            {
                continue;
            }

            var prefix = TokenBudget.TruncateHeadSafe(item.Text, remaining);
            if (string.IsNullOrWhiteSpace(prefix))
            {
                continue;
            }

            var partial = chosen.Append((Ordinal: item.Ordinal, Text: prefix)).OrderBy(entry => entry.Ordinal).Select(entry => entry.Text);
            if (TokenEstimator.Estimate(string.Join("\n\n", partial)) <= maxTokens)
            {
                chosen.Add((item.Ordinal, prefix));
            }
        }

        return chosen.Count == 0
            ? TokenBudget.TruncateHeadSafe(text, maxTokens)
            : string.Join("\n\n", chosen.OrderBy(item => item.Ordinal).Select(item => item.Text));
    }

    public static bool IsIndexTable(string block)
    {
        if (!block.TrimStart().StartsWith('|'))
        {
            return false;
        }

        var identifiers = IdentifierRegex().Matches(block)
            .Select(match => match.Value.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .Count();
        return identifiers >= 8;
    }

    public static string PreferDefinition(
        string source,
        string kept,
        int maxTokens,
        string? focusQuery,
        string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(source) || maxTokens <= 0)
        {
            return kept;
        }

        var unit = FindDefinitionUnit(AnswerUnitSelector.SplitBlocks(source), string.Empty, focusQuery, focusFragment);
        if (unit is null)
        {
            return kept;
        }

        var answer = AnswerUnitSelector.SplitBlocks(unit.Text).LastOrDefault(block => !block.StartsWith('#') && !block.TrimStart().StartsWith('|'));
        if (answer is not null
            && !string.IsNullOrWhiteSpace(kept)
            && kept.Contains(answer, StringComparison.Ordinal)
            && TokenEstimator.Estimate(kept) <= maxTokens)
        {
            return kept;
        }

        if (kept.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal))
        {
            kept = string.Empty;
        }

        if (unit.Tokens <= maxTokens)
        {
            var filled = Fill(source, kept, maxTokens, focusQuery, focusFragment);
            if (answer is not null && filled.Contains(answer, StringComparison.Ordinal)
                && TokenEstimator.Estimate(filled) <= maxTokens)
            {
                return filled;
            }

            var merged = string.IsNullOrWhiteSpace(kept) ? unit.Text : kept.TrimEnd() + "\n\n" + unit.Text;
            return TokenEstimator.Estimate(merged) <= maxTokens
                ? merged
                : Shrink(merged, maxTokens, focusQuery, focusFragment);
        }

        // Tight budget: keep the opening of the definition instead of later mentions of the same flag.
        if (string.IsNullOrWhiteSpace(kept) || TokenEstimator.Estimate(kept) > maxTokens / 2)
        {
            return TokenBudget.TruncateHeadSafe(unit.Text, maxTokens);
        }

        var room = Math.Max(24, maxTokens - TokenEstimator.Estimate(kept) - 2);
        var prefix = TokenBudget.TruncateHeadSafe(unit.Text, room);
        var combined = kept.TrimEnd() + "\n\n" + prefix;
        return TokenEstimator.Estimate(combined) <= maxTokens
            ? combined
            : TokenBudget.TruncateHeadSafe(unit.Text, maxTokens);
    }

    public static bool ContainsDefinitionUnit(
        string text,
        string? focusQuery,
        string? focusFragment = null)
    {
        var unit = FindDefinitionUnit(AnswerUnitSelector.SplitBlocks(text), string.Empty, focusQuery, focusFragment);
        if (unit is null)
        {
            return false;
        }

        return AnswerUnitSelector.SplitBlocks(unit.Text)
            .Where(block => !block.StartsWith('#'))
            .All(block => text.Contains(block, StringComparison.Ordinal));
    }

    private static string TryKeep(
        string source,
        string kept,
        string candidate,
        int[] sourceScores,
        HashSet<string> unitBlocks,
        int maxTokens,
        string? focusQuery,
        string? focusFragment)
    {
        if (ContainsBlock(kept, candidate))
        {
            return kept;
        }

        var trial = string.IsNullOrWhiteSpace(kept) ? candidate : kept.TrimEnd() + "\n\n" + candidate;
        if (TokenEstimator.Estimate(trial) <= maxTokens)
        {
            return trial;
        }

        var candidateScore = ScoreCandidate(source, candidate, sourceScores);
        var reduced = EvictLowerScored(source, kept, candidate, candidateScore, unitBlocks, maxTokens, focusQuery, focusFragment);
        trial = string.IsNullOrWhiteSpace(reduced) ? candidate : reduced.TrimEnd() + "\n\n" + candidate;
        if (TokenEstimator.Estimate(trial) <= maxTokens)
        {
            return trial;
        }

        // A higher-scoring answer can replace a full window that only mentions the topic.
        if (TokenEstimator.Estimate(candidate) <= maxTokens
            && candidateScore > BestKeptScore(source, kept, sourceScores, unitBlocks))
        {
            return candidate;
        }

        return kept;
    }

    private static int ScoreCandidate(string source, string candidate, int[] sourceScores)
    {
        var blocks = AnswerUnitSelector.SplitBlocks(source);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Equals(candidate, StringComparison.Ordinal))
            {
                return sourceScores[i];
            }
        }

        return 0;
    }

    public static string PreferBestAnswer(
        string source,
        string kept,
        int maxTokens,
        string? focusQuery,
        string? focusFragment = null)
    {
        if (string.IsNullOrWhiteSpace(source) || maxTokens <= 0)
        {
            return kept;
        }

        if (kept.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal))
        {
            if (OmittedInstructionAnswersQuery(source, focusQuery, focusFragment))
            {
                return kept;
            }

            kept = string.Empty;
        }

        var blocks = AnswerUnitSelector.SplitBlocks(source);
        var preferredReturn = FindPreferredReturnAnswerIndex(blocks, focusQuery, focusFragment);
        if (preferredReturn < 0
            && ContainsDefinitionUnit(kept, focusQuery, focusFragment)
            && TokenEstimator.Estimate(kept) <= maxTokens)
        {
            return kept;
        }

        if (blocks.Count == 0)
        {
            return kept;
        }

        if (preferredReturn >= 0
            && !string.IsNullOrWhiteSpace(kept)
            && kept.Contains(blocks[preferredReturn], StringComparison.Ordinal)
            && TokenEstimator.Estimate(kept) <= maxTokens)
        {
            return kept;
        }

        var scores = ScoreAll(blocks, focusQuery, focusFragment);
        var terms = DistinctiveTerms(focusQuery, focusFragment);
        var primary = ChoosePrimaryTerm(focusQuery, terms);
        var unit = FindDefinitionUnit(blocks, string.Empty, focusQuery, focusFragment);
        var best = preferredReturn >= 0
            ? preferredReturn
            : FindPreferredAnswerIndex(blocks, scores, primary, unit);
        if (best < 0)
        {
            var bestPrimary = false;
            for (var i = 0; i < blocks.Count; i++)
            {
                if (!IsAnswerCandidate(blocks[i]) || scores[i] <= 0)
                {
                    continue;
                }

                var primaryHit = primary is not null
                    && (FocusMatcher.MatchesMarkdown(blocks[i], primary) || ContainsIdentifierSegment(blocks[i], primary));
                if (best < 0
                    || (primaryHit && !bestPrimary)
                    || (primaryHit == bestPrimary && i < best))
                {
                    best = i;
                    bestPrimary = primaryHit;
                }
            }
        }

        if (best < 0)
        {
            return kept;
        }

        var answer = blocks[best];
        if (!string.IsNullOrWhiteSpace(kept)
            && kept.Contains(answer, StringComparison.Ordinal)
            && TokenEstimator.Estimate(kept) <= maxTokens)
        {
            return kept;
        }

        var lead = FirstSentence(answer);
        if (TokenEstimator.Estimate(answer) > maxTokens)
        {
            if (!string.IsNullOrWhiteSpace(kept)
                && lead.Length >= 16
                && kept.Contains(lead, StringComparison.OrdinalIgnoreCase)
                && TokenEstimator.Estimate(kept) <= maxTokens)
            {
                return kept;
            }

            var heading = PreviousHeading(blocks, best);
            var prefixSource = string.IsNullOrWhiteSpace(heading) ? answer : heading + "\n\n" + answer;
            var truncated = TokenBudget.TruncateHeadSafe(prefixSource, maxTokens);
            var oversize = lead.Length >= 16 && truncated.Contains(lead[..Math.Min(24, lead.Length)], StringComparison.OrdinalIgnoreCase)
                ? truncated
                : TokenBudget.TruncateHeadSafe(answer, maxTokens);
            return oversize;
        }

        var merged = string.IsNullOrWhiteSpace(kept)
            || kept.Contains("instruction omitted (reason: budget_exceeded)", StringComparison.Ordinal)
            ? answer
            : kept.TrimEnd() + "\n\n" + answer;
        if (TokenEstimator.Estimate(merged) <= maxTokens)
        {
            var dropped = DropDanglingIntroductions(merged);
            return dropped;
        }

        var shrunk = Shrink(merged, maxTokens, focusQuery, focusFragment);
        var chosen = shrunk.Contains(answer, StringComparison.Ordinal) && TokenEstimator.Estimate(shrunk) <= maxTokens
            ? DropDanglingIntroductions(shrunk)
            : answer;
        return chosen;
    }

    private static bool OmittedInstructionAnswersQuery(string source, string? focusQuery, string? focusFragment)
    {
        var terms = DistinctiveTerms(focusQuery, focusFragment);
        if (terms.Count == 0)
        {
            return true;
        }

        var blocks = AnswerUnitSelector.SplitBlocks(source);
        var scores = ScoreAll(blocks, focusQuery, focusFragment);
        var proseBest = 0;
        var instructionBest = 0;
        var instructionBlocks = new HashSet<int>();
        foreach (var (start, end) in InstructionDependencies.Groups(blocks))
        {
            for (var i = start; i <= end; i++)
            {
                instructionBlocks.Add(i);
                instructionBest = Math.Max(instructionBest, scores[i]);
            }
        }

        for (var i = 0; i < blocks.Count; i++)
        {
            if (!instructionBlocks.Contains(i) && IsAnswerCandidate(blocks[i]))
            {
                proseBest = Math.Max(proseBest, scores[i]);
            }
        }

        if (FindDefinitionUnit(blocks, string.Empty, focusQuery, focusFragment) is not null)
        {
            return false;
        }

        return instructionBest > 0 && instructionBest >= proseBest;
    }

    private static string? ChoosePrimaryTerm(string? focusQuery, IReadOnlyList<string> terms)
    {
        if (!string.IsNullOrWhiteSpace(focusQuery))
        {
            foreach (var raw in focusQuery.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var token = raw.Trim('`', '"', '\'', ',', '.', '?', '!');
                if (token.Length >= 3 && token.All(ch => !char.IsLetter(ch) || char.IsUpper(ch)) && token.Any(char.IsLetter))
                {
                    return token.ToLowerInvariant();
                }
            }
        }

        return terms.Count == 0 ? null : terms[^1];
    }

    private static bool IsAnswerCandidate(string block) =>
        !block.StartsWith('#')
        && !IsExampleBlock(block)
        && !IsIndexTable(block);

    private static bool IsExampleBlock(string block)
    {
        var trimmed = block.TrimStart().TrimStart('\\');
        return trimmed.StartsWith("```", StringComparison.Ordinal)
            || trimmed.StartsWith("~~~", StringComparison.Ordinal)
            || trimmed.StartsWith(">>>", StringComparison.Ordinal)
            || trimmed.StartsWith("...", StringComparison.Ordinal)
            || trimmed.StartsWith("const ", StringComparison.Ordinal)
            || trimmed.StartsWith("let ", StringComparison.Ordinal)
            || trimmed.StartsWith("var ", StringComparison.Ordinal)
            || trimmed.Contains(" => ", StringComparison.Ordinal);
    }

    private static int FindPreferredAnswerIndex(
        IReadOnlyList<string> blocks,
        int[] scores,
        string? primary,
        MinimumAnswerUnit? unit)
    {
        if (unit is not null)
        {
            var unitBlocks = AnswerUnitSelector.SplitBlocks(unit.Text);
            for (var i = blocks.Count - 1; i >= 0; i--)
            {
                if (IsAnswerCandidate(blocks[i]) && unitBlocks.Contains(blocks[i], StringComparer.Ordinal))
                {
                    return i;
                }
            }
        }

        var chosen = -1;
        var chosenPrimary = false;
        if (primary is not null)
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                if (!IsAnswerCandidate(blocks[i]) || scores[i] <= 0)
                {
                    continue;
                }

                var primaryHit = FocusMatcher.MatchesMarkdown(blocks[i], primary)
                    || ContainsIdentifierSegment(blocks[i], primary);
                if (chosen < 0
                    || (primaryHit && !chosenPrimary)
                    || (primaryHit == chosenPrimary && i < chosen))
                {
                    chosen = i;
                    chosenPrimary = primaryHit;
                }
            }
        }

        if (primary is not null
            && (chosen < 0 || !HeadingMatches(PreviousHeading(blocks, chosen), primary)))
        {
            for (var i = 0; i < blocks.Count; i++)
            {
                if (!blocks[i].StartsWith('#') || !HeadingMatches(blocks[i], primary))
                {
                    continue;
                }

                var follow = NextAnswerIndex(blocks, i);
                if (follow > i
                    && IsAnswerCandidate(blocks[follow])
                    && scores[follow] > 0
                    && (chosen < 0 || scores[follow] >= scores[chosen]))
                {
                    return follow;
                }
            }
        }

        return chosen;
    }

    private static bool HeadingMatches(string heading, string primary) =>
        !string.IsNullOrWhiteSpace(heading)
        && (FocusMatcher.MatchesMarkdown(heading, primary) || ContainsIdentifierSegment(heading, primary));

    private static string FirstSentence(string text)
    {
        var trimmed = text.Trim();
        var dot = trimmed.IndexOf(". ", StringComparison.Ordinal);
        var end = dot >= 16 ? dot : Math.Min(trimmed.Length, 80);
        return trimmed[..end];
    }

    private static string PreviousHeading(IReadOnlyList<string> blocks, int index)
    {
        for (var i = index - 1; i >= 0; i--)
        {
            if (blocks[i].StartsWith('#'))
            {
                return blocks[i];
            }
        }

        return string.Empty;
    }

    private static int BestKeptScore(
        string source,
        string kept,
        int[] sourceScores,
        HashSet<string> unitBlocks)
    {
        var best = 0;
        foreach (var block in AnswerUnitSelector.SplitBlocks(kept))
        {
            if (unitBlocks.Contains(block) || block.StartsWith('#') || block.TrimEnd().EndsWith(':'))
            {
                continue;
            }

            best = Math.Max(best, ScoreCandidate(source, block, sourceScores));
        }

        return best;
    }

    private static int SourceOrdinal(string source, string block)
    {
        var blocks = AnswerUnitSelector.SplitBlocks(source);
        for (var i = 0; i < blocks.Count; i++)
        {
            if (blocks[i].Equals(block, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }

    private static string EvictLowerScored(
        string source,
        string kept,
        string candidate,
        int candidateScore,
        HashSet<string> unitBlocks,
        int maxTokens,
        string? focusQuery,
        string? focusFragment)
    {
        var blocks = AnswerUnitSelector.SplitBlocks(kept);
        var scores = ScoreAll(blocks, focusQuery, focusFragment);
        var candidateOrdinal = SourceOrdinal(source, candidate);
        var removable = blocks
            .Select((text, ordinal) => new
            {
                Ordinal = ordinal,
                SourceOrdinal = SourceOrdinal(source, text),
                Score = unitBlocks.Contains(text) || text.Equals(candidate, StringComparison.Ordinal)
                    ? int.MaxValue
                    : text.StartsWith('#') || text.TrimEnd().EndsWith(':') ? 0 : scores[ordinal],
            })
            .Where(item => item.Score < candidateScore
                || (item.Score == candidateScore
                    && candidateOrdinal >= 0
                    && (item.SourceOrdinal < 0 || item.SourceOrdinal > candidateOrdinal)))
            .OrderBy(item => item.Score)
            .ThenByDescending(item => item.Ordinal)
            .ToList();

        var removed = new HashSet<int>();
        foreach (var block in removable)
        {
            removed.Add(block.Ordinal);
            var reduced = string.Join("\n\n", blocks.Where((_, ordinal) => !removed.Contains(ordinal)));
            if (TokenEstimator.Estimate(reduced) < maxTokens)
            {
                return reduced;
            }
        }

        return kept;
    }

    private static int NextAnswerIndex(IReadOnlyList<string> blocks, int index)
    {
        var startLevel = HeadingLevel(blocks[index]);
        for (var i = index + 1; i < blocks.Count; i++)
        {
            var level = HeadingLevel(blocks[i]);
            if (level > 0)
            {
                if (startLevel > 0 && level <= startLevel)
                {
                    return -1;
                }

                continue;
            }

            if (IsIndexTable(blocks[i])
                || blocks[i].TrimStart().StartsWith('|')
                || blocks[i].StartsWith("<!--", StringComparison.Ordinal)
                || IsExampleBlock(blocks[i])
                || IsLeadInLabel(blocks[i]))
            {
                continue;
            }

            return i;
        }

        return -1;
    }

    private static int HeadingLevel(string block)
    {
        if (!block.StartsWith('#'))
        {
            return 0;
        }

        var level = 0;
        while (level < block.Length && block[level] == '#')
        {
            level++;
        }

        return level;
    }

    private static int NextProseIndex(IReadOnlyList<string> blocks, int index)
    {
        for (var i = index + 1; i < blocks.Count; i++)
        {
            if (blocks[i].StartsWith('#'))
            {
                return -1;
            }

            if (IsIndexTable(blocks[i])
                || blocks[i].TrimStart().StartsWith('|')
                || blocks[i].StartsWith("<!--", StringComparison.Ordinal)
                || IsExampleBlock(blocks[i])
                || IsLeadInLabel(blocks[i]))
            {
                continue;
            }

            return i;
        }

        return -1;
    }

    private static bool ContainsBlock(string kept, string block) =>
        !string.IsNullOrWhiteSpace(kept)
        && kept.Contains(block, StringComparison.Ordinal);

    private static bool IsDefinitionBlock(string block, string identifier)
    {
        if (!ContainsIdentifier(block, identifier))
        {
            return false;
        }

        var trimmed = block.TrimStart();
        return trimmed.StartsWith("| Syntax:", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("|Syntax:", StringComparison.OrdinalIgnoreCase)
            || (trimmed.StartsWith('|') && ContainsIdentifier(block, identifier) && !IsIndexTable(block));
    }

    private static bool IsOptionLabel(string block, string identifier)
    {
        var visible = block.Replace("`", string.Empty, StringComparison.Ordinal).Trim();
        return visible.Equals("--" + identifier, StringComparison.OrdinalIgnoreCase)
            || visible.Equals(identifier, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSignatureLabel(string block, string identifier)
    {
        if (IsExampleBlock(block) || block.StartsWith('#'))
        {
            return false;
        }

        var visible = block.Replace("`", string.Empty, StringComparison.Ordinal).TrimStart();
        if (!visible.StartsWith(identifier, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return visible.Length == identifier.Length
            || visible[identifier.Length] is '(' or '[' or '<' or ' ' or '_' or '*';
    }

    private static bool IsIdentifierHeading(string block, string identifier) =>
        block.StartsWith('#') && ContainsIdentifier(block, identifier);

    private static bool IsLeadInLabel(string block)
    {
        var trimmed = block.Trim();
        if (trimmed.StartsWith("Added in", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("Returns:", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("History", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Parameters", StringComparison.OrdinalIgnoreCase)
            || trimmed.Equals("Note", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var lines = trimmed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length > 0 && lines.All(line => line.StartsWith('*') || line.StartsWith('-') || line.StartsWith("Returns:", StringComparison.OrdinalIgnoreCase)))
        {
            return true;
        }

        if (trimmed.StartsWith('*') && trimmed.Length <= 160 && !trimmed.Contains(". ", StringComparison.Ordinal))
        {
            return true;
        }

        return trimmed.StartsWith('[') && trimmed.Contains("](", StringComparison.Ordinal) && trimmed.Length <= 160;
    }

    private static bool ContainsIdentifier(string block, string identifier)
    {
        var hyphen = identifier.Replace('_', '-');
        return IdentifierTokenRegex(identifier).IsMatch(block)
            || (!hyphen.Equals(identifier, StringComparison.Ordinal) && IdentifierTokenRegex(hyphen).IsMatch(block));
    }

    private static Regex IdentifierTokenRegex(string identifier) =>
        new($@"(?<![\p{{L}}\p{{N}}_]){Regex.Escape(identifier)}(?![\p{{L}}\p{{N}}_-])",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static bool ContainsIdentifierSegment(string block, string term)
    {
        foreach (var token in SectionIndex.Tokenize(block))
        {
            foreach (var segment in token.Split(['.', '/', '_', '-'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment.Equals(term, StringComparison.Ordinal))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static int FindPreferredReturnAnswerIndex(
        IReadOnlyList<string> blocks,
        string? focusQuery,
        string? focusFragment)
    {
        if (!QueryAsksWhatIsReturned(focusQuery) && !QueryAsksWhatIsReturned(focusFragment))
        {
            return -1;
        }

        var (returnFollow, scopeEnd) = FindReturnValueFollowIndex(blocks, focusQuery, focusFragment);
        if (returnFollow < 0)
        {
            return -1;
        }

        var identifiers = Identifiers(focusQuery, focusFragment);
        if (identifiers.Any(identifier => StatesMethodReturn(blocks[returnFollow], identifier)))
        {
            return returnFollow;
        }

        var later = FindLaterMethodReturnIndex(blocks, returnFollow, scopeEnd, identifiers);
        return later >= 0 ? later : returnFollow;
    }

    /// <summary>
    /// The Return value answer for the asked method. On a page with several, only the section
    /// whose enclosing headings name that method qualifies, and the scope ends with that owner.
    /// </summary>
    private static (int Follow, int ScopeEnd) FindReturnValueFollowIndex(
        IReadOnlyList<string> blocks,
        string? focusQuery,
        string? focusFragment)
    {
        var candidates = new List<(int Heading, int Follow, List<int> Owners)>();
        for (var i = 0; i < blocks.Count; i++)
        {
            if (!IsReturnValueHeading(blocks[i]))
            {
                continue;
            }

            var follow = NextAnswerIndex(blocks, i);
            if (follow > i && IsAnswerCandidate(blocks[follow]))
            {
                candidates.Add((i, follow, EnclosingHeadings(blocks, i)));
            }
        }

        if (candidates.Count == 0)
        {
            return (-1, blocks.Count);
        }

        if (candidates.Count == 1)
        {
            return (candidates[0].Follow, blocks.Count);
        }

        var terms = DistinctiveTerms(focusQuery, focusFragment)
            .Where(term => !ContainsReturnVerb(term) && term is not ("value" or "method" or "function"))
            .ToList();
        var scores = new double[candidates.Count];
        var owners = candidates.Select(c => c.Owners.Count > 0 ? c.Owners[0] : -1).ToArray();
        var ownerDepth = Enumerable.Repeat(int.MaxValue, candidates.Count).ToArray();
        foreach (var term in terms)
        {
            var depths = candidates
                .Select(c => c.Owners.FindIndex(owner => HeadingNames(blocks[owner], term)))
                .ToArray();
            var hits = depths.Count(depth => depth >= 0);
            if (hits == 0 || hits == candidates.Count)
            {
                continue;
            }

            for (var c = 0; c < candidates.Count; c++)
            {
                if (depths[c] < 0)
                {
                    continue;
                }

                scores[c] += 1.0 / hits;
                if (depths[c] < ownerDepth[c])
                {
                    ownerDepth[c] = depths[c];
                    owners[c] = candidates[c].Owners[depths[c]];
                }
            }
        }

        var best = Array.IndexOf(scores, scores.Max());
        if (scores[best] <= 0)
        {
            return (-1, blocks.Count);
        }

        var level = HeadingLevel(blocks[owners[best]]);
        var end = candidates[best].Follow + 1;
        while (end < blocks.Count && (HeadingLevel(blocks[end]) is var next && (next == 0 || next > level)))
        {
            end++;
        }

        return (candidates[best].Follow, end);
    }

    /// <summary>Headings above <paramref name="index"/>, nearest first.</summary>
    private static List<int> EnclosingHeadings(IReadOnlyList<string> blocks, int index)
    {
        var owners = new List<int>();
        var level = HeadingLevel(blocks[index]);
        for (var i = index - 1; i >= 0 && level > 1; i--)
        {
            var outer = HeadingLevel(blocks[i]);
            if (outer > 0 && outer < level)
            {
                owners.Add(i);
                level = outer;
            }
        }

        return owners;
    }

    private static bool HeadingNames(string heading, string term) =>
        ContainsIdentifier(MarkdownLinkRegex().Replace(heading, "$1"), term);

    private static int FindLaterMethodReturnIndex(
        IReadOnlyList<string> blocks,
        int returnFollow,
        int scopeEnd,
        IReadOnlyList<string> identifiers)
    {
        if (identifiers.Count == 0)
        {
            return -1;
        }

        for (var i = returnFollow + 1; i < scopeEnd; i++)
        {
            if (!IsAnswerCandidate(blocks[i]))
            {
                continue;
            }

            if (identifiers.Any(identifier => StatesMethodReturn(blocks[i], identifier)))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool QueryAsksWhatIsReturned(string? query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return false;
        }

        foreach (var raw in query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = raw.Trim('`', '"', '\'', ',', '.', '?', '!').ToLowerInvariant();
            if (token is "return" or "returns" or "возвращает")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsReturnValueHeading(string block)
    {
        if (!block.StartsWith('#'))
        {
            return false;
        }

        var visible = MarkdownLinkRegex().Replace(block, "$1");
        visible = visible.TrimStart('#').Trim().ToLowerInvariant();
        return visible is "return value" or "returns" or "возвращаемое значение"
            || visible.StartsWith("return value", StringComparison.Ordinal);
    }

    private static bool StatesMethodReturn(string block, string identifier)
    {
        var visible = block.Replace("`", string.Empty, StringComparison.Ordinal)
            .Replace("*", string.Empty, StringComparison.Ordinal)
            .TrimStart();
        if (!ContainsIdentifier(visible, identifier) || !ContainsReturnVerb(visible))
        {
            return false;
        }

        return visible.StartsWith(identifier, StringComparison.OrdinalIgnoreCase)
            || visible.StartsWith("the " + identifier, StringComparison.OrdinalIgnoreCase)
            || visible.StartsWith(identifier + "()", StringComparison.OrdinalIgnoreCase)
            || visible.StartsWith("the " + identifier + "()", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool ContainsReturnVerb(string text) => ReturnVerbRegex().IsMatch(text);

    // Whole words only: returnValue, return_code, and nonreturning are not the verb.
    [GeneratedRegex(@"(?<![\p{L}\p{N}_])(?:return(?:s|ed|ing)?|возвраща(?:ет|ют|ется|ются|ть|я)|возвращаем(?:ое|ый|ая|ого)|возврат(?:ит|ят))(?![\p{L}\p{N}_])", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex ReturnVerbRegex();

    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")]
    private static partial Regex MarkdownLinkRegex();

    [GeneratedRegex(@"\b([A-Z][A-Za-z0-9_]*)\s+([a-z][a-z0-9_]{2,})\b", RegexOptions.CultureInvariant)]
    private static partial Regex TypeMethodRegex();

    [GeneratedRegex(@"--[\p{L}\p{N}][\p{L}\p{N}-]*|[\p{L}\p{N}]+(?:_[\p{L}\p{N}]+)+|[\p{L}\p{N}_]+(?:\.[\p{L}\p{N}_]+)+", RegexOptions.CultureInvariant)]
    private static partial Regex IdentifierRegex();
}
