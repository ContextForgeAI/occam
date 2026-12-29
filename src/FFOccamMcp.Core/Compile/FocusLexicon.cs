using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

/// <summary>Tokenization, light stemming, and query vocabulary for passage-level focus ranking.</summary>
internal static partial class FocusLexicon
{
    /// <summary>One word of a query, or one identifier, as written.</summary>
    internal readonly record struct Word(string Raw, string Key, string[] Parts, bool Identifier);

    private static readonly HashSet<string> Stopwords = Set("""
        a an the and or of to in on at by for from with without into onto as is are was were be been being am
        do does did doing done have has had having i me my we our us you your it its this that these those
        there here what whats which who whom whose when where why how can could should would will shall may
        might must if than then so such about any some each every all both also just only very too not no
        s t re ll ve d m please tell show explain describe find give know need want whether between under
        и в во на с со к ко по о об от до из за для при про над под у а но или же ли бы не ни это этот эта эти
        что чем чего как какой какая какое какие каких каком когда где куда зачем почему кто если то так
        его ее их он она они мы вы я мне нам делает делают есть быть был была были будет бывают бывает можно нужно надо
        der die das den dem des ein eine einer eines und oder ist sind wird werden wie wann wo was welche
        le la les un une des du de et ou est sont que qui quel quelle comment quand
        el los las una y es son como cuando cual
        """);

    // Words that shape a question more than they name its subject.
    private static readonly HashSet<string> WeakWords = Set("""
        use used uses using make makes making get gets getting set sets setting happen happens work works
        working mean means meaning value values way ways thing things instead following follow
        method methods function functions operator statement command clause option options parameter
        parameters field fields define defines defined definition difference different differ between
        create creates created return returns returned run runs running call calls called enable enabled
        change changes handle handles support supported supports provide provides control controls
        possible able long many much often far big large new one two time times called named
        происходит означает значит работает использовать используется
        значение значения равен равно равна отличается отличие разница различие вместо создает возвращает
        вызывает вызывается задать установить получить включить метод метода функция функции оператор
        параметр параметра свойство свойства команду
        """);

    private static readonly string[] RussianEndings =
    [
        "иями", "ями", "ами", "ией", "иям", "ием", "иях", "ого", "его", "ому", "ему", "ыми", "ими",
        "ешь", "ишь", "ете", "ите", "ает", "яет", "ует", "ают", "яют", "уют", "ить", "ать", "ять", "еть",
        "ала", "ила", "ыла", "али", "или", "ыли", "ена", "ено", "ены",
        "ой", "ий", "ый", "ая", "яя", "ое", "ее", "ые", "ие", "ую", "юю", "ом", "ем", "им", "ым", "ах", "ях",
        "ов", "ев", "ей", "ам", "ям", "ию", "ью", "ия", "ья", "ет", "ит", "ут", "ют", "ат", "ят", "ал", "ил",
        "а", "я", "о", "е", "у", "ю", "ы", "и", "ь", "й",
    ];

    private static readonly Dictionary<string, string[]> Synonyms = BuildSynonyms(
    [
        ["limit", "maximum", "max", "exceed", "quota", "cap"],
        ["size", "large", "larger", "big", "bytes", "mib", "mb", "gb", "gib", "kb", "kib"],
        ["minimum", "min", "least"],
        ["default", "defaults", "predefined"],
        ["config", "configuration", "configure", "setting"],
        ["auth", "authentication", "authenticate"],
        ["delete", "remove", "drop", "erase"],
        ["install", "installation", "setup"],
        ["store", "stored", "storage", "save", "saved", "persist"],
        ["retry", "retries", "reattempt"],
        ["timeout", "deadline"],
        ["async", "asynchronous"],
        ["db", "database"],
        ["repo", "repository"],
        ["env", "environment"],
        ["doc", "docs", "documentation"],
        ["dev", "development"],
        ["prod", "production"],
        ["app", "application"],
        ["error", "failure", "fail"],
        ["disable", "off", "deactivate"],
        ["required", "mandatory", "must"],
        ["expire", "expiration", "expiry"],
        ["cache", "caching", "cached"],
        ["difference", "differ", "unlike", "whereas", "however", "instead"],
        ["filename", "file"],
        ["ограничение", "лимит", "максимальный", "максимум", "предел"],
        ["отличается", "отличие", "разница", "различие", "однако"],
        ["удалить", "удаление"],
        ["установить", "установка"],
        ["ошибка", "сбой"],
        ["кеш", "кэш"],
        ["настройка", "конфигурация"],
    ]);

    public static bool IsStopword(string lower) => Stopwords.Contains(lower);

    public static bool IsWeak(string lower) => WeakWords.Contains(lower);

    public static string[] SynonymsOf(string stem) => Synonyms.TryGetValue(stem, out var group) ? group : [];

    /// <summary>Visible text with link targets, escapes, and invisible characters removed.</summary>
    public static string Visible(string markdown)
    {
        var text = markdown;
        if (text.Contains("](", StringComparison.Ordinal))
        {
            text = LinkRegex().Replace(text, "$1");
        }

        if (text.Contains('\\'))
        {
            text = EscapeRegex().Replace(text, "$1");
        }

        return text.Contains('\u200B') ? text.Replace("\u200B", string.Empty, StringComparison.Ordinal) : text;
    }

    /// <summary>Splits text into words. Joined identifiers stay one word and also expose their parts.</summary>
    public static List<Word> Words(string text)
    {
        var words = new List<Word>();
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (IsSpaceless(c))
            {
                var start = i;
                while (i < text.Length && IsSpaceless(text[i]))
                {
                    i++;
                }

                AddSpaceless(text.AsSpan(start, i - start), words);
                continue;
            }

            if (!char.IsLetterOrDigit(c))
            {
                i++;
                continue;
            }

            var begin = i;
            var joined = false;
            while (i < text.Length)
            {
                var ch = text[i];
                if ((char.IsLetterOrDigit(ch) || IsMark(ch)) && !IsSpaceless(ch))
                {
                    i++;
                }
                else if (ch is '_' or '.' or '-' && i + 1 < text.Length && char.IsLetterOrDigit(text[i + 1]) && !IsSpaceless(text[i + 1]))
                {
                    joined = true;
                    i++;
                }
                else if (ch == ':' && i + 2 < text.Length && text[i + 1] == ':' && char.IsLetter(text[i + 2]))
                {
                    joined = true;
                    i += 2;
                }
                else
                {
                    break;
                }
            }

            var raw = text[begin..i];
            if (raw.Length > 80)
            {
                continue;
            }

            var flag = begin >= 2 && text[begin - 1] == '-' && text[begin - 2] == '-';
            var parts = SplitParts(raw);
            var lower = raw.ToLowerInvariant().Replace('ё', 'е');
            var identifier = flag || ((joined || parts.Length > 1) && !IsPlainHyphenation(raw, parts));
            words.Add(new Word(raw, identifier ? lower : Stem(lower), parts, identifier));
        }

        return words;
    }

    // "per-queue" and "key-value" read as two words; "--max-redirs" and "opt-level" are names.
    private static bool IsPlainHyphenation(string raw, string[] parts) =>
        raw.Contains('-') && !raw.Contains('_') && !raw.Contains('.') && !raw.Contains(':')
        && parts.Any(part => Stopwords.Contains(part) || part is "based" or "like" or "free" or "only" or "specific");

    private static string[] SplitParts(string raw)
    {
        var parts = new List<string>(4);
        var start = 0;
        for (var i = 0; i <= raw.Length; i++)
        {
            var end = i == raw.Length;
            var separator = !end && raw[i] is '_' or '.' or '-' or ':';
            var camel = !end && !separator && i > start && char.IsUpper(raw[i])
                && (char.IsLower(raw[i - 1])
                    || (char.IsUpper(raw[i - 1]) && i + 1 < raw.Length && char.IsLower(raw[i + 1])));
            if (!end && !separator && !camel)
            {
                continue;
            }

            if (i > start)
            {
                parts.Add(raw[start..i].ToLowerInvariant().Replace('ё', 'е'));
            }

            start = separator ? i + 1 : i;
        }

        return [.. parts];
    }

    /// <summary>Index keys of a word: the word itself, its segments, and its stemmed parts.</summary>
    public static void AddKeys(Word word, List<string> keys)
    {
        if (word.Parts.Length == 1 && !word.Identifier)
        {
            keys.Add(word.Key);
            return;
        }

        var lower = word.Raw.ToLowerInvariant().Replace('ё', 'е');
        keys.Add(lower);
        if (lower.Contains('.') || lower.Contains(':'))
        {
            foreach (var segment in lower.Split(['.', ':'], StringSplitOptions.RemoveEmptyEntries))
            {
                if (segment.Contains('_') || segment.Contains('-') || SplitParts(SegmentOf(word.Raw, lower, segment)).Length > 1)
                {
                    keys.Add(segment);
                }
            }
        }

        if (word.Parts.Length > 1 && (lower.Contains('-') || lower.Contains('_')))
        {
            keys.Add(string.Concat(word.Parts));
        }

        foreach (var part in word.Parts)
        {
            keys.Add(Stem(part));
        }
    }

    private static string SegmentOf(string raw, string lower, string segment)
    {
        var at = lower.IndexOf(segment, StringComparison.Ordinal);
        return at < 0 || raw.Length != lower.Length ? segment : raw.Substring(at, segment.Length);
    }

    public static string Stem(string word)
    {
        if (word.Length < 4)
        {
            return word;
        }

        if (word[0] is >= 'а' and <= 'я')
        {
            return StemRussian(word);
        }

        if (!word.All(char.IsAsciiLetterLower))
        {
            return word;
        }

        var s = word;
        if (s.EndsWith("ies", StringComparison.Ordinal) && s.Length > 4) s = s[..^3] + "y";
        else if (s.EndsWith("sses", StringComparison.Ordinal) || s.EndsWith("ches", StringComparison.Ordinal)
            || s.EndsWith("shes", StringComparison.Ordinal) || s.EndsWith("xes", StringComparison.Ordinal)) s = s[..^2];
        else if (s.EndsWith('s') && !s.EndsWith("ss", StringComparison.Ordinal) && !s.EndsWith("us", StringComparison.Ordinal)
            && !s.EndsWith("is", StringComparison.Ordinal)) s = s[..^1];

        if (s.EndsWith("ing", StringComparison.Ordinal) && s.Length > 5) s = Undouble(s[..^3]);
        else if (s.EndsWith("ied", StringComparison.Ordinal) && s.Length > 4) s = s[..^3] + "y";
        else if (s.EndsWith("ed", StringComparison.Ordinal) && s.Length > 4 && !s.EndsWith("eed", StringComparison.Ordinal)) s = Undouble(s[..^2]);
        else if (s.EndsWith("ation", StringComparison.Ordinal) && s.Length > 8) s = s[..^5];
        else if (s.EndsWith("ly", StringComparison.Ordinal) && s.Length > 5) s = s[..^2];

        if (s.Length > 4 && s.EndsWith('e')) s = s[..^1];
        return s;
    }

    private static string Undouble(string s) =>
        s.Length > 3 && s[^1] == s[^2] && s[^1] is not ('l' or 's' or 'f' or 'z') ? s[..^1] : s;

    private static string StemRussian(string word)
    {
        var s = word;
        if (s.Length > 5 && (s.EndsWith("ся", StringComparison.Ordinal) || s.EndsWith("сь", StringComparison.Ordinal)))
        {
            s = s[..^2];
        }

        foreach (var ending in RussianEndings)
        {
            if (s.Length - ending.Length >= 3 && s.EndsWith(ending, StringComparison.Ordinal))
            {
                s = s[..^ending.Length];
                break;
            }
        }

        // Inflection is rich; a shared prefix is a robust fallback.
        return s.Length > 7 ? s[..7] : s;
    }

    public static bool IsSpaceless(char c) =>
        c is >= '\u3040' and <= '\u30FF' or >= '\u3400' and <= '\u4DBF' or >= '\u4E00' and <= '\u9FFF'
            or >= '\uF900' and <= '\uFAFF' or >= '\u0E00' and <= '\u0E7F';

    private static bool IsMark(char c) =>
        c > 0x7F && char.GetUnicodeCategory(c) is System.Globalization.UnicodeCategory.NonSpacingMark
            or System.Globalization.UnicodeCategory.SpacingCombiningMark;

    private static void AddSpaceless(ReadOnlySpan<char> run, List<Word> words)
    {
        if (run.Length == 1)
        {
            var single = run.ToString();
            words.Add(new Word(single, single, [single], false));
            return;
        }

        for (var i = 0; i + 1 < run.Length; i++)
        {
            var pair = run.Slice(i, 2).ToString();
            words.Add(new Word(pair, pair, [pair], false));
        }
    }

    public static bool IsSpacelessFiller(string word) =>
        word.Length <= 2 && IsSpaceless(word[0])
        && (word.Contains('什') || word.Contains('么') || word.Contains('怎') || word.Contains('哪')
            || word is "如何" or "是否" or "的" or "是" or "了" or "吗" or "会" or "在" or "和");

    private static HashSet<string> Set(string words) =>
        new(words.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);

    private static Dictionary<string, string[]> BuildSynonyms(string[][] groups)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var stems = group.Select(Stem).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var stem in stems)
            {
                if (!map.TryGetValue(stem, out var set))
                {
                    map[stem] = set = new HashSet<string>(StringComparer.Ordinal);
                }

                set.UnionWith(stems.Where(other => other != stem));
            }
        }

        return map.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray(), StringComparer.Ordinal);
    }

    [GeneratedRegex(@"!?\[([^\[\]]*(?:\[[^\[\]]*\][^\[\]]*)*)\]\((?:[^()\s]*)(?:\s+""[^""]*"")?\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"\\([\\`*_{}\[\]()#+\-.!|<>~=$&])")]
    private static partial Regex EscapeRegex();
}
