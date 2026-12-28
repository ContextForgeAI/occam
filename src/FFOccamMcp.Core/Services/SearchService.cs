using OccamMcp.Core.Configuration;
using OccamMcp.Core.Search;

namespace OccamMcp.Core.Services;

/// <summary>
/// Open-web search adapter (the agent's discovery step: query → result URLs).
/// Default when both <c>OCCAM_SEARCH_PROVIDER</c> and <c>OCCAM_SEARCH_PROVIDERS</c> are
/// unset: a local SearXNG JSON instance on <c>127.0.0.1:8888</c> when it answers,
/// otherwise cautious keyless fan-out <c>duckduckgo</c>+<c>mojeek</c>+<c>bing</c>
/// (<c>provider=fanout</c>). Set singular <c>OCCAM_SEARCH_PROVIDER=duckduckgo</c> for
/// one arm; <c>off</c>/<c>none</c> for air-gap <c>search_unconfigured</c>.
/// Explicit <c>searxng</c> needs <c>OCCAM_SEARCH_URL</c> or that local instance.
/// <c>brave</c>/<c>tavily</c>/<c>external_cli</c> still need key/binary.
/// CSV <c>OCCAM_SEARCH_PROVIDERS</c> wins; token <c>keyless</c> expands
/// to all built-in HTML SERPs without key/URL (DDG+Mojeek+Qwant+Startpage+Bing+Brave HTML).
/// An empty successful SERP is <c>search_error</c>.
/// Core never crawls or indexes — it delegates and normalizes results.
/// </summary>
public interface ISearchService
{
    bool IsConfigured { get; }

    /// <summary>Active provider name (<c>fanout</c> in multi mode), or null when unconfigured.</summary>
    string? ProviderName { get; }

    /// <summary>Runs a search. Returns a typed failure (`search_unconfigured`, …) when not usable.</summary>
    Task<SearchOutcome> SearchAsync(string query, int maxResults, CancellationToken cancellationToken);
}

public sealed class SearchService(
    IHttpClientFactory httpClientFactory,
    IEnumerable<ISearchProvider> providers,
    SearchProviderHealth health) : ISearchService
{
    public const string HttpClientName = "occam.search";
    public const string DefaultProviderName = "duckduckgo";
    public const string FanoutProviderName = "fanout";

    /// <summary>Cautious default fan-out when search env is fully unset and local SearXNG is absent (not the full <c>keyless</c> set).</summary>
    public static readonly string[] DefaultFanoutProviderNames = ["duckduckgo", "mojeek", "bing"];

    private readonly IReadOnlyDictionary<string, ISearchProvider> _providers =
        providers.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
    private readonly SearchProviderHealth _health = health;

    public bool IsConfigured => ResolveProviders() is { Count: > 0 };

    public string? ProviderName
    {
        get
        {
            var list = ResolveProviders();
            if (list.Count == 0)
            {
                return null;
            }

            return IsFanoutMode() ? FanoutProviderName : list[0].Name;
        }
    }

    public async Task<SearchOutcome> SearchAsync(string query, int maxResults, CancellationToken cancellationToken)
    {
        var selected = ResolveProviders();
        if (selected.Count == 0)
        {
            return SearchOutcome.Failure("none", "search_unconfigured", 0);
        }

        var baseUrl = ResolveSearchBaseUrl();
        var apiKey = Environment.GetEnvironmentVariable("OCCAM_SEARCH_API_KEY");
        var client = httpClientFactory.CreateClient(HttpClientName);

        // Ask for extra hits so a later relevance filter can drop dictionary
        // pages without shrinking the caller's window below maxResults.
        var fetchCount = Math.Min(20, Math.Max(maxResults, maxResults * 2));

        SearchOutcome outcome;
        if (!IsFanoutMode())
        {
            outcome = await CallOneAsync(
                selected[0], client, query, fetchCount, baseUrl, apiKey, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            outcome = await FanoutAsync(selected, client, query, fetchCount, baseUrl, apiKey, cancellationToken)
                .ConfigureAwait(false);
        }

        return TrimResults(outcome, maxResults);
    }

    private async Task<SearchOutcome> CallOneAsync(
        ISearchProvider provider,
        HttpClient client,
        string query,
        int maxResults,
        string? baseUrl,
        string? apiKey,
        CancellationToken cancellationToken)
    {
        if (!_health.TryBeginCall(provider.Name))
        {
            return SearchOutcome.Failure(provider.Name, "search_rate_limited", 0);
        }

        await _health.WaitTurnAsync(provider.Name, cancellationToken).ConfigureAwait(false);
        var outcome = await SearchMaybeRetryAsync(
            provider, client, query, maxResults, baseUrl, apiKey, cancellationToken)
            .ConfigureAwait(false);
        _health.Observe(outcome);
        return GateRelevance(outcome, query);
    }

    private async Task<SearchOutcome> FanoutAsync(
        IReadOnlyList<ISearchProvider> selected,
        HttpClient client,
        string query,
        int maxResults,
        string? baseUrl,
        string? apiKey,
        CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var perMs = OccamEnvironment.GetInt(
            "OCCAM_SEARCH_PROVIDER_TIMEOUT_MS", defaultValue: 3_000, min: 1_000, max: 30_000);
        var fanMs = OccamEnvironment.GetInt(
            "OCCAM_SEARCH_FANOUT_TIMEOUT_MS",
            defaultValue: Math.Clamp(perMs + 500, 1_000, 35_000),
            min: 1_000,
            max: 35_000);

        var runnable = new List<ISearchProvider>(selected.Count);
        foreach (var provider in selected)
        {
            if (_health.TryBeginCall(provider.Name))
            {
                runnable.Add(provider);
            }
        }

        if (runnable.Count == 0)
        {
            return SearchOutcome.Failure(FanoutProviderName, "search_rate_limited", SearchElapsed.Ms(started));
        }

        using var fanCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        fanCts.CancelAfter(fanMs);

        var tasks = new Task<SearchOutcome>[runnable.Count];
        for (var i = 0; i < runnable.Count; i++)
        {
            var provider = runnable[i];
            tasks[i] = InvokeWithTimeoutAsync(
                provider, client, query, maxResults, baseUrl, apiKey, perMs, fanCts.Token, cancellationToken);
        }

        var outcomes = await Task.WhenAll(tasks).ConfigureAwait(false);
        foreach (var outcome in outcomes)
        {
            _health.Observe(outcome);
        }

        var gated = outcomes.Select(outcome => GateRelevance(outcome, query)).ToArray();
        var successes = gated.Where(o => o.Ok && o.Results.Count > 0).ToArray();
        if (successes.Length > 0)
        {
            // Merge in CSV priority order (runnable / selected order preserved in successes via outcomes order).
            var orderedSuccesses = runnable
                .Select(p => gated.First(o => string.Equals(o.Provider, p.Name, StringComparison.OrdinalIgnoreCase)))
                .Where(o => o.Ok && o.Results.Count > 0)
                .ToArray();
            var merged = SearchResultMerger.Merge(orderedSuccesses, maxResults);
            var used = orderedSuccesses
                .Select(o => o.Provider)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            return SearchOutcome.Success(
                FanoutProviderName, merged, SearchElapsed.Ms(started), providersUsed: used);
        }

        return PickWorstFailure(gated, SearchElapsed.Ms(started));
    }

    private async Task<SearchOutcome> SearchMaybeRetryAsync(
        ISearchProvider provider,
        HttpClient client,
        string query,
        int maxResults,
        string? baseUrl,
        string? apiKey,
        CancellationToken cancellationToken)
    {
        var first = await provider.SearchAsync(
            client, query, maxResults, baseUrl, apiKey, cancellationToken).ConfigureAwait(false);
        var gated = GateRelevance(first, query);
        if (gated.Ok || !CanRetryOffQuery(first))
        {
            return gated.Ok ? gated : first;
        }

        var rewritten = SearchRelevance.DistinctiveQuery(query);
        if (rewritten is null || !_health.TryBeginCall(provider.Name))
        {
            return first;
        }

        await _health.WaitTurnAsync(provider.Name, cancellationToken).ConfigureAwait(false);
        var retry = await provider.SearchAsync(
            client, rewritten, maxResults, baseUrl, apiKey, cancellationToken).ConfigureAwait(false);
        var retryGated = GateRelevance(retry, query);
        return retryGated.Ok ? retryGated : first;
    }

    private static SearchOutcome TrimResults(SearchOutcome outcome, int maxResults)
    {
        if (!outcome.Ok || outcome.Results.Count <= maxResults)
        {
            return outcome;
        }

        return outcome with { Results = outcome.Results.Take(maxResults).ToArray() };
    }

    private static bool CanRetryOffQuery(SearchOutcome outcome)
    {
        if (outcome.Ok)
        {
            return true;
        }

        // Hard blocks stay blocked. A rewritten retry would only hit the same wall again.
        return outcome.FailureCode is "search_error";
    }

    internal static SearchOutcome GateRelevance(SearchOutcome outcome, string query)
    {
        if (!outcome.Ok)
        {
            return outcome;
        }

        if (outcome.Results.Count == 0)
        {
            return SearchOutcome.Failure(outcome.Provider, "search_error", outcome.LatencyMs);
        }

        // Drop dictionary and off-query hits first. A dictionary-heavy head
        // must not discard a later on-query page, and a leftover dictionary
        // list still fails so the distinctive retry can run.
        var kept = SearchRelevance.Filter(query, outcome.Results);
        if (kept.Count == 0 || !SearchRelevance.CoversQuery(query, kept))
        {
            return SearchOutcome.Failure(outcome.Provider, "search_error", outcome.LatencyMs);
        }

        return kept.Count == outcome.Results.Count
            ? outcome
            : outcome with { Results = kept };
    }

    private async Task<SearchOutcome> InvokeWithTimeoutAsync(
        ISearchProvider provider,
        HttpClient client,
        string query,
        int maxResults,
        string? baseUrl,
        string? apiKey,
        int perProviderTimeoutMs,
        CancellationToken fanToken,
        CancellationToken callerToken)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await _health.WaitTurnAsync(provider.Name, fanToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return SearchOutcome.Failure(provider.Name, "search_timeout", SearchElapsed.Ms(started));
        }

        using var perCts = CancellationTokenSource.CreateLinkedTokenSource(fanToken);
        perCts.CancelAfter(perProviderTimeoutMs);
        try
        {
            return await SearchMaybeRetryAsync(
                provider, client, query, maxResults, baseUrl, apiKey, perCts.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (callerToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return SearchOutcome.Failure(provider.Name, "search_timeout", SearchElapsed.Ms(started));
        }
        catch (Exception ex)
        {
            return SearchOutcome.Failure(provider.Name, SearchElapsed.FailureFor(ex), SearchElapsed.Ms(started));
        }
    }

    private static SearchOutcome PickWorstFailure(IReadOnlyList<SearchOutcome> outcomes, int latencyMs)
    {
        // Prefer actionable codes when every arm failed.
        static int Rank(string? code) => code switch
        {
            "search_http_429" => 0,
            "search_http_202" => 1,
            "search_timeout" => 2,
            "search_rate_limited" => 3,
            _ when code is not null && code.StartsWith("search_http_", StringComparison.Ordinal) => 4,
            "search_error" => 5,
            _ => 6,
        };

        var best = outcomes
            .Where(o => !o.Ok)
            .OrderBy(o => Rank(o.FailureCode))
            .FirstOrDefault();

        return SearchOutcome.Failure(
            FanoutProviderName,
            best?.FailureCode ?? "search_error",
            latencyMs);
    }

    private bool IsFanoutMode()
    {
        var multi = Environment.GetEnvironmentVariable("OCCAM_SEARCH_PROVIDERS");
        if (!string.IsNullOrWhiteSpace(multi))
        {
            return true;
        }

        // Unset singular + unset CSV → local SearXNG when it answers, else fan-out.
        var singular = Environment.GetEnvironmentVariable("OCCAM_SEARCH_PROVIDER");
        return string.IsNullOrWhiteSpace(singular) && LocalSearxng.TryGetBaseUrl(httpClientFactory) is null;
    }

    /// <summary>
    /// Resolves the active provider list. <c>OCCAM_SEARCH_PROVIDERS</c> wins over singular
    /// <c>OCCAM_SEARCH_PROVIDER</c>. When both are unset, uses a local SearXNG instance
    /// when JSON answers, otherwise <see cref="DefaultFanoutProviderNames"/>.
    /// Entries missing required config are skipped.
    /// </summary>
    private IReadOnlyList<ISearchProvider> ResolveProviders()
    {
        var multi = Environment.GetEnvironmentVariable("OCCAM_SEARCH_PROVIDERS")?.Trim();
        if (!string.IsNullOrEmpty(multi))
        {
            return ResolveNamedList(ExpandProviderNames(ParseCsv(multi)));
        }

        var raw = Environment.GetEnvironmentVariable("OCCAM_SEARCH_PROVIDER")?.Trim();
        if (string.Equals(raw, "off", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "none", StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        if (string.IsNullOrEmpty(raw))
        {
            return LocalSearxng.TryGetBaseUrl(httpClientFactory) is not null
                ? ResolveNamedList(["searxng"])
                : ResolveNamedList(DefaultFanoutProviderNames);
        }

        return ResolveNamedList([raw]);
    }

    private IReadOnlyList<ISearchProvider> ResolveNamedList(IReadOnlyList<string> names)
    {
        var list = new List<ISearchProvider>(names.Count);
        foreach (var name in names)
        {
            if (!_providers.TryGetValue(name, out var provider))
            {
                Console.Error.WriteLine(
                    $"[occam.search] event=unknown_provider provider={name} reason=not_registered untilUtc=");
                continue;
            }

            if (!HasRequiredConfig(provider))
            {
                continue;
            }

            list.Add(provider);
        }

        return list;
    }

    private bool HasRequiredConfig(ISearchProvider provider)
    {
        if (provider.RequiresApiKey
            && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OCCAM_SEARCH_API_KEY")))
        {
            return false;
        }

        if (provider.RequiresBaseUrl && string.IsNullOrWhiteSpace(ResolveSearchBaseUrl()))
        {
            return false;
        }

        return true;
    }

    private string? ResolveSearchBaseUrl()
    {
        var env = Environment.GetEnvironmentVariable("OCCAM_SEARCH_URL");
        if (!string.IsNullOrWhiteSpace(env))
        {
            return env.Trim();
        }

        return LocalSearxng.TryGetBaseUrl(httpClientFactory);
    }

    private static List<string> ParseCsv(string raw)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<string>();
        foreach (var part in raw.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (seen.Add(part))
            {
                list.Add(part);
            }
        }

        return list;
    }

    /// <summary>
    /// Expands the <c>keyless</c> token to built-in HTML SERPs that need neither API key nor base URL.
    /// <c>external_cli</c> stays opt-in by explicit name (BYO binary).
    /// </summary>
    private List<string> ExpandProviderNames(List<string> names)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expanded = new List<string>();
        foreach (var name in names)
        {
            if (string.Equals(name, "keyless", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var provider in _providers.Values)
                {
                    if (provider.RequiresApiKey
                        || provider.RequiresBaseUrl
                        || string.Equals(provider.Name, "external_cli", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    if (seen.Add(provider.Name))
                    {
                        expanded.Add(provider.Name);
                    }
                }

                continue;
            }

            if (seen.Add(name))
            {
                expanded.Add(name);
            }
        }

        return expanded;
    }
}
