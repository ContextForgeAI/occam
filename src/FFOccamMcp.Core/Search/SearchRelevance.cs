using System.Text;

namespace OccamMcp.Core.Search;

/// <summary>
/// Drops SERP hits that do not cover the query. A page about one common word
/// is not a hit for a multi-term question.
/// </summary>
internal static class SearchRelevance
{
    private static readonly HashSet<string> WeakRetryTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "year", "out", "movie", "sport", "time", "first", "long", "deep", "known", "normal", "old", "keys", "most",
    };

    private static readonly HashSet<string> Superlatives = new(StringComparer.OrdinalIgnoreCase)
    {
        "largest", "longest", "smallest", "highest", "deepest", "oldest", "rarest", "biggest", "shortest",
    };

    private static readonly HashSet<string> LeadingSkip = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "is", "of", "in", "on", "to", "did", "do",
    };

    private static readonly HashSet<string> Stopwords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "are", "was", "were", "what", "who", "how", "why", "when", "where",
        "which", "with", "from", "that", "this", "than", "then", "them", "they", "their", "there",
        "been", "being", "have", "has", "had", "not", "but", "all", "any", "its", "into", "about",
        "does", "did", "many", "much", "between", "versus", "difference", "plays", "play", "played",
        "stand", "stands", "mean", "means", "called",
        "wrote", "write", "written", "writes", "created", "create", "creates",
        "caused", "cause", "causes", "directed", "direct", "directs",
        "won", "win", "wins", "founded", "founding", "painted", "paint",
        "composed", "compose", "produced", "produce", "invented", "invent",
        "discovered", "discover", "come", "came",
    };

    public static IReadOnlyList<SearchResultItem> Filter(string query, IReadOnlyList<SearchResultItem> results)
    {
        var terms = DistinctiveTerms(query);
        if (results.Count == 0)
        {
            return results;
        }

        var dropDictionary = !IsDefinitionQuery(query);
        if (terms.Count == 0 && !dropDictionary)
        {
            return results;
        }

        var kept = new List<SearchResultItem>(results.Count);
        foreach (var item in results)
        {
            if (dropDictionary && LooksLikeDictionary(item))
            {
                continue;
            }

            if (terms.Count == 0 || HitMatches(query, item, terms))
            {
                kept.Add(item);
            }
        }

        return kept;
    }

    public static bool CoversQuery(string query, IReadOnlyList<SearchResultItem> results)
    {
        var terms = DistinctiveTerms(query);
        if (terms.Count == 0)
        {
            return results.Count > 0;
        }

        if (results.Count == 0)
        {
            return false;
        }

        // A dictionary page for one leftover word is not an answer to a
        // multi-word question. Definition questions may still use those pages.
        if (!IsDefinitionQuery(query) && DictionaryHead(results))
        {
            return false;
        }

        // A multi-word proper name has to appear in a title. A snippet that
        // merely mentions the name, as an attractions list can, is not enough.
        if (!TitleCoversProperName(query, results))
        {
            return false;
        }

        var blob = Blob(results);
        if (NeedsFounderSignal(query) && !HasFounderSignal(blob))
        {
            return false;
        }

        var matched = 0;
        var missingLong = false;
        foreach (var term in terms)
        {
            if (ContainsTerm(blob, term))
            {
                matched++;
                continue;
            }

            if (IsRequiredShortTerm(query, term))
            {
                // A number such as 88, or a four-letter subject such as "fall" next
                // to a proper name, must appear. Generic four-letter words like
                // "most" or "body" stay optional.
                return false;
            }

            if (term.Length >= 6)
            {
                // A long token is the query's distinctive part. Missing it means the SERP
                // answered a shorter leftover word instead of the question.
                missingLong = true;
            }
        }

        // A leading subject such as "photosynthesis" or "transformer" is enough
        // even when a later field word like "biology" is absent from the SERP.
        // A four-letter object such as "cell" still has to appear: powerhouse
        // pages about gyms and boilers are not an answer to the cell question.
        if (terms.Count > 1 && terms[0].Length >= 10 && ContainsTerm(blob, terms[0]))
        {
            var missingShortObject = false;
            foreach (var term in terms)
            {
                if (term.Length <= 4 && !ContainsTerm(blob, term))
                {
                    missingShortObject = true;
                    break;
                }
            }

            if (!missingShortObject)
            {
                return true;
            }
        }

        if (missingLong && !TitleNamesShortCore(query, results))
        {
            var subjects = terms.Where(term => IsRequiredShortTerm(query, term)).ToArray();
            var subjectsCovered = subjects.Length > 0 && subjects.All(term => ContainsTerm(blob, term));
            if (!subjectsCovered)
            {
                return false;
            }
        }

        if (terms.Count == 1)
        {
            return matched == 1;
        }

        if (missingLong && TitleNamesShortCore(query, results) && matched >= 1)
        {
            return true;
        }

        var needed = Math.Max(2, (terms.Count + 1) / 2);
        return matched >= needed;
    }

    internal static IReadOnlyList<string> DistinctiveTerms(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        var tokens = OrderedTokens(query);
        var hasDigit = tokens.Any(IsDigitTerm);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var terms = new List<string>();
        foreach (var token in tokens)
        {
            if (!seen.Add(token) || Stopwords.Contains(token))
            {
                continue;
            }

            if (IsDigitTerm(token))
            {
                terms.Add(token);
                continue;
            }

            if (token.Length < 3)
            {
                continue;
            }

            // Weak tokens stay out of the gate unless a number makes them the subject,
            // as in "88 keys". Titanic still ignores "year" and "out".
            if (WeakRetryTokens.Contains(token) && !hasDigit)
            {
                continue;
            }

            terms.Add(token);
        }

        return terms;
    }

    /// <summary>
    /// Query rewritten to distinctive tokens, or null when that rewrite would
    /// repeat the original query. Used for one off-query SERP retry.
    /// Prefers a hyphenated term or a multi-word proper name so a question verb
    /// does not become the retry's first token.
    /// </summary>
    internal static string? DistinctiveQuery(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return null;
        }

        var parts = ParseParts(query);
        if (parts.Count == 0)
        {
            return null;
        }

        string rewritten;
        var hyphenated = parts.Where(p => p.Hyphenated).Select(p => p.Original).ToList();
        if (hyphenated.Count > 0)
        {
            rewritten = string.Join(' ', hyphenated);
        }
        else if (LongestCapitalizedPhrase(parts) is { } phrase)
        {
            rewritten = WithPhraseLeftovers(query, parts, phrase);
        }
        else
        {
            var content = parts
                .Where(p => IsDigitTerm(p.Normalized) || !WeakRetryTokens.Contains(p.Normalized))
                .Select(p => p.Normalized)
                .ToList();
            rewritten = content.Count == 1
                ? WithCreationRole(query, content[0])
                : content.Count == 2 && content[0].Length <= 7 && content[1].Length > content[0].Length
                    ? content[1] + " " + content[0]
                    : NaturalRemainder(query);
        }

        if (string.IsNullOrWhiteSpace(rewritten))
        {
            return null;
        }

        var normalized = string.Join(' ', OrderedTokens(query));
        return rewritten.Equals(normalized, StringComparison.OrdinalIgnoreCase)
            ? null
            : rewritten;
    }

    private static string WithPhraseLeftovers(string query, List<QueryPart> parts, string phrase)
    {
        var hasContentLeftover = parts.Any(part =>
            !phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Contains(part.Original, StringComparer.OrdinalIgnoreCase)
            && !WeakRetryTokens.Contains(part.Normalized)
            && !IsDigitTerm(part.Normalized)
            && !IsAllCapsAcronym(part.Original));
        return hasContentLeftover ? NaturalRemainder(query) : phrase;
    }

    private static string NaturalRemainder(string query)
    {
        var words = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var start = 0;
        while (start < words.Length)
        {
            var normalized = new string(words[start].Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
            if (normalized.Length == 0
                || Stopwords.Contains(normalized)
                || LeadingSkip.Contains(normalized)
                || WeakRetryTokens.Contains(normalized))
            {
                start++;
                continue;
            }

            break;
        }

        return start >= words.Length ? query.Trim() : string.Join(' ', words[start..]);
    }

    private static bool IsAllCapsAcronym(string original) =>
        original.Length >= 2
        && original.Any(char.IsLetter)
        && original.Where(char.IsLetter).All(char.IsUpper);

    private static bool IsDigitTerm(string token) =>
        token.Length > 0 && token.All(char.IsDigit);

    private static string Canonical(string token) => token switch
    {
        "kilometer" or "kilometre" or "kilometres" => "kilometers",
        _ => token,
    };

    private static string? LongestCapitalizedPhrase(List<QueryPart> parts)
    {
        string? best = null;
        var bestCount = 0;
        var run = new List<string>();
        foreach (var part in parts)
        {
            if (part.Capitalized)
            {
                run.Add(part.Original);
                continue;
            }

            ConsiderCapitalizedRun(parts, run, ref best, ref bestCount);
            run.Clear();
        }

        ConsiderCapitalizedRun(parts, run, ref best, ref bestCount);
        return best;
    }

    private static void ConsiderCapitalizedRun(
        List<QueryPart> parts,
        List<string> run,
        ref string? best,
        ref int bestCount)
    {
        if (run.Count == 0 || run.Count < bestCount)
        {
            return;
        }

        if (run.Count == 1 && !OnlyWeakOrDigitLeftovers(parts, run[0]))
        {
            return;
        }

        if (run.Count > bestCount || best is null)
        {
            bestCount = run.Count;
            best = string.Join(' ', run);
        }
    }

    private static bool OnlyWeakOrDigitLeftovers(List<QueryPart> parts, string entity)
    {
        foreach (var part in parts)
        {
            if (part.Original.Equals(entity, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (part.Normalized.All(char.IsDigit) || WeakRetryTokens.Contains(part.Normalized))
            {
                continue;
            }

            return false;
        }

        return parts.Count > 1;
    }

    private static List<QueryPart> ParseParts(string query)
    {
        var raw = new List<QueryPart>();
        var current = new StringBuilder();
        var hyphenated = false;
        foreach (var ch in query)
        {
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(ch);
                continue;
            }

            if (ch == '-' && current.Length > 0)
            {
                current.Append(ch);
                hyphenated = true;
                continue;
            }

            FlushPart(raw, current, hyphenated);
            hyphenated = false;
        }

        FlushPart(raw, current, hyphenated);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var kept = new List<QueryPart>(raw.Count);
        foreach (var part in raw)
        {
            if (Stopwords.Contains(part.Normalized) || !seen.Add(part.Normalized))
            {
                continue;
            }

            if (part.Hyphenated
                || part.Normalized.All(char.IsDigit)
                || part.Normalized.Length >= 3)
            {
                kept.Add(part with
                {
                    Capitalized = part.Capitalized && part.Original.Any(char.IsLower),
                });
            }
        }

        return kept;
    }

    private static void FlushPart(List<QueryPart> parts, StringBuilder current, bool hyphenated)
    {
        if (current.Length == 0)
        {
            return;
        }

        var original = current.ToString().Trim('-');
        current.Clear();
        if (original.Length == 0)
        {
            return;
        }

        var normalized = original.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant();
        if (normalized.Length == 0)
        {
            return;
        }

        var capitalized = original.Any(char.IsLetter) && char.IsUpper(original.First(char.IsLetter));
        parts.Add(new QueryPart(
            original,
            normalized,
            capitalized,
            hyphenated && original.Contains('-', StringComparison.Ordinal)));
    }

    private static bool TitleNamesShortCore(string query, IReadOnlyList<SearchResultItem> results)
    {
        var cores = DistinctiveTerms(query).Where(term => term.Length == 5).ToArray();
        if (cores.Length == 0)
        {
            return false;
        }

        foreach (var item in results)
        {
            var title = Tokenize(item.Title);
            foreach (var core in cores)
            {
                if (title.Contains(core))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool IsRequiredShortTerm(string query, string term)
    {
        if (IsDigitTerm(term))
        {
            return true;
        }

        if (term.Length != 4)
        {
            return false;
        }

        var parts = ParseParts(query);
        return parts.Any(part => IsDigitTerm(part.Normalized))
            || LongestCapitalizedPhrase(parts) is not null;
    }

    private static bool HitMatches(string query, SearchResultItem item, IReadOnlyList<string> terms)
    {
        var blob = Tokenize(MatchText(item));
        var required = terms.Where(term => IsRequiredShortTerm(query, term)).ToArray();
        foreach (var term in required)
        {
            if (!blob.Contains(term))
            {
                return false;
            }
        }

        // A multi-word name must appear in the hit. One leftover word such as
        // declaration is not enough for Declaration of Independence.
        if (ProperNameTokens(query) is { Length: > 1 } phrase)
        {
            foreach (var part in phrase)
            {
                if (!blob.Contains(part))
                {
                    return false;
                }
            }

            return true;
        }

        if (terms.Count == 1)
        {
            return blob.Contains(terms[0]);
        }

        if (required.Length > 0)
        {
            return true;
        }

        // A superlative such as "highest" is not the subject. A mountains page
        // is not a hit for "highest grossing", while a desert page can still
        // omit "largest".
        var subjectTerms = terms.Where(term => !Superlatives.Contains(term)).ToArray();
        if (subjectTerms.Length > 0
            && subjectTerms.Length < terms.Count
            && !subjectTerms.Any(blob.Contains))
        {
            return false;
        }

        var longTerms = 0;
        var longHits = 0;
        var anyHit = false;
        foreach (var term in terms)
        {
            var hit = blob.Contains(term);
            if (hit)
            {
                anyHit = true;
            }

            if (hit && term.Length >= 5)
            {
                return true;
            }

            if (term.Length < 6)
            {
                continue;
            }

            longTerms++;
            if (hit)
            {
                longHits++;
            }
        }

        return longTerms > 0 ? longHits > 0 : anyHit;
    }

    private static bool IsDefinitionQuery(string query)
    {
        foreach (var token in OrderedTokens(query))
        {
            if (token is "definition" or "meaning" or "dictionary" or "translate"
                or "translation" or "synonym" or "stand" or "stands" or "mean" or "means")
            {
                return true;
            }
        }

        return false;
    }

    private static bool DictionaryHead(IReadOnlyList<SearchResultItem> results)
    {
        var head = Math.Min(5, results.Count);
        var dictionaries = 0;
        for (var i = 0; i < head; i++)
        {
            if (LooksLikeDictionary(results[i]))
            {
                dictionaries++;
            }
        }

        return dictionaries * 2 > head;
    }

    private static bool LooksLikeDictionary(SearchResultItem item)
    {
        var url = item.Url;
        if (url.Contains("merriam-webster.com/dictionary", StringComparison.OrdinalIgnoreCase)
            || url.Contains("merriam-webster.com/thesaurus", StringComparison.OrdinalIgnoreCase)
            || url.Contains("dictionary.cambridge.org", StringComparison.OrdinalIgnoreCase)
            || url.Contains("wiktionary.org", StringComparison.OrdinalIgnoreCase)
            || url.Contains("dictionary.com/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("thefreedictionary.com", StringComparison.OrdinalIgnoreCase)
            || url.Contains("collinsdictionary.com", StringComparison.OrdinalIgnoreCase)
            || url.Contains("oxfordlearnersdictionaries.com", StringComparison.OrdinalIgnoreCase)
            || url.Contains("iciba.com/word", StringComparison.OrdinalIgnoreCase)
            || url.Contains("thesaurus.com/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("wordreference.com/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("definitions.net/", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var title = item.Title;
        // A bare " definition" match treats encyclopedia titles such as
        // "Water | Definition, Chemical Formula" as dictionary pages.
        return title.Contains("Definition & Meaning", StringComparison.OrdinalIgnoreCase)
            || title.Contains("dictionary", StringComparison.OrdinalIgnoreCase)
            || title.Contains("是什么意思", StringComparison.Ordinal)
            || title.Contains("翻译", StringComparison.Ordinal);
    }

    private static bool TitleCoversProperName(string query, IReadOnlyList<SearchResultItem> results)
    {
        if (ProperNameTokens(query) is not { Length: > 1 } phrase)
        {
            return true;
        }

        foreach (var item in results)
        {
            var title = Tokenize(item.Title);
            var covered = true;
            foreach (var part in phrase)
            {
                if (!title.Contains(part))
                {
                    covered = false;
                    break;
                }
            }

            if (covered)
            {
                return true;
            }
        }

        return false;
    }

    private static string[]? ProperNameTokens(string query)
    {
        var phrase = LongestCapitalizedPhrase(ParseParts(query));
        if (phrase is null)
        {
            return null;
        }

        var parts = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return null;
        }

        var tokens = new string[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            tokens[i] = Canonical(parts[i].Replace("-", "", StringComparison.Ordinal).ToLowerInvariant());
        }

        return tokens;
    }

    private static bool NeedsFounderSignal(string query)
    {
        if (DistinctiveTerms(query).Count != 1)
        {
            return false;
        }

        foreach (var token in OrderedTokens(query))
        {
            if (token is "founded" or "founding" or "founder")
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasFounderSignal(HashSet<string> blob) =>
        blob.Contains("founded")
        || blob.Contains("founder")
        || blob.Contains("founding")
        || blob.Contains("established");

    private static string WithCreationRole(string query, string token)
    {
        foreach (var word in OrderedTokens(query))
        {
            var role = word switch
            {
                "founded" or "founding" => "founder",
                "wrote" or "written" => "author",
                "created" => "creator",
                "invented" => "inventor",
                "discovered" => "discoverer",
                "directed" => "director",
                "painted" => "painter",
                "composed" => "composer",
                "produced" => "producer",
                _ => null,
            };
            if (role is not null)
            {
                return token + " " + role;
            }
        }

        return token;
    }

    private static HashSet<string> Blob(IReadOnlyList<SearchResultItem> results)
    {
        var blob = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in results)
        {
            foreach (var token in Tokenize(MatchText(item)))
            {
                blob.Add(token);
            }
        }

        return blob;
    }

    private static bool ContainsTerm(HashSet<string> blob, string term)
    {
        if (blob.Contains(term))
        {
            return true;
        }

        if (!term.Contains('.', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = term.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 && parts.All(blob.Contains);
    }

    private static string MatchText(SearchResultItem item)
    {
        // The URL scheme is not query evidence. Tokenizing https:// would make
        // every HTTPS result match a query that contains HTTPS.
        return $"{item.Title} {item.Snippet} {UrlWithoutScheme(item.Url)}";
    }

    private static string UrlWithoutScheme(string url)
    {
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return url[8..];
        }

        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            return url[7..];
        }

        return url;
    }

    private static HashSet<string> Tokenize(string text)
    {
        var tokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in OrderedTokens(text))
        {
            tokens.Add(token);
            if (!token.Contains('.', StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var part in token.Split('.', StringSplitOptions.RemoveEmptyEntries))
            {
                tokens.Add(part);
            }
        }

        return tokens;
    }

    private static List<string> OrderedTokens(string text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return tokens;
        }

        var current = new StringBuilder();
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (char.IsLetterOrDigit(ch))
            {
                current.Append(char.ToLowerInvariant(ch));
                continue;
            }

            if (ch == '.'
                && current.Length > 0
                && current.ToString().Any(char.IsLetter)
                && i + 1 < text.Length
                && char.IsLetter(text[i + 1]))
            {
                current.Append(ch);
                continue;
            }

            Flush(tokens, current);
        }

        Flush(tokens, current);
        return tokens;
    }

    private static void Flush(List<string> tokens, StringBuilder current)
    {
        if (current.Length == 0)
        {
            return;
        }

        tokens.Add(Canonical(current.ToString()));
        current.Clear();
    }

    private readonly record struct QueryPart(
        string Original,
        string Normalized,
        bool Capitalized,
        bool Hyphenated);
}
