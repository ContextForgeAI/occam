using OccamMcp.Core.Compile;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Workers;

namespace OccamMcp.L0Gate;

/// <summary>
/// Archive acceptance leftovers: 10k UTF-16 cuts in both directions, and the
/// 128/256/1500/4096 budget matrix for every truncation strategy plus the
/// whole-response envelope.
/// </summary>
internal static class TokenCutAcceptanceTests
{
    private static readonly int[] BudgetLimits = [128, 256, 1500, 4096];

    public static void Run(Action<string, bool> assert)
    {
        RunUtf16Fuzz(assert);
        RunBudgetMatrix(assert);
        RunEnvelopeMatrix(assert);
    }

    private static void RunUtf16Fuzz(Action<string, bool> assert)
    {
        var failures = 0;
        string? firstFailure = null;

        for (var i = 0; i < 10_000; i++)
        {
            try
            {
                var line = BuildFuzzLine(i);
                if (!Utf16Boundary.IsWellFormed(line))
                {
                    Fail(ref failures, ref firstFailure, $"fixture {i} is not well-formed");
                    continue;
                }

                var cut = i % (line.Length + 1);
                var prefixLen = Utf16Boundary.PrefixLength(line, cut);
                var suffixStart = Utf16Boundary.SuffixStart(line, cut);
                var prefix = line[..prefixLen];
                var suffix = line[suffixStart..];
                if (!Utf16Boundary.IsWellFormed(prefix) || !Utf16Boundary.IsWellFormed(suffix))
                {
                    Fail(ref failures, ref firstFailure, $"helper cut {i} left an unpaired surrogate");
                    continue;
                }

                if (!SurvivesUtf8(prefix) || !SurvivesUtf8(suffix))
                {
                    Fail(ref failures, ref firstFailure, $"helper cut {i} failed UTF-8 round trip");
                    continue;
                }

                var budget = 8 + (i % 120);
                var (head, _, _) = TokenBudget.Apply(line, budget);
                var sandwich = TokenBudget.TruncateSandwichSafe(line, Math.Max(32, budget), "\n\n…\n\n", 0.55, 0.40).Text;
                var fromEnd = TokenEstimator.CharBudgetForTokensFromEnd(line, Math.Max(1, budget / 2));
                var tail = line[(line.Length - fromEnd)..];

                if (!Utf16Boundary.IsWellFormed(head)
                    || !Utf16Boundary.IsWellFormed(sandwich)
                    || !Utf16Boundary.IsWellFormed(tail))
                {
                    Fail(ref failures, ref firstFailure, $"budget cut {i} left an unpaired surrogate");
                    continue;
                }

                if (!SurvivesUtf8(head) || !SurvivesUtf8(sandwich) || !SurvivesUtf8(tail))
                {
                    Fail(ref failures, ref firstFailure, $"budget cut {i} failed UTF-8 round trip");
                }
            }
            catch (Exception ex)
            {
                Fail(ref failures, ref firstFailure, $"cut {i} threw {ex.GetType().Name}");
            }
        }

        assert(
            firstFailure is null
                ? "A03-A05 UTF-16 fuzz: 10000 cuts, both directions, no throw and no unpaired surrogate"
                : $"A03-A05 UTF-16 fuzz failed ({failures}): {firstFailure}",
            failures == 0);
    }

    private static void RunBudgetMatrix(Action<string, bool> assert)
    {
        var headText = BuildLongMarkdown("Head budget paragraph with extra words.", 160, emojiEvery: 7);
        var sandwichText = BuildLongMarkdown("Sandwich budget paragraph with extra words.", 160, emojiEvery: 5)
            + " [manual](https://example.org/" + new string('a', 280) + ")";
        var focusText = BuildFocusMarkdown();

        foreach (var limit in BudgetLimits)
        {
            AssertStrategy(assert, "head_safe", headText, limit, focus: null, expected: "head_safe");
            AssertStrategy(assert, "sandwich", sandwichText, limit, focus: "zzznomatchquery", expected: "sandwich");
            AssertStrategy(assert, "focus_window", focusText, limit, focus: "UNIQUE_MARKER_KEEP", expected: "focus_window");

            var compiledHead = TranscodeCompiler.Apply(headText, new OccamTranscodeOptions { MaxTokens = limit });
            assert($"A06 compiler head_safe body <= {limit}", TokenEstimator.Estimate(compiledHead.Markdown) <= limit);
            assert($"A06 compiler head_safe UTF-16 {limit}", Utf16Boundary.IsWellFormed(compiledHead.Markdown));

            var compiledFocus = TranscodeCompiler.Apply(
                focusText,
                new OccamTranscodeOptions { MaxTokens = limit, FocusQuery = "UNIQUE_MARKER_KEEP", FitMarkdown = true });
            assert($"A06 compiler focus body <= {limit}", TokenEstimator.Estimate(compiledFocus.Markdown) <= limit);
            assert($"A06 compiler focus keeps marker {limit}", compiledFocus.Markdown.Contains("UNIQUE_MARKER_KEEP", StringComparison.Ordinal));
            assert($"A06 compiler focus UTF-16 {limit}", Utf16Boundary.IsWellFormed(compiledFocus.Markdown));
        }
    }

    private static void RunEnvelopeMatrix(Action<string, bool> assert)
    {
        var markdown = BuildLongMarkdown("Envelope budget paragraph with extra words.", 160, emojiEvery: 6);
        var blocks = Enumerable.Range(0, 12).Select(i => new WorkerExtractBlockInfo
        {
            Type = "paragraph",
            Text = $"Structured block {i} with enough words to cost tokens under the shared budget.",
            SourceSelector = $"p:nth-child({i})",
        }).ToList();
        var sidecars = new ResponseBudgetSidecars(blocks, null, null, null, null, null, ExpectReceipt: true);

        foreach (var limit in BudgetLimits)
        {
            var caps = ResponseBudgetPlanner.AllocateMarkdownCap(limit, sidecars);
            var compiled = TranscodeCompiler.Apply(markdown, new OccamTranscodeOptions { MaxTokens = caps.MarkdownCap });
            var trim = ResponseBudgetPlanner.TrimStructured(limit, caps, compiled.Markdown, sidecars);
            assert($"A06 envelope markdown body <= cap {limit}", TokenEstimator.Estimate(compiled.Markdown) <= caps.MarkdownCap);
            assert($"A06 envelope total <= whole budget {limit}", trim.Allocation.Total <= limit);
        }
    }

    private static void AssertStrategy(
        Action<string, bool> assert,
        string name,
        string text,
        int limit,
        string? focus,
        string expected)
    {
        Exception? error = null;
        string output = "";
        string? strategy = null;
        var truncated = false;
        try
        {
            (output, truncated, strategy) = TokenBudget.Apply(text, limit, focus);
        }
        catch (Exception ex)
        {
            error = ex;
        }

        assert($"A06 {name} {limit} does not throw", error is null);
        assert($"A06 {name} {limit} truncates", truncated);
        assert($"A06 {name} {limit} strategy", strategy == expected);
        assert($"A06 {name} {limit} body <= budget", TokenEstimator.Estimate(output) <= limit);
        assert($"A06 {name} {limit} UTF-16", Utf16Boundary.IsWellFormed(output));
        assert($"A06 {name} {limit} UTF-8", SurvivesUtf8(output));
    }

    private static string BuildFuzzLine(int i)
    {
        var prefix = new string('x', i % 47);
        var suffix = new string('y', (i * 3) % 53);
        var emoji = (i % 3) switch
        {
            0 => "😀",
            1 => "🧪",
            _ => "文😀🚀",
        };
        var mid = (i % 5) switch
        {
            0 => "(пример) длинный текст ",
            1 => "See [docs](https://example.org/path) then ",
            2 => "Кириллица и tokens ",
            3 => "漢字とかな ",
            _ => "plain ascii words ",
        };
        return prefix + mid + emoji + suffix + " " + new string('z', 80 + (i % 40));
    }

    private static string BuildLongMarkdown(string sentence, int repeats, int emojiEvery)
    {
        return string.Join("\n\n", Enumerable.Range(0, repeats).Select(i =>
        {
            var emoji = i % emojiEvery == 0 ? " 😀" : "";
            return $"## Section {i}\n\n{sentence} Item {i}.{emoji} More filler so the budget cutter has to drop a tail.";
        }));
    }

    private static string BuildFocusMarkdown()
    {
        return string.Join("\n\n", Enumerable.Range(0, 280).Select(i =>
            i == 140
                ? $"## Keep\n\nUNIQUE_MARKER_KEEP stays in the selected section with a 😀 marker and enough words to spend tokens."
                : $"## Topic {i}\n\nDetail paragraph {i} with enough words to consume the token budget quickly."));
    }

    private static bool SurvivesUtf8(string text) =>
        text == System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text));

    private static void Fail(ref int failures, ref string? firstFailure, string message)
    {
        failures++;
        firstFailure ??= message;
    }
}
