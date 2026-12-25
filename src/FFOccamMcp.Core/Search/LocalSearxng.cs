using System.Text.Json;

namespace OccamMcp.Core.Search;

/// <summary>
/// Optional local SearXNG on <c>127.0.0.1:8888</c>. Used only when search env is
/// unset or <c>OCCAM_SEARCH_PROVIDER=searxng</c> has no <c>OCCAM_SEARCH_URL</c>.
/// Gate builds skip the probe so the default fan-out stays deterministic.
/// </summary>
internal static class LocalSearxng
{
    public const string DefaultBaseUrl = "http://127.0.0.1:8888";
    private const int ProbeTimeoutMs = 800;
    private const int SearchProbeTimeoutMs = 3_000;
    private const int MissTtlMs = 15_000;

    private static readonly object CacheLock = new();
    private static int _state;
    private static long _missUntilTicks;

    public static bool AutoDetectEnabled
    {
        get
        {
#if OCCAM_GATE
            return false;
#else
            return true;
#endif
        }
    }

    public static string? TryGetBaseUrl(IHttpClientFactory httpClientFactory)
    {
        if (!AutoDetectEnabled)
        {
            return null;
        }

        lock (CacheLock)
        {
            if (_state > 0)
            {
                return DefaultBaseUrl;
            }

            if (_state < 0 && Environment.TickCount64 < _missUntilTicks)
            {
                return null;
            }
        }

        var client = httpClientFactory.CreateClient(Services.SearchService.HttpClientName);
        var up = Probe(client, DefaultBaseUrl);
        lock (CacheLock)
        {
            if (up)
            {
                _state = 1;
                return DefaultBaseUrl;
            }

            _state = -1;
            _missUntilTicks = Environment.TickCount64 + MissTtlMs;
            return null;
        }
    }

    internal static bool Probe(HttpClient client, string baseUrl)
    {
        var root = (baseUrl ?? "").TrimEnd('/');
        if (root.Length == 0)
        {
            return false;
        }

        // /config is cheap. A live JSON search can take longer than the probe
        // budget and would otherwise miss a healthy local instance.
        return ProbeConfig(client, root) || ProbeJsonSearch(client, root);
    }

    private static bool ProbeConfig(HttpClient client, string root)
    {
        try
        {
            using var cts = new CancellationTokenSource(ProbeTimeoutMs);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{root}/config");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = client.Send(request, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using var reader = new StreamReader(response.Content.ReadAsStream(cts.Token));
            var body = reader.ReadToEnd();
            return body.StartsWith('{')
                && body.Contains("\"engines\"", StringComparison.Ordinal);
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool ProbeJsonSearch(HttpClient client, string root)
    {
        try
        {
            using var cts = new CancellationTokenSource(SearchProbeTimeoutMs);
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{root}/search?q=occam&format=json");
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = client.Send(request, HttpCompletionOption.ResponseContentRead, cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using var stream = response.Content.ReadAsStream(cts.Token);
            var payload = JsonSerializer.Deserialize(stream, SearchJsonContext.Default.SearxngResponse);
            return payload?.Results is not null;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
