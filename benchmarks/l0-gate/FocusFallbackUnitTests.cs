using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OccamMcp.Core.Abstractions;
using OccamMcp.Core.Cascade;
using OccamMcp.Core.Composition;
using OccamMcp.Core.Digest;
using OccamMcp.Core.Knowledge;
using OccamMcp.Core.Routing;
using OccamMcp.Core.Semantics;
using OccamMcp.Core.Services;
using OccamMcp.Core.Workers;

namespace OccamMcp.L0Gate;

internal static class FocusFallbackUnitTests
{
    private const string Url = "https://example.com/front";
    private const int Budget = 800;

    // One oversized table in which a single row happens to contain a query word.
    private static readonly string Feed = "# Example Aggregator\n\n"
        + "| 1. |  | Compilers written in spreadsheets (example.org) |\n| --- | --- | --- |\n"
        + string.Concat(Enumerable.Range(2, 30).Select(i =>
            $"|  | {100 + i} points by reader{i} 3 hours ago \\| {i} comments |  |\n"
            + $"| {i}. |  | {(i == 7 ? "Top " : "")}Notes on bridge_v{i} number {i} and its builders (example.org) |\n"))
        + "|  | More |  |";

    private const string Reference = """
        # Widget reference

        Widgets connect independent services inside a single deployment.

        ## Limits

        The widget quota is 40 connections per deployment.

        ## History

        """;

    public static void Run(Action<string, bool> assert)
    {
        var feed = Compile(Feed, "top stories");
        assert("focus fallback engages on collapsed listing", feed.FocusFallback);
        assert("focus fallback returns first entries", feed.Markdown.Contains("Compilers written in spreadsheets")
            && feed.Markdown.Contains("bridge_v5 "));
        assert("focus fallback stays in budget", feed.TokensEstimated is > Budget / 2 and <= Budget);
        assert("focus fallback reports the cut", feed.Truncated && feed.Omitted is { TokensDropped: > 0 });

        var reference = Reference + "\n\n" + string.Join("\n\n", Enumerable.Range(1, 30).Select(i =>
            $"Revision {i} adjusted internal scheduling and renamed several private helpers used by the runtime."));
        var answer = Compile(reference, "widget quota");
        assert("focus fallback keeps a short matched answer", !answer.FocusFallback && answer.Markdown.Contains("40 connections"));
        assert("focus fallback keeps a matched answer with a listing word",
            !Compile(reference, "latest widget quota").FocusFallback);
        assert("focus fallback replaces an unmatched scrap", Compile(reference, "photosynthesis").FocusFallback);
        assert("focus fallback needs a budget", !TranscodeCompiler.Apply(reference,
            new OccamTranscodeOptions { FitMarkdown = true, FocusQuery = "photosynthesis" }).FocusFallback);
        assert("focus fallback respects a resolved fragment", !TranscodeCompiler.Apply(reference,
            new OccamTranscodeOptions { MaxTokens = Budget, FitMarkdown = true, FocusQuery = "top stories", FocusFragment = "limits" }).FocusFallback);
        assert("focus fallback leaves oversized instructions alone",
            !Compile(FocusedInstructionUnitTests.Fixture, "connect MCP configuration", 128).FocusFallback);

        var services = new ServiceCollection().AddOccamCore();
        services.RemoveAll<IExtractBackend>();
        services.AddSingleton<IExtractBackend>(new FixtureBackend());
        services.AddSingleton<IRobotsThrottleService>(new NoRobots());
        using var provider = services.BuildServiceProvider();
        var pipeline = provider.GetRequiredService<TranscodePipeline>();
        var single = pipeline.TranscodeAsync(Url, OccamBackendPolicy.Http,
            new OccamTranscodeOptions { MaxTokens = Budget, FitMarkdown = true, FocusQuery = "top stories" },
            CancellationToken.None).AsTask().GetAwaiter().GetResult();
        var assessment = single.MaterializationAssessment;
        assert("focus fallback assessment", assessment is
        {
            Completeness: MaterializationCompleteness.Partial,
            IncompleteReason: FocusBudgetHints.FallbackReason,
            SuggestedMinTokens: null,
        });
        var focus = SemanticOutcomeMapper.MapFocus(assessment, "top stories", null);
        var completeness = SemanticOutcomeMapper.MapCompleteness(assessment);
        assert("focus fallback suggests refining focus",
            FocusBudgetHints.SuggestedNext(focus, completeness) == FocusBudgetHints.RefineFocus
            && FocusBudgetHints.Decisions(focus, completeness).All(d => d.Action != FocusBudgetHints.RaiseMaxTokens));

        var item = provider.GetRequiredService<DigestService>()
            .DigestAsync([new DigestUrlEntry(Url)], perUrlMaxTokens: Budget,
                backendPolicy: OccamBackendPolicy.Http, focusQuery: "top stories", fitMarkdown: true)
            .AsTask().GetAwaiter().GetResult().Items.Single();
        assert("focus fallback digest parity", item.Excerpt == single.Markdown && item.MaterializationAssessment == assessment);

        var cascade = provider.GetRequiredService<CascadeService>();
        var facade = CascadeResponseMapper.FromResult(
            cascade.RunAsync(new CascadeRequest(Url, "top stories", Budget)).GetAwaiter().GetResult());
        assert("focus fallback warns in occam", facade.Ok && !facade.Partial && facade.Hint is not null);
        assert("focus fallback degrades focus_budget step", facade.Steps.Any(s =>
            s is { Kind: "focus_budget", Status: "degraded" } && s.Detail!.EndsWith("focus_fallback", StringComparison.Ordinal)));
        var plain = CascadeResponseMapper.FromResult(
            cascade.RunAsync(new CascadeRequest(Url, null, Budget)).GetAwaiter().GetResult());
        assert("occam without fallback has no hint", plain.Ok && plain.Hint is null);
    }

    private static TranscodeCompileResult Compile(string markdown, string query, int budget = Budget) =>
        TranscodeCompiler.Apply(markdown, new OccamTranscodeOptions { MaxTokens = budget, FitMarkdown = true, FocusQuery = query });

    private sealed class FixtureBackend : IExtractBackend
    {
        public string Name => "http";
        public bool IsReady => true;
        public ValueTask<ExtractRunResult> ExtractAsync(string url, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ExtractRunResult(true, Feed, "fixture", null, 0, url, false, StatusCode: 200));
    }

    private sealed class NoRobots : IRobotsThrottleService
    {
        public string? CheckAndThrottle(string url, CancellationToken cancellationToken) => null;
    }
}
