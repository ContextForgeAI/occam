using System.Text;
using System.Text.RegularExpressions;

namespace OccamMcp.Core.Compile;

/// <summary>Result of passage-level focus selection.</summary>
/// <param name="AnswerTokens">Cost of the best passage together with its context.</param>
/// <param name="AnswerClipped">True when the best passage had to be shortened to fit.</param>
/// <param name="Coverage">Share of the query weight covered by the best passage.</param>
internal sealed record PassageSelection(string Markdown, int AnswerTokens, bool AnswerClipped, double Coverage);

/// <summary>
/// Picks the passages of a page that answer a focus query and packs them into a token budget.
/// Passages are paragraphs, list items, table rows, and code. Each one is scored together with
/// the headings, term labels, lead-ins, and table headers it sits under.
/// </summary>
internal static partial class PassageFocus
{
    private const int MinBudget = 64;
    private const int MaxPassages = 60;
    private const double K1 = 1.2;
    private const double B = 0.6;
    private const string Gap = "…";

    private static readonly HashSet<string> SignatureKeywords = new(StringComparer.Ordinal)
    {
        "class", "def", "func", "function", "async", "static", "public", "fn", "exception", "the",
    };

    private static readonly HashSet<string> FileSuffixes = new(StringComparer.Ordinal)
    {
        "yaml", "yml", "json", "toml", "xml", "conf", "config", "ini", "txt", "html", "css", "exe",
        "com", "org", "net", "properties", "lock", "log", "env",
    };

    private enum Kind { Prose, Item, Steps, Row, Table, Code }

    private sealed class Heading(int level, string line)
    {
        public int Level = level;
        public string Line = line;
        public Heading[] Path = [];
        public int Covered;
        public int Words;
        public double[] Tf = [];
        public int Cost = TokenEstimator.Estimate(line) + 1;
    }

    /// <summary>Text shared by several passages and printed once in front of them.</summary>
    private sealed class Lead(string text, bool label)
    {
        public string Text = text;
        public bool Label = label;
        public Lead? Outer;
        public Passage? Owner;
        public double[] Tf = [];
        public int Cost = TokenEstimator.Estimate(text) + 1;
    }

    private sealed class Group(Kind kind, string open, string close)
    {
        public Kind Kind = kind;
        public string Open = open;
        public string Close = close;
        public double[] Tf = [];
        public int Cost = TokenEstimator.Estimate(open) + TokenEstimator.Estimate(close) + 1;
    }

    private sealed class Passage(Kind kind, string text)
    {
        public int Index;
        public Kind Kind = kind;
        public string Text = text;
        public string Visible = string.Empty;
        public string Lower = string.Empty;
        public Heading? Section;
        public Lead? Label;
        public Lead? Intro;
        public Group? Group;
        public int Depth;
        public int LabelDepth;
        public int Length;
        public double[] Tf = [];
        public double Score;
        public double Coverage;
        public bool Navigation;
        public int Cost;
        public string? Kept;
    }

    private sealed class Term(string key, double weight, bool identifier)
    {
        public string Key = key;
        public double Weight = weight;
        public bool Identifier = identifier;
        public Dictionary<string, double> Forms = new(StringComparer.Ordinal);
        public bool Hint;
        public bool Exact;
        public double Idf;
        public double Mass;
    }

    private sealed class Query
    {
        public List<Term> Terms = [];
        public List<(string A, string B)> Pairs = [];
        public bool Definition;
        public bool Quantity;
        public bool HowTo;
        public bool AsksReturn;
    }

    /// <summary>Returns null when the page gives this selector nothing solid to work with.</summary>
    public static PassageSelection? Select(string source, string? focusQuery, string? focusFragment, int maxTokens)
    {
        if (maxTokens < MinBudget || string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(focusQuery))
        {
            return null;
        }

        var text = source.Contains('\r') ? source.Replace("\r\n", "\n", StringComparison.Ordinal) : source;
        var query = ParseQuery(focusQuery, text);
        if (query.Terms.Count == 0)
        {
            return null;
        }

        var headings = new List<Heading>();
        var passages = Parse(text, maxTokens, headings);
        if (passages.Count < 2)
        {
            return null;
        }

        Index(passages, headings, query);
        if (!Score(passages, headings, query))
        {
            return null;
        }

        if (query.AsksReturn)
        {
            ScopeReturnSections(passages, headings, query);
        }

        BoostFragment(source, focusQuery, focusFragment, passages);
        return Pack(passages, query, maxTokens);
    }

    // ---------------------------------------------------------------- query

    private static Query ParseQuery(string focusQuery, string source)
    {
        var query = new Query
        {
            Definition = DefinitionQuery().IsMatch(focusQuery),
            Quantity = QuantityQuery().IsMatch(focusQuery),
            HowTo = HowToQuery().IsMatch(focusQuery),
        };

        var bounded = focusQuery[..Utf16Boundary.PrefixLength(focusQuery, 600)];
        query.AsksReturn = FocusRetention.ContainsReturnVerb(bounded);
        var words = FocusLexicon.Words(FocusLexicon.Visible(bounded.Replace('’', '\'').Replace("'s", string.Empty, StringComparison.Ordinal)));
        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? previous = null;
        Term? previousTerm = null;
        for (var i = 0; i < words.Count && query.Terms.Count < 16; i++)
        {
            var word = words[i];
            var lower = word.Raw.ToLowerInvariant().Replace('ё', 'е');
            if (!word.Identifier)
            {
                var stop = FocusLexicon.IsStopword(lower) || FocusLexicon.IsSpacelessFiller(lower);
                // "Promise then" names a method even though "then" is an ordinary word.
                var named = stop && i > 0 && words[i - 1].Raw.Length > 1 && char.IsUpper(words[i - 1].Raw[0])
                    && !FocusLexicon.IsStopword(words[i - 1].Raw.ToLowerInvariant())
                    && (source.Contains("`" + lower + "()`", StringComparison.Ordinal) || source.Contains("." + lower + "(", StringComparison.Ordinal));
                if ((stop && !named) || (lower.Length < 2 && !char.IsDigit(lower[0])))
                {
                    previous = null;
                    continue;
                }
            }

            if (!seen.Add(word.Key))
            {
                previous = null;
                continue;
            }

            Term term;
            if (word.Identifier)
            {
                term = new Term(word.Key, 2.0, true);
                term.Forms[word.Key] = 1.0;
                var parts = word.Parts.Where(p => p.Length > 1 && !FocusLexicon.IsStopword(p)).ToArray();
                if (parts.Length > 1)
                {
                    term.Forms.TryAdd(string.Concat(word.Parts), 1.0);
                    var hyphenated = word.Raw.Contains('-') && !focusQuery.Contains("--" + word.Raw, StringComparison.Ordinal);
                    var share = (hyphenated ? 1.2 : 0.5) / parts.Length;
                    foreach (var part in parts)
                    {
                        term.Forms.TryAdd(FocusLexicon.Stem(part), share);
                    }

                    // "Array.prototype.map" is usually just "map" in running text.
                    var last = word.Key[(word.Key.LastIndexOf('.') + 1)..];
                    if (last != word.Key && last.Length >= 3 && !last.Contains('_') && !FileSuffixes.Contains(last))
                    {
                        term.Forms[FocusLexicon.Stem(last)] = 0.6;
                    }
                }
                else if (parts.Length == 1)
                {
                    term.Forms.TryAdd(FocusLexicon.Stem(parts[0]), 0.6);
                }

                previous = null;
            }
            else
            {
                var weak = FocusLexicon.IsWeak(lower) || (lower.Length == 1 && char.IsDigit(lower[0]));
                term = new Term(word.Key, weak ? 0.4 : 1.0, false) { Hint = weak };
                term.Forms[word.Key] = 1.0;
                foreach (var synonym in FocusLexicon.SynonymsOf(word.Key))
                {
                    term.Forms.TryAdd(synonym, 0.5);
                }

                if (previous is not null && previousTerm is not null)
                {
                    query.Pairs.Add((previousTerm.Key, term.Key));
                    // "source maps" is often written "sourcemap".
                    var joined = previous + lower;
                    var joinedStem = FocusLexicon.Stem(joined);
                    if (joined.Length >= 6 && joined.All(char.IsAsciiLetter))
                    {
                        previousTerm.Forms.TryAdd(joinedStem, 1.0);
                        term.Forms.TryAdd(joinedStem, 1.0);
                        previousTerm.Forms.TryAdd(joined, 1.0);
                        term.Forms.TryAdd(joined, 1.0);
                    }
                }

                previous = lower;
                previousTerm = term;
            }

            query.Terms.Add(term);
        }

        // A query made only of weak words still means those words.
        if (query.Terms.Count > 0 && query.Terms.All(t => t.Weight < 1))
        {
            foreach (var term in query.Terms)
            {
                term.Weight = 1;
                term.Hint = false;
            }
        }

        return query;
    }

    // ---------------------------------------------------------------- parsing

    private sealed record Block(string Type, List<string> Lines, int Level = 0);

    private static List<Block> Blocks(string text)
    {
        var lines = text.Split('\n');
        var blocks = new List<Block>();
        var looseRows = false;
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                i++;
                continue;
            }

            looseRows &= trimmed.StartsWith('|');

            var fence = FenceOf(trimmed);
            if (fence is not null)
            {
                var body = new List<string> { trimmed };
                i++;
                while (i < lines.Length && !(lines[i].Trim().StartsWith(fence, StringComparison.Ordinal) && lines[i].Trim().Trim(fence[0]).Length == 0))
                {
                    body.Add(lines[i++].TrimEnd());
                }

                i++;
                blocks.Add(new Block("code", body));
                continue;
            }

            var level = HeadingLevel(trimmed);
            if (level > 0)
            {
                blocks.Add(new Block("heading", [trimmed], level));
                i++;
                continue;
            }

            if (trimmed.StartsWith('|'))
            {
                var rows = new List<string>();
                while (i < lines.Length && lines[i].TrimStart().StartsWith('|'))
                {
                    rows.Add(lines[i++].Trim());
                }

                // Some pages separate the rows of one table with blank lines.
                if (rows.Count == 1 && looseRows)
                {
                    blocks[^1].Lines.Add(rows[0]);
                    continue;
                }

                looseRows = rows.Count == 1;
                blocks.Add(new Block("table", rows));
                continue;
            }

            if (ItemRegex().IsMatch(line))
            {
                var indent = Indent(line);
                var items = new List<string>();
                var current = new StringBuilder(line.TrimEnd());
                i++;
                var innerFence = (string?)null;
                while (i < lines.Length)
                {
                    var next = lines[i];
                    var t = next.Trim();
                    if (innerFence is not null)
                    {
                        current.Append('\n').Append(next.TrimEnd());
                        if (t.StartsWith(innerFence, StringComparison.Ordinal))
                        {
                            innerFence = null;
                        }

                        i++;
                        continue;
                    }

                    if (t.Length == 0)
                    {
                        var j = i;
                        while (j < lines.Length && lines[j].Trim().Length == 0)
                        {
                            j++;
                        }

                        if (j < lines.Length && (Indent(lines[j]) > indent + 1 || (Indent(lines[j]) >= indent && ItemRegex().IsMatch(lines[j]) && SameList(line, lines[j], indent))))
                        {
                            current.Append('\n');
                            i = j;
                            continue;
                        }

                        break;
                    }

                    var nextIndent = Indent(next);
                    var isItem = ItemRegex().IsMatch(next);
                    if (isItem && nextIndent <= indent + 1)
                    {
                        if (!SameList(line, next, indent) && nextIndent <= indent)
                        {
                            break;
                        }

                        items.Add(current.ToString().TrimEnd());
                        current.Clear().Append(next.TrimEnd());
                    }
                    else if (nextIndent > indent)
                    {
                        innerFence = FenceOf(t);
                        current.Append('\n').Append(next.TrimEnd());
                    }
                    else
                    {
                        break;
                    }

                    i++;
                }

                items.Add(current.ToString().TrimEnd());
                blocks.Add(new Block(char.IsDigit(trimmed[0]) ? "steps" : "list", items));
                continue;
            }

            var paragraph = new List<string> { line.TrimEnd() };
            i++;
            while (i < lines.Length)
            {
                var t = lines[i].Trim();
                if (t.Length == 0 || FenceOf(t) is not null || HeadingLevel(t) > 0 || t.StartsWith('|') || ItemRegex().IsMatch(lines[i]))
                {
                    break;
                }

                paragraph.Add(lines[i++].TrimEnd());
            }

            blocks.Add(new Block("para", paragraph));
        }

        return blocks;
    }

    private static bool SameList(string first, string next, int indent) =>
        Indent(next) > indent + 1 || char.IsDigit(first.TrimStart()[0]) == char.IsDigit(next.TrimStart()[0]);

    private static int Indent(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] is ' ' or '\t')
        {
            n++;
        }

        return n;
    }

    private static int HeadingLevel(string line)
    {
        var n = 0;
        while (n < line.Length && line[n] == '#')
        {
            n++;
        }

        return n is >= 1 and <= 6 && n < line.Length && line[n] == ' ' ? n : 0;
    }

    private static string? FenceOf(string line)
    {
        if (line.Length < 3 || line[0] is not ('`' or '~'))
        {
            return null;
        }

        var n = 0;
        while (n < line.Length && line[n] == line[0])
        {
            n++;
        }

        return n >= 3 && !(line[0] == '`' && line.IndexOf('`', n) >= 0) ? line[..n] : null;
    }

    private static List<Passage> Parse(string text, int budget, List<Heading> headings)
    {
        var blocks = Blocks(text);
        var passages = new List<Passage>();
        var stack = new List<Heading>();
        Heading? section = null;
        Lead? label = null;
        Lead? intro = null;
        var depth = 0;
        var labelDepth = 0;
        var whole = Math.Clamp(budget / 4, 40, 160);
        var chunk = Math.Clamp(budget / 3, 40, 120);

        void Add(Kind kind, string body, Group? group = null)
        {
            var visible = kind == Kind.Code ? body : FocusLexicon.Visible(body);
            if (!visible.Any(char.IsLetterOrDigit))
            {
                return;
            }

            passages.Add(new Passage(kind, body)
            {
                Index = passages.Count,
                Visible = visible,
                Lower = visible.ToLowerInvariant(),
                Section = section,
                Label = label,
                Intro = intro,
                Group = group,
                Depth = depth++,
                LabelDepth = labelDepth++,
                Cost = TokenEstimator.Estimate(body) + 1,
                // A long single cell full of names is typically a flattened index of the page.
                Navigation = kind == Kind.Table
                    ? !body.Contains('\n') && FocusRetention.IsIndexTable(body)
                    : kind is Kind.Item or Kind.Prose && IsNavigation(body, visible),
            });
        }

        for (var b = 0; b < blocks.Count; b++)
        {
            var block = blocks[b];
            var next = b + 1 < blocks.Count ? blocks[b + 1] : null;
            var joined = string.Join('\n', block.Lines);

            switch (block.Type)
            {
                case "heading":
                    if (CalloutHeading().IsMatch(joined))
                    {
                        continue;
                    }

                    while (stack.Count > 0 && stack[^1].Level >= block.Level)
                    {
                        stack.RemoveAt(stack.Count - 1);
                    }

                    section = new Heading(block.Level, joined);
                    stack.Add(section);
                    section.Path = [.. stack];
                    headings.Add(section);
                    label = intro = null;
                    depth = labelDepth = 0;
                    continue;

                case "para":
                    intro = null;
                    if (next is not null && next.Type != "heading" && IsLabel(joined))
                    {
                        // Consecutive labels ("-e", "--edit") name the same entry.
                        var outer = label is not null && labelDepth == 0 && b > 0 && blocks[b - 1].Type == "para" ? label : null;
                        label = new Lead(joined, true) { Outer = outer };
                        labelDepth = 0;
                        continue;
                    }

                    if (next is { Type: "code" or "list" or "steps" or "table" } || (next is { Type: "para" } && b + 2 < blocks.Count && blocks[b + 2].Type == "code" && IsCaption(next.Lines)))
                    {
                        var lead = joined;
                        var after = next;
                        var skip = 0;
                        if (next.Type == "para")
                        {
                            lead = joined + "\n\n" + string.Join('\n', next.Lines);
                            after = blocks[b + 2];
                            skip = 1;
                        }

                        var endsOpen = joined.TrimEnd('*', '_', ' ').EndsWith(':') || joined.EndsWith('：');
                        if ((endsOpen || (after.Type == "code" && skip == 1)) && TokenEstimator.Estimate(lead) <= Math.Max(60, budget / 2))
                        {
                            var before = passages.Count;
                            Add(Kind.Prose, lead);
                            if (passages.Count > before)
                            {
                                intro = new Lead(lead, false) { Owner = passages[^1] };
                            }

                            b += skip;
                            continue;
                        }
                    }

                    if (IsLooseCode(block.Lines))
                    {
                        Add(Kind.Code, joined);
                        continue;
                    }

                    if (label is not null && labelDepth > 6)
                    {
                        label = null;
                    }

                    foreach (var part in SplitProse(joined, Math.Max(chunk * 2, 240)))
                    {
                        Add(Kind.Prose, part);
                    }

                    continue;

                case "table":
                    AddTable(block.Lines, whole, next, Add, ref label, ref labelDepth);
                    break;

                case "steps":
                case "list":
                    var cost = TokenEstimator.Estimate(joined);
                    var group = new Group(Kind.Item, string.Empty, string.Empty);
                    if (block.Type == "steps" && block.Lines.Count > 1 && cost <= Math.Max(budget, 400))
                    {
                        Add(Kind.Steps, joined);
                    }
                    else if (cost <= whole && !block.Lines.All(item => IsNavigation(item, FocusLexicon.Visible(item))))
                    {
                        Add(Kind.Item, joined);
                    }
                    else
                    {
                        foreach (var item in block.Lines)
                        {
                            Add(Kind.Item, item, group);
                        }
                    }

                    break;

                case "code":
                    var body = block.Lines.Skip(1).ToList();
                    while (body.Count > 0 && body[^1].Length == 0)
                    {
                        body.RemoveAt(body.Count - 1);
                    }

                    var code = new Group(Kind.Code, block.Lines[0], FenceOf(block.Lines[0])!);
                    var all = string.Join('\n', body);
                    if (TokenEstimator.Estimate(all) <= Math.Max(whole, Math.Min(budget / 2, 200)))
                    {
                        Add(Kind.Code, all, code);
                    }
                    else
                    {
                        foreach (var part in SplitCode(body, chunk))
                        {
                            Add(Kind.Code, part, code);
                        }
                    }

                    break;
            }

            intro = null;
        }
        return passages;
    }

    private static void AddTable(List<string> rows, int whole, Block? next, Action<Kind, string, Group?> add, ref Lead? label, ref int labelDepth)
    {
        var all = string.Join('\n', rows);
        // "| Syntax: | name args; |" followed by prose is the header of a reference entry.
        var entry = rows.FindIndex(row => KeyValueRow().IsMatch(row));
        if (entry >= 0 && rows.Count - entry <= 6 && next is { Type: "para" })
        {
            var header = string.Join('\n', rows.Skip(entry));
            if (TokenEstimator.Estimate(header) <= 80)
            {
                label = new Lead(header, true);
                labelDepth = 0;
                return;
            }
        }

        var hasHeader = rows.Count >= 2 && SeparatorRow().IsMatch(rows[1]);
        var body = hasHeader ? rows.Skip(2).ToList() : rows;
        if (body.Count == 0)
        {
            add(Kind.Table, rows[0], null);
            return;
        }

        if (!hasHeader || body.Count <= 2 || TokenEstimator.Estimate(all) <= whole)
        {
            add(Kind.Table, all, null);
            return;
        }

        var group = new Group(Kind.Row, rows[0] + "\n" + rows[1], string.Empty);
        foreach (var row in body)
        {
            add(Kind.Row, row, group);
        }
    }

    private static bool IsCaption(List<string> lines) =>
        lines.Count == 1 && lines[0].Length <= 40 && !lines[0].Trim().Contains(' ');

    private static bool IsLabel(string block)
    {
        if (block.Contains('\n') || block.StartsWith('>') || char.IsWhiteSpace(block[0]))
        {
            return false;
        }

        var visible = FocusLexicon.Visible(block).Trim().TrimEnd('¶', '#', '§', ' ');
        if (visible.Length == 0 || visible.EndsWith(':') || visible.EndsWith(":**", StringComparison.Ordinal))
        {
            return false;
        }

        var bare = visible.Replace("**", string.Empty, StringComparison.Ordinal).Replace("`", string.Empty, StringComparison.Ordinal);
        if (!bare.Any(char.IsLetter) || bare.IndexOfAny(['{', '}', ';', '。', '！', '？']) >= 0)
        {
            return false;
        }

        if (bare.Length <= 800 && !bare.EndsWith('.') && SignatureRegex().IsMatch(bare)
            && (bare.EndsWith(')') || SignatureTail().IsMatch(bare)))
        {
            return true;
        }

        if (visible.Length > 90 || (visible.Length > 24 && visible.Any(FocusLexicon.IsSpaceless)))
        {
            return false;
        }

        var words = visible.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        if (MarkedLabel().IsMatch(visible))
        {
            return words <= 8 && !char.IsDigit(bare[0]);
        }

        // A bare name on its own line, such as "max_connections (integer)" or "--verbose".
        return words <= 4 && BareLabel().IsMatch(visible);
    }

    private static bool IsLooseCode(List<string> lines)
    {
        var first = lines[0].TrimStart();
        if (first.StartsWith(">>>", StringComparison.Ordinal) || first.StartsWith("\\>>>", StringComparison.Ordinal)
            || first.StartsWith("$ ", StringComparison.Ordinal) || first.StartsWith('{'))
        {
            return true;
        }

        // Some manuals quote their examples instead of fencing them.
        if (first.StartsWith("> ", StringComparison.Ordinal) && first.Length < 200 && !first.TrimEnd().EndsWith('.')
            && (first.Contains("\\_", StringComparison.Ordinal) || first.Contains('$') || first.Contains('{')))
        {
            return true;
        }

        if (lines.Count == 1)
        {
            var t = first.TrimEnd();
            return (t.StartsWith('`') && t.EndsWith('`') && (t.Length > 90 || t.IndexOfAny(['{', '}', ';']) >= 0))
                || (t.Length > 80 && t.StartsWith("function ", StringComparison.Ordinal) && SignatureRegex().IsMatch(t.Replace("**", string.Empty, StringComparison.Ordinal)))
                || (t.Length > 120 && t.Count(c => c == ';') >= 3 && t.Contains('{'));
        }

        var codeish = lines.Count(l => l.StartsWith("  ", StringComparison.Ordinal) || CodeLine().IsMatch(l));
        return codeish * 2 >= lines.Count;
    }

    private static bool IsNavigation(string body, string visible)
    {
        if (!body.Contains("](", StringComparison.Ordinal))
        {
            return false;
        }

        var outside = LinkStrip().Replace(body, string.Empty).Count(char.IsLetterOrDigit);
        var total = visible.Count(char.IsLetterOrDigit);
        return total > 0 && outside <= total * 0.15;
    }

    private static IEnumerable<string> SplitProse(string text, int limit)
    {
        if (TokenEstimator.Estimate(text) <= limit * 3 / 2)
        {
            yield return text;
            yield break;
        }

        var current = new StringBuilder();
        var cost = 0;
        foreach (var sentence in Sentences(text))
        {
            var c = TokenEstimator.Estimate(sentence);
            if (cost > 0 && cost + c > limit)
            {
                yield return current.ToString().Trim();
                current.Clear();
                cost = 0;
            }

            current.Append(sentence);
            cost += c;
        }

        if (current.ToString().Trim() is { Length: > 0 } rest)
        {
            yield return rest;
        }
    }

    private static List<string> Sentences(string text)
    {
        var parts = new List<string>();
        var start = 0;
        foreach (Match m in SentenceEnd().Matches(text))
        {
            var end = m.Index + m.Length;
            // Keep link targets whole.
            var piece = text[start..end];
            if (piece.Count(c => c == '(') > piece.Count(c => c == ')') && piece.Contains("](", StringComparison.Ordinal))
            {
                continue;
            }

            parts.Add(piece);
            start = end;
        }

        if (start < text.Length)
        {
            parts.Add(text[start..]);
        }

        return parts;
    }

    private static List<string> SplitCode(List<string> lines, int limit)
    {
        var parts = new List<string>();
        var current = new List<string>();
        var cost = 0;
        void Flush()
        {
            var part = string.Join('\n', current).Trim('\n');
            if (part.Length > 0)
            {
                parts.Add(part);
            }

            current.Clear();
            cost = 0;
        }

        foreach (var line in lines)
        {
            var c = TokenEstimator.Estimate(line) + 1;
            if (c > limit * 2)
            {
                Flush();
                parts.AddRange(CutLong(line, limit));
                continue;
            }

            if (cost > 0 && (cost + c > limit || (line.Trim().Length == 0 && cost >= limit / 3)))
            {
                Flush();
            }

            if (current.Count > 0 || line.Trim().Length > 0)
            {
                current.Add(line);
                cost += c;
            }
        }

        Flush();
        return parts;
    }

    private static IEnumerable<string> CutLong(string line, int limit)
    {
        var at = 0;
        var width = limit * TokenEstimator.ApproxCharsPerToken * 2;
        while (at < line.Length)
        {
            var rest = line[at..Utf16Boundary.PrefixLength(line, at + width)];
            if (at + rest.Length == line.Length && TokenEstimator.Estimate(rest) <= limit * 3 / 2)
            {
                yield return rest;
                yield break;
            }

            var cut = Math.Max(1, TokenEstimator.CharBudgetForTokens(rest, limit));
            var space = rest.LastIndexOfAny([' ', ';', ')'], cut - 1, Math.Max(1, cut / 3));
            if (space > 0)
            {
                cut = space + 1;
            }

            yield return rest[..cut];
            at += cut;
        }
    }

    // ---------------------------------------------------------------- scoring

    private static void Index(List<Passage> passages, List<Heading> headings, Query query)
    {
        var n = query.Terms.Count;
        var cache = new Dictionary<string, (int Term, double Weight)[]>(StringComparer.Ordinal);
        var keys = new List<string>();

        (int, double)[] Lookup(string key)
        {
            if (cache.TryGetValue(key, out var hit))
            {
                return hit;
            }

            List<(int, double)>? found = null;
            for (var t = 0; t < n; t++)
            {
                var term = query.Terms[t];
                if (term.Forms.TryGetValue(key, out var w))
                {
                    (found ??= []).Add((t, w));
                }
                else if (!term.Identifier && SoftMatch(term.Key, key))
                {
                    (found ??= []).Add((t, 0.6));
                }
            }

            return cache[key] = found is null ? [] : [.. found];
        }

        double[] Count(string visible, out int length)
        {
            var tf = new double[n];
            var words = FocusLexicon.Words(visible);
            length = words.Count;
            var best = new double[n];
            foreach (var word in words)
            {
                keys.Clear();
                FocusLexicon.AddKeys(word, keys);
                if (keys.Count == 1)
                {
                    foreach (var (t, w) in Lookup(keys[0]))
                    {
                        tf[t] += w;
                    }

                    continue;
                }

                Array.Clear(best);
                foreach (var key in keys)
                {
                    foreach (var (t, w) in Lookup(key))
                    {
                        // Several parts of one identifier add up but stay below an exact hit.
                        best[t] = w >= 1 || best[t] >= 1 ? 1.0
                            : query.Terms[t].Identifier ? Math.Min(0.7, best[t] + w) : Math.Max(best[t], w);
                    }
                }

                for (var t = 0; t < n; t++)
                {
                    tf[t] += best[t];
                }
            }

            return tf;
        }

        foreach (var heading in headings)
        {
            heading.Tf = Count(FocusLexicon.Visible(heading.Line), out heading.Words);
        }

        var done = new HashSet<object>();
        foreach (var p in passages)
        {
            p.Tf = Count(p.Visible, out p.Length);
            for (var lead = p.Label; lead is not null && done.Add(lead); lead = lead.Outer)
            {
                lead.Tf = Count(FocusLexicon.Visible(lead.Text), out _);
            }

            if (p.Intro is not null && done.Add(p.Intro))
            {
                p.Intro.Tf = Count(FocusLexicon.Visible(p.Intro.Text), out _);
            }

            if (p.Group is { Kind: Kind.Row } g && done.Add(g))
            {
                g.Tf = Count(FocusLexicon.Visible(g.Open), out _);
            }

            if (p.Section is not null)
            {
                foreach (var h in p.Section.Path)
                {
                    h.Covered++;
                }
            }
        }
    }

    // "differ" ~ "difference", "вычисляем" ~ "вычислен".
    private static bool SoftMatch(string term, string key)
    {
        var min = Math.Min(term.Length, key.Length);
        if (min < 5 || term[0] != key[0] || !char.IsLetter(key[^1]))
        {
            return false;
        }

        var common = 0;
        while (common < min && term[common] == key[common])
        {
            common++;
        }

        return common == min ? Math.Abs(term.Length - key.Length) <= 4 : common >= 6 && common >= min - 1;
    }

    private static double ContextTf(Passage p, int t, int total)
    {
        var tf = 0.0;
        if (p.Section is not null)
        {
            var path = p.Section.Path;
            for (var i = path.Length - 1; i >= 0; i--)
            {
                var h = path[i];
                // A heading over most of the page says little about any one passage.
                if (h.Tf[t] <= 0 || h.Level == 1 || (h.Covered * 4 >= total * 3 && total > 6))
                {
                    continue;
                }

                var near = i == path.Length - 1 ? 1.0 : 0.6;
                tf = Math.Max(tf, Math.Min(1, h.Tf[t]) * near * (1.0 / (1 + 0.12 * p.Depth)));
            }
        }

        for (var lead = p.Label; lead is not null; lead = lead.Outer)
        {
            if (lead.Tf[t] > 0)
            {
                tf = Math.Max(tf, Math.Min(1, lead.Tf[t]) * 1.5 / (1 + 0.35 * p.LabelDepth));
            }
        }

        if (p.Intro is not null && p.Intro.Tf[t] > 0)
        {
            tf = Math.Max(tf, Math.Min(1, p.Intro.Tf[t]) * 0.6);
        }

        if (p.Group is { Tf.Length: > 0 } g && g.Tf[t] > 0)
        {
            tf = Math.Max(tf, Math.Min(1, g.Tf[t]) * 0.5);
        }

        return tf;
    }

    private static bool Score(List<Passage> passages, List<Heading> headings, Query query)
    {
        var terms = query.Terms;
        var total = passages.Count;
        var df = new int[terms.Count];
        for (var t = 0; t < terms.Count; t++)
        {
            if (terms[t].Identifier)
            {
                terms[t].Exact = passages.Any(p => p.Tf[t] >= 1 || RawContext(p, t) >= 1);
            }
        }

        foreach (var p in passages)
        {
            for (var t = 0; t < terms.Count; t++)
            {
                if (p.Tf[t] >= (terms[t].Exact ? 1 : 0.3) || RawContext(p, t) >= (terms[t].Exact ? 1 : 0.3))
                {
                    df[t]++;
                }
            }
        }

        if (df.All(d => d == 0))
        {
            return false;
        }

        // When the only identifiers asked for are absent, other words would pick a lookalike.
        var identifiers = Enumerable.Range(0, terms.Count).Where(t => terms[t].Identifier).ToList();
        if (identifiers.Count > 0 && identifiers.All(t => df[t] == 0)
            && !Enumerable.Range(0, terms.Count).Any(t => !terms[t].Identifier && terms[t].Weight >= 1 && df[t] > 0))
        {
            return false;
        }

        var mass = 0.0;
        var strongest = 0.0;
        for (var t = 0; t < terms.Count; t++)
        {
            if (df[t] == 0)
            {
                continue;
            }

            // The floor keeps the subject of the page meaningful even when most passages repeat it.
            terms[t].Idf = 0.5 + Math.Log(1 + (total - df[t] + 0.5) / (df[t] + 0.5));
            terms[t].Mass = terms[t].Idf * terms[t].Weight;
            if (!terms[t].Hint)
            {
                strongest = Math.Max(strongest, terms[t].Mass);
            }
        }

        var title = headings.FirstOrDefault(h => h.Level == 1);
        if (title is not null)
        {
            // In "git commit --amend" on the git-commit page, the flag is what narrows the search.
            var narrows = Enumerable.Range(0, terms.Count).Any(t => terms[t].Exact && title.Tf[t] < 1);
            for (var t = 0; t < terms.Count; t++)
            {
                if (title.Tf[t] < 1)
                {
                    continue;
                }

                if (terms[t].Identifier)
                {
                    // Inside its own page a qualified name goes by its short name.
                    terms[t].Exact = false;
                    foreach (var form in terms[t].Forms.Where(f => f.Value >= 0.6).Select(f => f.Key).ToList())
                    {
                        terms[t].Forms[form] = 1.0;
                    }
                }
                else if (narrows)
                {
                    terms[t].Mass *= 0.4;
                }
            }

            strongest = terms.Where(term => !term.Hint).Select(term => term.Mass).DefaultIfEmpty(0).Max();
        }

        foreach (var term in terms)
        {
            if (term.Hint)
            {
                term.Mass = Math.Min(term.Mass, strongest * 0.35);
            }

            mass += term.Mass;
        }

        var average = Math.Max(4, passages.Average(p => (double)p.Length));
        var subjects = Enumerable.Range(0, terms.Count).Where(t => !terms[t].Hint && terms[t].Mass > 0).ToList();
        var aboutPage = title is not null && subjects.Count > 0
            && subjects.Count(t => title.Tf[t] >= 0.5) * 2 >= subjects.Count
            && subjects.All(t => !terms[t].Identifier || title.Tf[t] >= 1);
        var explains = query.Definition || (!query.HowTo && !query.Quantity && subjects.Count <= 2);
        var proseSeen = 0;

        foreach (var p in passages)
        {
            var norm = K1 * (1 - B + B * Math.Max(p.Length, 6) / average);
            var score = 0.0;
            var covered = 0.0;
            var defines = 1.0;
            for (var t = 0; t < terms.Count; t++)
            {
                if (terms[t].Mass <= 0)
                {
                    continue;
                }

                var body = Math.Min(p.Tf[t], 3);
                var context = ContextTf(p, t, total);
                if (terms[t].Identifier && !terms[t].Exact && title is not null && title.Tf[t] >= 1)
                {
                    body = Math.Min(3, body * 1.7);
                    context *= context > 0 && RawContext(p, t) >= 0.6 ? 1.5 : 1;
                }
                if (terms[t].Exact)
                {
                    // With the exact name on the page, lookalikes such as proxy_pass_header matter little.
                    body = p.Tf[t] >= 1 ? body : body * 0.4;
                    context = RawContext(p, t) >= 1 ? context : context * 0.4;
                }

                if (body + context <= 0)
                {
                    continue;
                }

                // Context is not diluted by the length of the body.
                var bm = body * (K1 + 1) / (body + norm) + context * (K1 + 1) / (context + K1) * (body > 0 ? 0.5 : 1.0);
                score += terms[t].Mass * bm;
                covered += terms[t].Mass * Math.Min(1, Math.Max(body, context * 1.5));
                if (terms[t].Identifier)
                {
                    defines = Math.Max(defines, EntryBoost(p, terms[t].Key));
                }
                else if (terms[t].Hint && query.Definition && p.Depth == 0 && p.Section is { Level: > 1, Covered: <= 8, Words: <= 3 } s && s.Tf[t] >= 1
                    && !subjects.Any(other => s.Tf[other] > 0))
                {
                    // "What does X return" points at a "Return value" section.
                    defines = Math.Max(defines, 2.5);
                }
                else if (!terms[t].Hint && (body >= 1 || context > 0))
                {
                    defines = Math.Max(defines, NamedBoost(p, terms[t].Key));
                }
            }

            if (score <= 0)
            {
                continue;
            }

            var isProse = p.Kind == Kind.Prose && !p.Navigation && p.Length >= 8;
            var rank = proseSeen;
            if (isProse && covered > 0)
            {
                proseSeen++;
            }

            p.Coverage = covered / mass;
            score *= 0.25 + 0.75 * p.Coverage * p.Coverage;

            score *= defines;

            foreach (var (a, b) in query.Pairs)
            {
                if (Adjacent(p.Lower, a, b))
                {
                    score *= 1.25;
                }
            }

            if (p.Navigation)
            {
                score *= 0.3;
            }
            else if (p.Kind == Kind.Code && (p.Intro is null || !query.HowTo))
            {
                score *= query.HowTo ? 0.9 : query.Definition ? 0.5 : p.Intro is null ? 0.65 : 0.85;
            }
            else if (p.Kind == Kind.Table && p.Length < 12)
            {
                score *= 0.7;
            }
            else if (p.Length < 4 && p.Kind == Kind.Prose)
            {
                score *= 0.5;
            }

            if (query.Quantity && HasFigure(p))
            {
                score *= 1.4;
            }

            if (explains && isProse && !query.Quantity)
            {
                if (Definitional().IsMatch(p.Lower))
                {
                    score *= 1.25;
                }

                if (aboutPage && rank < 3)
                {
                    score *= (rank == 0 ? 2.6 : rank == 1 ? 1.9 : 1.5) * (query.Definition ? 1.0 : 0.8);
                }
            }

            // Earlier passages win near ties.
            p.Score = score * (1 - 0.1 * p.Index / total);
        }

        return passages.Any(p => p.Score > 0);
    }

    private static bool HasFigure(Passage p) =>
        p.Kind == Kind.Row ? p.Visible.Any(char.IsDigit) : Figure().IsMatch(p.Lower);

    private static bool Adjacent(string lower, string a, string b)
    {
        var at = lower.IndexOf(a, StringComparison.Ordinal);
        while (at >= 0)
        {
            var from = at + a.Length;
            var next = lower.IndexOf(b, from, Math.Min(lower.Length - from, b.Length + 8), StringComparison.Ordinal);
            if (next >= 0 && (at == 0 || !char.IsLetter(lower[at - 1])) && !char.IsLetter(lower[next - 1])
                && lower.AsSpan(from, next - from).Count(' ') <= 1)
            {
                return true;
            }

            at = lower.IndexOf(a, from, StringComparison.Ordinal);
        }

        return false;
    }

    private static double RawContext(Passage p, int t)
    {
        var tf = 0.0;
        if (p.Section is not null && p.Section.Level > 1)
        {
            tf = p.Section.Tf[t];
        }

        for (var lead = p.Label; lead is not null && p.LabelDepth <= 3; lead = lead.Outer)
        {
            tf = Math.Max(tf, lead.Tf[t]);
        }

        return p.Intro is null ? tf : Math.Max(tf, p.Intro.Tf[t]);
    }

    /// <summary>Favors the entry that defines an identifier over passages that merely mention it.</summary>
    private static double EntryBoost(Passage p, string key)
    {
        if (p.LabelDepth <= 1)
        {
            for (var lead = p.Label; lead is not null; lead = lead.Outer)
            {
                if (LeadsWith(FocusLexicon.Visible(lead.Text), key, lead.Text.StartsWith('|') ? 2 : 1))
                {
                    return p.LabelDepth == 0 ? 3.0 : 1.6;
                }
            }
        }

        var boost = 1.0;
        if (p.Section is { Level: > 1 } && p.Kind != Kind.Code && p.Length >= 6
            && LeadsWith(FocusLexicon.Visible(p.Section.Line), key, 3))
        {
            boost = p.Kind == Kind.Prose ? 1.8 : 1.4;
        }

        if (p.Kind is Kind.Row or Kind.Item or Kind.Prose && LeadsWith(p.Visible, key, 1))
        {
            boost = Math.Max(boost, 1.5);
        }

        return boost;
    }

    /// <summary>A milder boost for a plain word that opens a definition such as "`noeviction`: …".</summary>
    private static double NamedBoost(Passage p, string stem)
    {
        if (p.Label is not null && p.LabelDepth <= 1)
        {
            var words = FocusLexicon.Words(FocusLexicon.Visible(p.Label.Text));
            if (words.Count > 0 && words[0].Parts.Length > 0 && FocusLexicon.Stem(words[0].Parts[0]) == stem)
            {
                return p.LabelDepth == 0 ? 1.8 : 1.4;
            }
        }

        if (p.Kind is Kind.Row or Kind.Item)
        {
            var m = EntryName().Match(p.Visible);
            if (m.Success && FocusLexicon.Words(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value) is { Count: 1 } words && words[0].Key == stem)
            {
                return 1.6;
            }
        }

        return 1.0;
    }

    private static bool LeadsWith(string visible, string key, int within)
    {
        var head = visible[..Utf16Boundary.PrefixLength(visible, 160)];
        if (!head.Contains(key, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var keys = new List<string>();
        foreach (var word in FocusLexicon.Words(head).Where(w => !SignatureKeywords.Contains(w.Key)).Take(within))
        {
            FocusLexicon.AddKeys(word, keys);
        }

        return keys.Contains(key);
    }

    /// <summary>
    /// On a reference page with one "Return value" section per method, keeps only the sections
    /// that belong to the methods named in the query.
    /// </summary>
    private static void ScopeReturnSections(List<Passage> passages, List<Heading> headings, Query query)
    {
        var sections = headings
            .Where(h => h.Path.Length > 1 && h.Covered > 0
                && ReturnHeading().IsMatch(FocusLexicon.Visible(h.Line).TrimStart('#', ' ')))
            .ToList();
        if (sections.Count < 2)
        {
            return;
        }

        var affinity = new double[sections.Count];
        var matched = sections.Select(_ => new List<int>()).ToArray();
        for (var t = 0; t < query.Terms.Count; t++)
        {
            var term = query.Terms[t];
            // Weak words such as "get" or "create" still name methods; the question's own words do not.
            if (term.Mass <= 0 || term.Key is "return" or "valu" or "value" or "method" or "function" or "type"
                || term.Key.StartsWith("возвра", StringComparison.Ordinal))
            {
                continue;
            }

            var index = t;
            var strength = sections
                .Select(s => s.Path.Take(s.Path.Length - 1).Max(h => h.Tf[index]))
                .ToArray();
            // A synonym or a shared prefix counts only when no heading has the name itself.
            var need = strength.Any(s => s >= 1) ? 1.0 : term.Identifier ? 0.6 : 0.5;
            var hits = strength.Select(s => s >= need).ToArray();
            var count = hits.Count(hit => hit);
            if (count == 0 || count == sections.Count)
            {
                continue;
            }

            for (var i = 0; i < sections.Count; i++)
            {
                if (hits[i])
                {
                    affinity[i] += term.Mass / count;
                    matched[i].Add(t);
                }
            }
        }

        var top = affinity.Max();
        // When the named identifier owns none of these sections, other words would pick a stranger.
        if (top <= 0 || (query.Terms.Any(term => term.Identifier && term.Mass > 0)
            && !Enumerable.Range(0, query.Terms.Count).Any(t => query.Terms[t].Identifier
                && sections.Any(s => s.Path.Take(s.Path.Length - 1).Any(h => h.Tf[t] >= 0.6)))))
        {
            return;
        }

        var owned = new HashSet<Heading>();
        Heading? first = null;
        var foreign = new HashSet<Heading>();
        var explained = new HashSet<int>();
        foreach (var i in Enumerable.Range(0, sections.Count).OrderByDescending(i => affinity[i]))
        {
            // A second method in the same question keeps its own section.
            if (affinity[i] >= top * 0.99 || matched[i].Any(t => !explained.Contains(t) && !query.Terms[t].Hint))
            {
                first ??= sections[i];
                owned.Add(sections[i]);
                explained.UnionWith(matched[i]);
            }
            else
            {
                foreign.Add(sections[i]);
            }
        }

        var best = passages.MaxBy(p => p.Score)!;
        var (bestScore, bestCoverage) = (best.Score, best.Coverage);
        foreach (var p in passages)
        {
            if (p.Section is null)
            {
                continue;
            }

            if (p.Section.Path.Any(foreign.Contains))
            {
                p.Score = 0;
            }
            else if (owned.Contains(p.Section) && p.Depth == 0 && !p.Navigation)
            {
                p.Score = Math.Max(p.Score, bestScore * (p.Section == first ? 1.05 : 0.8));
                p.Coverage = Math.Max(p.Coverage, bestCoverage);
            }
        }
    }

    private static void BoostFragment(string source, string? focusQuery, string? fragment, List<Passage> passages)
    {
        if (string.IsNullOrWhiteSpace(fragment))
        {
            return;
        }

        var selection = SectionRanker.Select(SectionIndex.Build(source), focusQuery, fragment);
        if (!selection.FragmentResolved || selection.Section is null)
        {
            return;
        }

        var line = selection.Section.Text.TrimStart().Split('\n', 2)[0].Trim();
        var best = passages.Max(p => p.Score);
        foreach (var p in passages)
        {
            if (p.Section is not null && p.Section.Path.Any(h => h.Line == line))
            {
                p.Score = p.Score * 2 + best * 0.5 / (1 + 0.2 * p.Depth);
            }
        }
    }

    // ---------------------------------------------------------------- packing

    private static PassageSelection? Pack(List<Passage> passages, Query query, int budget)
    {
        var ranked = passages.Where(p => p.Score > 0).OrderByDescending(p => p.Score).ThenBy(p => p.Index).ToList();
        var best = ranked[0];
        var room = budget - 2;
        var packer = new Packer(room);
        var answer = packer.CostOf(best);
        var clipped = false;

        if (!packer.TryAdd(best))
        {
            // Half a procedure misleads; the caller reports that omission instead.
            if (best.Kind == Kind.Steps)
            {
                return null;
            }

            packer.Lean = true;
            if (best.Label is { } label && label.Cost > room / 4 && !label.Text.Contains('\n'))
            {
                // A long signature is less useful than the description under it.
                var brief = FocusLexicon.Visible(label.Text);
                var open = brief.IndexOf('(');
                label.Text = open > 0 ? brief[..open] + "(…)" : HardCut(brief, query, room / 4);
                label.Cost = TokenEstimator.Estimate(label.Text) + 1;
            }

            if (!packer.TryAdd(best))
            {
                var space = room - packer.OverheadOf(best);
                if (space < 24)
                {
                    return null;
                }

                var cut = Clip(best, query, space);
                if (cut is null || !packer.TryAdd(best, cut))
                {
                    return null;
                }

                clipped = true;
            }
        }

        var taken = new HashSet<string>(StringComparer.Ordinal) { best.Lower };
        var chosen = new List<HashSet<string>> { Vocabulary(best) };
        var floor = best.Score * 0.3;
        var count = 1;

        // The passage right after the best one usually continues the answer.
        var follow = Neighbor(passages, best, 1);
        var leads = follow?.Intro?.Owner == best;
        if (leads && follow!.Kind == Kind.Steps && !packer.TryAdd(follow))
        {
            return null;
        }

        if (leads)
        {
            answer += follow!.Cost;
        }

        if (follow is not null && (leads || (follow.Kind != Kind.Row && follow.Cost <= room / 3)) && packer.TryAdd(follow))
        {
            taken.Add(follow.Lower);
        }
        else if (leads && !clipped)
        {
            var space = room - packer.Used - packer.OverheadOf(follow!);
            if (space >= 24 && Clip(follow!, query, space) is { } cut && packer.TryAdd(follow!, cut))
            {
                clipped = true;
            }
        }

        foreach (var p in ranked.Skip(1))
        {
            if (p.Score < floor || count >= MaxPassages)
            {
                break;
            }

            if (p.Kept is not null || taken.Contains(p.Lower))
            {
                continue;
            }

            // Tabbed docs repeat the same explanation for each language.
            var words = Vocabulary(p);
            if (p.Kind == Kind.Prose && chosen.Any(other => Repeats(words, other)))
            {
                continue;
            }

            if (packer.TryAdd(p))
            {
                taken.Add(p.Lower);
                chosen.Add(words);
                count++;
            }
        }

        // Every query term deserves at least one passage.
        for (var t = 0; t < query.Terms.Count; t++)
        {
            var term = t;
            if (query.Terms[t].Weight < 1 || passages.Any(p => p.Kept is not null && (p.Tf[term] >= 0.5 || ContextTf(p, term, passages.Count) >= 0.3)))
            {
                continue;
            }

            var extra = ranked.FirstOrDefault(p => p.Tf[term] >= 0.5 && !p.Navigation);
            if (extra is not null)
            {
                packer.TryAdd(extra);
            }
        }

        // Spend what is left on context around the strongest passages and on weaker matches.
        foreach (var anchor in ranked.Where(p => p.Kept is not null).Take(4).ToList())
        {
            for (var step = 1; step <= 3 && packer.Used < room * 0.85; step++)
            {
                var after = Neighbor(passages, anchor, step);
                if (after is null || after.Kind == Kind.Row || after.Navigation)
                {
                    break;
                }

                if (after.Kept is null && !packer.TryAdd(after))
                {
                    break;
                }
            }

            var before = Neighbor(passages, anchor, -1);
            if (before is { Kept: null, Navigation: false, Kind: Kind.Prose } && packer.Used < room * 0.85)
            {
                packer.TryAdd(before);
            }
        }

        foreach (var p in ranked)
        {
            if (packer.Used >= room * 0.85 || count >= MaxPassages || p.Score < best.Score * 0.1)
            {
                break;
            }

            if (p.Kept is null && !p.Navigation && !taken.Contains(p.Lower) && packer.TryAdd(p))
            {
                taken.Add(p.Lower);
                count++;
            }
        }

        // A lead-in without anything after it dangles.
        var led = passages.Where(p => p.Kept is not null && p.Intro?.Owner is not null).Select(p => p.Intro!.Owner!).ToHashSet();
        foreach (var p in passages)
        {
            if (p.Kept is not null && p != best && !led.Contains(p) && Neighbor(passages, p, 1) is { } next
                && next.Intro?.Owner == p && !packer.TryAdd(next))
            {
                p.Kept = null;
            }
        }

        var output = Render(passages, packer.Lean);
        while (TokenEstimator.Estimate(output) > budget && packer.DropLast(best))
        {
            output = Render(passages, packer.Lean);
        }

        var asked = query.Terms.Where(t => !t.Hint).ToList();
        var present = asked.Count == 0 ? 1.0 : asked.Count(t => t.Mass > 0) / (double)asked.Count;
        return TokenEstimator.Estimate(output) <= budget && output.Length > 0
            ? new PassageSelection(output, answer, clipped, best.Coverage * present)
            : null;
    }

    private static HashSet<string> Vocabulary(Passage p) =>
        p.Lower.Split([' ', ',', '.', '`', '*', '(', ')', '\n'], StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.Ordinal);

    private static bool Repeats(HashSet<string> a, HashSet<string> b) =>
        a.Count >= 8 && b.Count >= 8 && a.Count(b.Contains) >= 0.8 * Math.Max(a.Count, b.Count);

    private static Passage? Neighbor(List<Passage> passages, Passage p, int step)
    {
        var i = p.Index + step;
        if (i < 0 || i >= passages.Count)
        {
            return null;
        }

        var other = passages[i];
        return other.Section == p.Section && other.Label == p.Label ? other : null;
    }

    private sealed class Packer(int room)
    {
        private readonly HashSet<object> _shown = [];
        private readonly List<Passage> _order = [];
        public int Used { get; private set; }
        public bool Lean { get; set; }

        public int CostOf(Passage p) => p.Cost + OverheadOf(p);

        public int OverheadOf(Passage p) =>
            Context(p, Lean).Sum(c => _shown.Contains(c.Key) ? 0 : c.Cost)
            + (p.Intro?.Owner is { Kept: null } owner ? owner.Cost : 0);

        public bool TryAdd(Passage p, string? text = null)
        {
            var cost = (text is null ? p.Cost : TokenEstimator.Estimate(text) + 1) + OverheadOf(p);
            if (Used + cost > room)
            {
                return false;
            }

            Used += cost;
            p.Kept = text ?? p.Text;
            if (p.Intro?.Owner is { Kept: null } owner)
            {
                owner.Kept = owner.Text;
            }
            foreach (var c in Context(p, Lean))
            {
                _shown.Add(c.Key);
            }

            _order.Add(p);
            return true;
        }

        public bool DropLast(Passage keep)
        {
            var last = _order.LastOrDefault(p => p != keep && p != keep.Intro?.Owner);
            if (last is null)
            {
                return false;
            }

            last.Kept = null;
            _order.Remove(last);
            return true;
        }
    }

    private static IEnumerable<(object Key, int Cost)> Context(Passage p, bool lean)
    {
        foreach (var h in ShownHeadings(p, lean))
        {
            yield return (h, h.Cost);
        }

        foreach (var lead in ShownLeads(p))
        {
            yield return (lead, lead.Cost);
        }

        if (p.Group is { Open.Length: > 0 } g)
        {
            yield return (g, g.Cost);
        }
    }

    private static IEnumerable<Heading> ShownHeadings(Passage p, bool lean)
    {
        if (p.Section is null)
        {
            return [];
        }

        return lean ? [p.Section] : p.Section.Path;
    }

    private static IEnumerable<Lead> ShownLeads(Passage p)
    {
        if (p.Label is not null && p.LabelDepth <= 3)
        {
            if (p.Label.Outer is not null)
            {
                yield return p.Label.Outer;
            }

            yield return p.Label;
        }
    }

    private static string Render(List<Passage> passages, bool lean)
    {
        var sb = new StringBuilder();
        var shown = new HashSet<object>();
        Passage? previous = null;

        void Close()
        {
            if (previous?.Group is { Close.Length: > 0 } g)
            {
                sb.Append('\n').Append(g.Close);
            }
        }

        void Block(string text)
        {
            Close();
            previous = null;
            if (sb.Length > 0)
            {
                sb.Append("\n\n");
            }

            sb.Append(text);
        }

        foreach (var p in passages)
        {
            if (p.Kept is null)
            {
                continue;
            }

            foreach (var h in ShownHeadings(p, lean))
            {
                if (shown.Add(h))
                {
                    Block(h.Line);
                }
            }

            foreach (var lead in ShownLeads(p))
            {
                if (shown.Add(lead))
                {
                    Block(lead.Text);
                }
            }

            if (p.Group is not null && previous?.Group == p.Group)
            {
                sb.Append('\n').Append(p.Kept);
            }
            else
            {
                Block(p.Group is { Open.Length: > 0 } g ? g.Open + "\n" + p.Kept : p.Kept);
            }

            previous = p;
        }

        Close();
        return sb.ToString();
    }

    // ---------------------------------------------------------------- clipping

    private static string? Clip(Passage p, Query query, int space)
    {
        if (space < 16)
        {
            return null;
        }

        if (p.Kind == Kind.Row)
        {
            return ClipRow(p.Text, query, space);
        }

        if (p.Kind is Kind.Code or Kind.Table || (p.Kind == Kind.Item && p.Text.Contains('\n')))
        {
            var lines = p.Text.Split('\n');
            if (lines.Length > 1)
            {
                var head = p.Kind == Kind.Table && lines.Length > 2 && SeparatorRow().IsMatch(lines[1]) ? 2 : 0;
                var prefix = head > 0 ? lines[0] + "\n" + lines[1] + "\n" : string.Empty;
                var window = Window(lines.Skip(head).ToList(), "\n", query, space - TokenEstimator.Estimate(prefix));
                if (window is not null && (p.Kind == Kind.Code || !window.Contains("```", StringComparison.Ordinal)))
                {
                    return prefix + window;
                }
            }

            return HardCut(p.Text, query, space);
        }

        var sentences = Sentences(p.Text);
        return (sentences.Count > 1 ? Window(sentences, string.Empty, query, space - 2) : null) ?? HardCut(p.Text, query, space);
    }

    private static string? Window(List<string> parts, string separator, Query query, int space)
    {
        if (space < 12 || parts.Count == 0)
        {
            return null;
        }

        var costs = parts.Select(s => TokenEstimator.Estimate(s) + 1).ToArray();
        var gains = parts.Select(s => Gains(s, query)).ToArray();
        var bestStart = -1;
        var bestEnd = -1;
        var bestGain = -1.0;
        var seen = new double[query.Terms.Count + 1];
        for (var i = 0; i < parts.Count; i++)
        {
            Array.Clear(seen);
            var cost = 0;
            var j = i;
            while (j < parts.Count && cost + costs[j] <= space)
            {
                cost += costs[j];
                for (var t = 0; t < seen.Length; t++)
                {
                    seen[t] = Math.Max(seen[t], gains[j][t]);
                }

                j++;
            }

            // The opening sentence usually carries the point, so later windows must clearly win.
            var gain = seen.Sum() * (i == 0 ? 1.5 : 1.0);

            if (j > i && gain > bestGain + 1e-9)
            {
                bestGain = gain;
                bestStart = i;
                bestEnd = j;
            }
        }

        if (bestStart < 0)
        {
            return null;
        }

        var text = string.Join(separator, parts.Skip(bestStart).Take(bestEnd - bestStart)).TrimEnd();
        if (separator.Length == 0)
        {
            text = (bestStart > 0 ? Gap + " " : string.Empty) + text.Trim() + (bestEnd < parts.Count ? " " + Gap : string.Empty);
        }

        return text;
    }

    private static double Gain(string text, Query query) => Gains(text, query).Sum();

    private static double[] Gains(string text, Query query)
    {
        var keys = new List<string>();
        foreach (var word in FocusLexicon.Words(FocusLexicon.Visible(text)))
        {
            FocusLexicon.AddKeys(word, keys);
        }

        var gains = new double[query.Terms.Count + 1];
        for (var t = 0; t < query.Terms.Count; t++)
        {
            var term = query.Terms[t];
            var w = 0.0;
            foreach (var key in keys)
            {
                if (term.Forms.TryGetValue(key, out var f) && f > w)
                {
                    w = f;
                }
            }

            gains[t] = (term.Exact && w < 1 ? w * 0.4 : w) * term.Mass;
        }

        if (query.Quantity && Figure().IsMatch(text.ToLowerInvariant()))
        {
            gains[^1] = query.Terms.Max(term => term.Mass) * 0.5;
        }

        return gains;
    }

    private static string? ClipRow(string row, Query query, int space)
    {
        var cells = CellSplit().Split(row.Trim().Trim('|')).Select(c => c.Trim()).ToList();
        for (var round = 0; round < 4; round++)
        {
            var joined = "| " + string.Join(" | ", cells) + " |";
            var over = TokenEstimator.Estimate(joined) - space;
            if (over <= 0)
            {
                return joined;
            }

            var longest = cells.IndexOf(cells.MaxBy(c => c.Length)!);
            var target = TokenEstimator.Estimate(cells[longest]) - over - 3;
            if (target < 8)
            {
                return null;
            }

            var sentences = Sentences(cells[longest]);
            cells[longest] = (sentences.Count > 1 ? Window(sentences, string.Empty, query, target - 2) : null)
                ?? HardCut(cells[longest], query, target);
        }

        return null;
    }

    private static string HardCut(string text, Query query, int space)
    {
        var flat = text.Replace('\n', ' ').Replace("```", "'''", StringComparison.Ordinal);
        var start = 0;
        var span = TokenEstimator.CharBudgetForTokens(flat, space - 3);
        var bestGain = Gain(flat[..span], query);
        for (var at = span / 2; span > 0 && at < flat.Length - span / 2; at += Math.Max(1, span / 2))
        {
            var from = Utf16Boundary.SuffixStart(flat, at);
            var end = Utf16Boundary.PrefixLength(flat, from + span);
            var gain = Gain(flat[from..end], query);
            if (gain > bestGain * 1.2)
            {
                bestGain = gain;
                start = from;
            }
        }

        var rest = flat[start..];
        var cut = rest[..TokenEstimator.CharBudgetForTokens(rest, space - 3)];
        var boundary = cut.LastIndexOf(' ');
        if (cut.Length < rest.Length && boundary > cut.Length / 2)
        {
            cut = cut[..boundary];
        }

        return (start > 0 ? Gap : string.Empty) + cut.Trim() + (cut.Length < rest.Length ? Gap : string.Empty);
    }

    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^\s*(?:[-*+]|\d{1,3}[.)])\s+\S")]
    private static partial Regex ItemRegex();

    [GeneratedRegex(@"^\|?\s*:?-{2,}:?\s*(?:\|\s*:?-{2,}:?\s*)*\|?$")]
    private static partial Regex SeparatorRow();

    [GeneratedRegex(@"^\|\s*[*_]*[\p{L} ]{2,20}:[*_]*\s*\|")]
    private static partial Regex KeyValueRow();

    [GeneratedRegex(@"^(?:(?:[-*+]|\d+[.)])\s+(?:`|\*\*)([^`*]{2,40})(?:`|\*\*)|\|\s*[`*]*([^|`*]{2,40}?)[`*]*\s*\|)")]
    private static partial Regex EntryName();

    [GeneratedRegex(@"(?<!\\)\|")]
    private static partial Regex CellSplit();

    [GeneratedRegex(@"^#{2,6}\s+[*_]*(?:note|notes|tip|warning|caution|important|info|hint|danger|attention|примечание|внимание|важно|совет|предупреждение)[*_]*:?[*_]*$", Ci)]
    private static partial Regex CalloutHeading();

    [GeneratedRegex(@"^(?:(?:class|def|func|function|async|static|public|fn|exception)\s+)?[A-Za-z_$][\w$]*(?:(?:\.|::)[A-Za-z_$][\w$]*)*\([^)]*\)")]
    private static partial Regex SignatureRegex();

    [GeneratedRegex(@"\)\s*(?::|->|→)\s*[\w<>\[\]|, ?.$]+$")]
    private static partial Regex SignatureTail();

    [GeneratedRegex(@"^(?:`[^`]+`|\*\*[^*]+\*\*|__[^_]+__)(?:\s*[,|/]\s*(?:`[^`]+`|\*\*[^*]+\*\*))*[^.!?]*$")]
    private static partial Regex MarkedLabel();

    [GeneratedRegex(@"^(?:--?[A-Za-z][\w-]*|[A-Za-z]\w*(?:[_.]\w+)+|[a-z]+[A-Z]\w*|[A-Z][a-z0-9]+[A-Z]\w*)(?:\s*[=<(\[,].*)?$")]
    private static partial Regex BareLabel();

    [GeneratedRegex(@"(?:[{};]\s*$|^\s*(?:import|from|const|let|var|def|func|return|package|export|#!|//)\s|^\s*[\w.]+\s*[:=]\s*\S+\s*$)")]
    private static partial Regex CodeLine();

    [GeneratedRegex(@"!?\[[^\]]*\]\([^)]*\)")]
    private static partial Regex LinkStrip();

    [GeneratedRegex(@"(?<=[.!?][*_""')\]]*)\s+(?=[*_`\[""(]*[\p{Lu}\p{N}])|(?<=[。！？])")]
    private static partial Regex SentenceEnd();

    [GeneratedRegex(@"^\s*(?:what(?:'s|’s| is| are| does| do)\b|define\b|explain\b|meaning of\b|что\s|чем\s+является|was ist\b|qu'est)|什么|是啥|とは|何|\b(?:definition|meaning|overview|summary|purpose)\b", Ci)]
    private static partial Regex DefinitionQuery();

    [GeneratedRegex(@"^[*_`\s]*(?:return(?:s| value| values| type)?|возвращаемое значение|возвращаемые значения)[*_`\s:#¶]*$", Ci)]
    private static partial Regex ReturnHeading();

    [GeneratedRegex(@"\bhow (?:many|much|long|often|big|large|far)\b|\b(?:limit|limits|maximum|minimum|max|min|size|quota|default|port|timeout|duration|length)\b|сколько|максимальн|минимальн|лимит|ограничени|по умолчанию|размер|порт", Ci)]
    private static partial Regex QuantityQuery();

    [GeneratedRegex(@"^\s*how\b(?! (?:many|much|long|often|big|large|far))|\b(?:example|examples|usage|sample|snippet)\b|^\s*как\s|пример", Ci)]
    private static partial Regex HowToQuery();

    [GeneratedRegex(@"(?<![\w.#/-])\d+(?:[.,]\d+)?\s*(?:%|ms|s|m|h|d|k|kb|kib|mb|mib|gb|gib|tb|tib|px|bytes?|bits?|seconds?|secs?|minutes?|mins?|hours?|days?|weeks?|months?|milliseconds?|characters?|chars?|times|items?|rows?|entries|connections?|requests?|retries|attempts?|сек|мин|час|дн|мб|гб|кб|байт|символ)|(?:default|defaults|limit|maximum|max|port|exceed|up to|at most|at least|умолчанию)[^\n]{0,40}?(?<![\w.])\d")]
    private static partial Regex Figure();

    [GeneratedRegex(@"\b(?:is|are) (?:a|an|the|any|used)\b|\b(?:refers to|means|defines|specifies|creates|returns|method|function|operator)\b|— это|это |является|представляет")]
    private static partial Regex Definitional();
}
