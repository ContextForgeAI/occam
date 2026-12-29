using OccamMcp.Core.Compile;

namespace OccamMcp.Core.Routing;

public sealed record TranscodeCompileResult(
    string Markdown,
    bool SelectorsMatched,
    bool Truncated,
    int TokensEstimated,
    string? TruncationStrategy = null,
    OmittedManifest? Omitted = null,
    bool FocusFallback = false)
{
    internal PassageSelection? Passages { get; init; }
}

public static class TranscodeCompiler
{
    public static TranscodeCompileResult Apply(string markdown, OccamTranscodeOptions options)
    {
        var text = markdown;
        var selectorsMatched = true;

        if (options.ContentSelectors.Length > 0)
        {
            var filtered = MarkdownContentFilter.ApplyWithMeta(text, options.ContentSelectors);
            text = filtered.Text;
            selectorsMatched = filtered.SelectorsMatched;
        }

        var source = text;
        if (options.MaxTokens is int limit
            && !string.IsNullOrWhiteSpace(options.FocusQuery)
            && TokenEstimator.Estimate(source) is var fullTokens && fullTokens > limit
            && !FocusFallback.IsListing(source, options.FocusQuery)
            && PassageFocus.Select(source, options.FocusQuery, options.FocusFragment, limit) is { } picked)
        {
            var pickedTokens = TokenEstimator.Estimate(picked.Markdown);
            return new TranscodeCompileResult(
                picked.Markdown,
                selectorsMatched,
                true,
                pickedTokens,
                "focus_window",
                OmittedManifestBuilder.Build(source, picked.Markdown, true, "focus_window", fullTokens, pickedTokens))
            {
                Passages = picked,
            };
        }

        if (options.FitMarkdown)
        {
            text = FitMarkdown.Apply(text, options.FocusQuery ?? options.FocusFragment);
        }

        var preBudgetText = text;
        var tokensBeforeBudget = TokenEstimator.Estimate(text);
        var (truncatedText, truncated, truncationStrategy) = TokenBudget.Apply(
            text,
            options.MaxTokens,
            options.FocusQuery,
            options.FocusFragment);
        text = TokenBudget.PreserveDefinitionalAnchor(
            source,
            truncatedText,
            options.MaxTokens,
            options.FocusQuery,
            options.FocusFragment);
        text = TokenBudget.RestoreHeadingsForRetainedAnchor(source, text, options.MaxTokens);
        if (options.MaxTokens is int cap
            && (!string.IsNullOrWhiteSpace(options.FocusQuery) || !string.IsNullOrWhiteSpace(options.FocusFragment)))
        {
            text = FocusRetention.Fill(preBudgetText, text, cap, options.FocusQuery, options.FocusFragment);
            if (TokenEstimator.Estimate(text) > cap)
            {
                text = FocusRetention.Shrink(text, cap, options.FocusQuery, options.FocusFragment);
            }

            text = FocusRetention.PreferDefinition(preBudgetText, text, cap, options.FocusQuery, options.FocusFragment);
            text = FocusRetention.PreferBestAnswer(preBudgetText, text, cap, options.FocusQuery, options.FocusFragment);
            if (TokenEstimator.Estimate(text) > cap)
            {
                text = FocusRetention.Shrink(text, cap, options.FocusQuery, options.FocusFragment);
            }

            if (!options.DisableFocusFallback
                && options.ContentSelectors.Length == 0
                && FocusFallback.TryReplace(source, text, cap, options.FocusQuery, options.FocusFragment) is { } opening)
            {
                var openingTokens = TokenEstimator.Estimate(opening);
                var sourceTokens = TokenEstimator.Estimate(source);
                var cut = sourceTokens > cap;
                var strategy = cut ? "head_safe" : null;
                return new TranscodeCompileResult(
                    opening,
                    selectorsMatched,
                    cut,
                    openingTokens,
                    strategy,
                    OmittedManifestBuilder.Build(source, opening, cut, strategy, sourceTokens, openingTokens),
                    FocusFallback: true);
            }
        }
        var tokens = TokenEstimator.Estimate(text);

        // #7: surface a machine-readable manifest of what budgeting dropped, so the consumer never
        // mistakes a truncated body for the whole page.
        var omitted = OmittedManifestBuilder.Build(
            preBudgetText, text, truncated, truncationStrategy, tokensBeforeBudget, tokens);
        if (options.FitMarkdown && !string.Equals(source, preBudgetText, StringComparison.Ordinal))
        {
            omitted = OmittedManifestBuilder.Build(source, text, true,
                truncated ? "focus_filtered_and_budget" : "focus_filtered",
                TokenEstimator.Estimate(source), tokens);
        }

        return new TranscodeCompileResult(
            text,
            selectorsMatched,
            truncated,
            tokens,
            truncationStrategy,
            omitted);
    }
}
